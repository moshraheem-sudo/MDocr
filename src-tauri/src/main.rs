#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use liteparse::{LiteParse, LiteParseConfig};
use liteparse::config::OcrBackend;
use liteparse::models::{self, PullOptions};
use serde::Serialize;
use liteparse::ocr::ocria::{OcriaEngine, OcriaOptions};
use std::sync::OnceLock;
use std::io::{self, BufRead};
use base64::Engine;
use liteparse_pdfium::{Library, Bitmap};
use std::path::Path;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use sha2::{Digest, Sha256};
use liteparse::ocr::ocria::package::{MODEL_BASE_URL, OCRIA_NANO_FILES};

mod paddle;

static OCR_ENGINE: OnceLock<Result<OcriaEngine, String>> = OnceLock::new();
static PADDLE: Mutex<Option<(String, Arc<paddle::Paddle>)>> = Mutex::new(None);
static PADDLE_JOB: OnceLock<Arc<ModelJob>> = OnceLock::new();

fn paddle_job() -> &'static Arc<ModelJob> { PADDLE_JOB.get_or_init(||Arc::new(ModelJob{running:AtomicBool::new(false),cancel:AtomicBool::new(false),bytes:AtomicU64::new(0),total:AtomicU64::new(0),stage:Mutex::new("idle".into()),error:Mutex::new(None)})) }
fn data_root() -> PathBuf { std::env::var_os("MOSS_DATA_DIR").map(PathBuf::from).unwrap_or_else(|| PathBuf::from("data")) }

/// ONNX Runtime allows one environment per process, and the OCRia engine owns the one in this
/// process. PP-OCRv5 therefore runs in a helper process of the same executable
/// (`--paddle-worker`), started on first use and kept alive with its models loaded. The helper
/// also keeps the two model sets in separate memory, and it can be stopped to free that memory.
type PaddleChild = (std::process::Child, std::io::BufReader<std::process::ChildStdout>);
static PADDLE_CHILD: Mutex<Option<PaddleChild>> = Mutex::new(None);

fn stop_paddle_child() {
    if let Ok(mut slot) = PADDLE_CHILD.lock() {
        if let Some((mut child, _)) = slot.take() { let _ = child.kill(); let _ = child.wait(); }
    }
}

fn paddle_forward(request: serde_json::Value) -> Result<serde_json::Value, String> {
    use std::io::{BufRead, Write};
    let mut slot = PADDLE_CHILD.lock().map_err(|_| "Paddle helper state")?;
    for attempt in 0..2 {
        if slot.is_none() {
            let exe = std::env::current_exe().map_err(|e| e.to_string())?;
            let mut command = std::process::Command::new(exe);
            command.arg("--paddle-worker").stdin(std::process::Stdio::piped()).stdout(std::process::Stdio::piped()).stderr(std::process::Stdio::null());
            #[cfg(windows)]
            { use std::os::windows::process::CommandExt; command.creation_flags(0x0800_0000); }
            let mut child = command.spawn().map_err(|e| format!("Paddle helper did not start: {e}"))?;
            let mut stdin = child.stdin.take().ok_or("Paddle helper stdin")?;
            stdin.write_all(format!("{}\n", request).as_bytes()).map_err(|e| e.to_string())?;
            stdin.flush().map_err(|e| e.to_string())?;
            let stdout = std::io::BufReader::new(child.stdout.take().ok_or("Paddle helper stdout")?);
            *slot = Some((child, stdout));
        }
        if let Some((child, stdout)) = slot.as_mut() {
            let mut line = String::new();
            match stdout.read_line(&mut line) {
                Ok(n) if n > 0 => {
                    let reply: serde_json::Value = serde_json::from_str(&line).map_err(|e| e.to_string())?;
                    if reply.get("ok").and_then(|v| v.as_bool()) == Some(true) {
                        return Ok(reply.get("result").cloned().unwrap_or(serde_json::Value::Null));
                    }
                    return Err(reply.get("error").and_then(|v| v.as_str()).unwrap_or("PaddleOCR failed").to_string());
                }
                _ => {
                    let _ = child.kill(); let _ = child.wait();
                    *slot = None;
                    if attempt == 1 { return Err("PaddleOCR helper stopped without a reply".into()); }
                    continue;
                }
            }
        }
    }
    Err("PaddleOCR helper unavailable".into())
}

fn resolve_profile(id: &str) -> Result<paddle::Profile, String> {
    paddle::profile(id).ok_or_else(|| format!("Unknown PaddleOCR profile '{id}' (expected ar, en, sq-tiny, sq-small or sq-medium)"))
}

fn paddle_ocr(data: &[u8], width: u32, height: u32, profile_id: &str) -> Result<serde_json::Value, String> {
    let prof = resolve_profile(profile_id)?;
    let dir = paddle::profile_dir(&data_root(), &prof);
    let (ok, _, err) = paddle::verify_profile(&data_root(), &prof);
    if !ok { return Err(format!("Install the PaddleOCR '{}' model before OCR ({})", prof.id, err.unwrap_or_default())); }
    let _ = dir;
    paddle_forward(serde_json::json!({
        "cmd": "ocr_paddle", "profile": prof.id,
        "data": base64::engine::general_purpose::STANDARD.encode(data),
        "width": width, "height": height
    }))
}

/// The helper process: the same request loop, but only the PaddleOCR commands.
fn paddle_worker_loop() {
    for line in io::stdin().lock().lines() {
        let reply = match line {
            Ok(text) => match serde_json::from_str::<Request>(&text) {
                Ok(Request::OcrPaddle { data, width, height, profile }) => {
                    let bytes = base64::engine::general_purpose::STANDARD.decode(data).map_err(|e| e.to_string());
                    match bytes.and_then(|bytes| paddle_local(&bytes, width, height, profile.as_deref().unwrap_or("ar"))) {
                        Ok(v) => Response { ok: true, result: Some(v), error: None },
                        Err(e) => Response { ok: false, result: None, error: Some(e) },
                    }
                }
                Ok(Request::PaddleVerify { profile }) => match paddle_engine_load(profile.as_deref().unwrap_or("ar")) {
                    Ok(_) => Response { ok: true, result: Some(serde_json::json!({"ready": true})), error: None },
                    Err(e) => Response { ok: false, result: None, error: Some(e) },
                },
                Ok(_) => Response { ok: false, result: None, error: Some("Unsupported command for the PaddleOCR helper".into()) },
                Err(e) => Response { ok: false, result: None, error: Some(e.to_string()) },
            },
            Err(e) => Response { ok: false, result: None, error: Some(e.to_string()) },
        };
        println!("{}", serde_json::to_string(&reply).unwrap());
    }
}

/// Loads both ONNX sessions in this helper process (once, then cached),
/// after full file integrity verification. Used by OCR and by the
/// paddle_verify inference health check.
fn paddle_engine_load(profile_id: &str) -> Result<Arc<paddle::Paddle>, String> {
    let prof = resolve_profile(profile_id)?;
    let mut slot = PADDLE.lock().map_err(|_| "Paddle engine state")?;
    let resident = slot.as_ref().map(|(id, _)| id == prof.id).unwrap_or(false);
    if !resident {
        let dir = paddle::profile_dir(&data_root(), &prof);
        let (ok, _, err) = paddle::verify_profile(&data_root(), &prof);
        if !ok { return Err(format!("Install the PaddleOCR '{}' model before OCR ({})", prof.id, err.unwrap_or_default())); }
        let runtime = core_runtime().or_else(|| liteparse::ocr::ocria::default_model_dir().map(|d| d.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB)).filter(|p| p.is_file()));
        let detector_dir = paddle::model_dir(&data_root());
        *slot = Some((prof.id.to_string(), Arc::new(paddle::Paddle::load_profile(&detector_dir, &dir, runtime.as_deref(), &prof)?)));
    }
    slot.as_ref().map(|(_, engine)| Arc::clone(engine)).ok_or_else(|| "Paddle engine state".into())
}

/// Loads the models once, then keeps them for every page the helper receives.
fn paddle_local(data: &[u8], width: u32, height: u32, profile_id: &str) -> Result<serde_json::Value, String> {
    let started = std::time::Instant::now();
    let engine = paddle_engine_load(profile_id)?;
    let init_ms = started.elapsed().as_secs_f64()*1000.0;
    let lines = engine.run(data, width, height)?;
    let (det_ms, rec_ms) = engine.timings();
    Ok(serde_json::json!({
        "init_ms": init_ms, "det_ms": det_ms, "rec_ms": rec_ms,
        "text": lines.iter().map(|l| l.text.clone()).collect::<Vec<_>>().join("\n"),
        "lines": lines.iter().map(|l| serde_json::json!({"text":l.text,"score":l.score,"box":l.box_})).collect::<Vec<_>>()
    }))
}

fn core_runtime() -> Option<PathBuf> {
    let path = std::env::current_exe().ok()?.parent()?.join("onnxruntime.dll");
    (path.is_file() && sha256(&path).ok().as_deref() == Some("cb2fa518b18356617f6f9f460c012501da2819ec7e5c1d80bd8f5de20492db0c")).then_some(path)
}

// Install only catalog files. Preserve existing and unrelated files during repair.
fn install_with_core(stage: &std::path::Path, runtime: &std::path::Path) -> Result<(),String> {
    let root = liteparse::ocr::ocria::default_model_dir().ok_or("Model folder unavailable")?;
    let publish = || -> std::io::Result<()> {
        std::fs::create_dir_all(root.join("runtime"))?;
        let publish_file = |source: &std::path::Path, target: PathBuf| -> std::io::Result<()> {
            let temp = target.with_extension(format!("{}.new",std::process::id()));
            std::fs::copy(source,&temp)?;
            if target.exists() {
                let backup = target.with_extension(format!("{}.bak",std::process::id()));
                std::fs::rename(&target,&backup)?;
                if let Err(error) = std::fs::rename(&temp,&target) {
                    let _ = std::fs::rename(&backup,&target);
                    let _ = std::fs::remove_file(&temp);
                    return Err(error);
                }
                let _ = std::fs::remove_file(backup);
                Ok(())
            } else { std::fs::rename(temp,target) }
        };
        for file in OCRIA_NANO_FILES.iter().filter(|f| !f.name.ends_with(".u8.onnx") || cfg!(target_arch="x86_64")) {
            let target = root.join(file.name);
            if sha256(&target).ok().as_deref() != Some(file.sha256) {
                publish_file(&stage.join(file.name),target)?;
            }
        }
        publish_file(&stage.join("LICENSE"),root.join("LICENSE"))?;
        let dll = root.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB);
        if sha256(&dll).ok() != sha256(runtime).ok() { publish_file(runtime,dll)?; }
        let manifest = root.join("manifest.json.new");
        std::fs::write(&manifest, r#"{"onnxruntime":"1.31.1","package":"ocria-nano","version":"1.5.0"}"#)?;
        let manifest_target = root.join("manifest.json");
        publish_file(&manifest,manifest_target)?;
        std::fs::remove_file(manifest)
    };
    publish().map_err(|e| e.to_string())
}

fn tesseract_dir() -> PathBuf { data_root().join("tools").join("tesseract") }

fn tesseract_status() -> serde_json::Value {
    let root = tesseract_dir();
    let exe = std::env::var_os("MOSS_TESSERACT_EXE").map(PathBuf::from).unwrap_or_else(|| root.join("tesseract.exe"));
    let variant = |_name: &str, folder: &str| {
        let dir = root.join(folder);
        let ara = dir.join("ara.traineddata");
        let installed = exe.is_file() && exe.with_file_name("libtesseract-5.dll").is_file() && ara.is_file() && dir.join("eng.traineddata").is_file();
        let size = |p: &PathBuf| std::fs::metadata(p).map(|m| m.len()).unwrap_or(0);
        serde_json::json!({"installed": installed, "bytes": size(&exe) + size(&ara), "dir": dir, "ara_bytes": size(&ara)})
    };
    serde_json::json!({"exe": exe, "exe_present": exe.is_file(), "standard": variant("standard", "standard"), "fast": variant("fast", "tessdata_fast"), "best": variant("best", "tessdata_best")})
}

/// Tesseract Arabic (fast/best traineddata) as an isolated child process: one page
/// per invocation, 120 s ceiling, grayscale input, logical UTF-8 output preserved.
fn ocr_tesseract(data: &[u8], width: u32, height: u32, variant: &str) -> Result<serde_json::Value, String> {
    if !matches!(variant, "fast" | "best" | "standard") { return Err(format!("Unknown Tesseract variant: {variant}")); }
    let root = tesseract_dir();
    let exe = std::env::var_os("MOSS_TESSERACT_EXE").map(PathBuf::from).unwrap_or_else(|| root.join("tesseract.exe"));
    let tessdata = root.join(if variant == "standard" { "standard" } else { if variant == "fast" { "tessdata_fast" } else { "tessdata_best" } });
    if !exe.is_file() || !tessdata.join("ara.traineddata").is_file() || !tessdata.join("eng.traineddata").is_file() {
        return Err(format!("Tesseract Arabic {variant} is not installed under {}; no other engine was substituted", tessdata.display()));
    }
    if width == 0 || height == 0 || data.len() != width as usize * height as usize * 4 { return Err("Invalid captured image".into()); }
    let img = image::RgbaImage::from_raw(width, height, data.to_vec()).ok_or("Invalid captured image")?;
    let gray = image::DynamicImage::ImageRgba8(img).into_luma8();
    static PNG_SEQ: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
    let seq = PNG_SEQ.fetch_add(1, Ordering::Relaxed);
    let png = std::env::temp_dir().join(format!("moss-tess-{}-{}.png", std::process::id(), seq));
    gray.save(&png).map_err(|e| e.to_string())?;
    let run = (|| -> Result<serde_json::Value, String> {
        let mut cmd = std::process::Command::new(&exe);
        cmd.arg("--tessdata-dir").arg(&tessdata)
           .arg(&png).arg("stdout")
           .arg("-l").arg("ara+eng")
           .arg("--oem").arg("3").arg("--psm").arg("3")
           .env("TESSDATA_PREFIX", &tessdata)
           .stdin(std::process::Stdio::null()).stdout(std::process::Stdio::piped()).stderr(std::process::Stdio::piped());
        #[cfg(windows)]
        { use std::os::windows::process::CommandExt; cmd.creation_flags(0x0800_0000); }
        let mut child = cmd.spawn().map_err(|e| format!("Tesseract did not start: {e}"))?;
        let mut out_pipe = child.stdout.take();
        let stdout_reader = std::thread::spawn(move || { let mut buf = Vec::new(); if let Some(p) = out_pipe.as_mut() { use std::io::Read; let _ = p.read_to_end(&mut buf); } buf });
        let mut err_pipe = child.stderr.take();
        let stderr_reader = std::thread::spawn(move || { let mut buf = Vec::new(); if let Some(p) = err_pipe.as_mut() { use std::io::Read; let _ = p.read_to_end(&mut buf); } buf });
        let deadline = std::time::Instant::now() + std::time::Duration::from_secs(120);
        let status = loop {
            match child.try_wait().map_err(|e| e.to_string())? {
                Some(s) => break s,
                None => {
                    if std::time::Instant::now() > deadline { let _ = child.kill(); let _ = child.wait(); return Err("Tesseract timed out after 120 s for this page".into()); }
                    std::thread::sleep(std::time::Duration::from_millis(50));
                }
            }
        };
        let stdout = stdout_reader.join().unwrap_or_default();
        let stderr = stderr_reader.join().unwrap_or_default();
        if !status.success() { return Err(format!("Tesseract failed (exit {}): {}", status.code().map(|c| c.to_string()).unwrap_or_else(|| "signal".into()), String::from_utf8_lossy(&stderr).trim())); }
        Ok(serde_json::json!({"text": String::from_utf8_lossy(&stdout).into_owned(), "variant": variant, "lang": "ara+eng"}))
    })();
    let _ = std::fs::remove_file(&png);
    run
}

fn paddle_status(profile_id: &str) -> serde_json::Value {
    let prof = match resolve_profile(profile_id) {
        Ok(p) => p,
        Err(e) => return serde_json::json!({"installed": false, "verified": false, "state": "unknown_profile", "bytes": 0, "error": e}),
    };
    let dir = paddle::profile_dir(&data_root(), &prof);
    let inspected = paddle::inspect_profile(&data_root(), &prof);
    let installed = inspected.state == "installed";
    serde_json::json!({
        "installed": installed,
        "verified": installed,
        "state": inspected.state,
        "bytes": inspected.bytes,
        "dir": dir,
        "missing": inspected.missing,
        "corrupt": inspected.corrupt,
        "partials": inspected.partials,
        "error": inspected.error,
    })
}

/// Actual inference health check. File integrity alone never reports ready:
/// both ONNX sessions must load in the helper process (its own ONNX Runtime
/// environment, separate from OCRia in this process).
fn paddle_verify(profile_id: &str) -> Result<serde_json::Value, String> {
    let prof = resolve_profile(profile_id)?;
    let inspected = paddle::inspect_profile(&data_root(), &prof);
    if inspected.state != "installed" {
        return Ok(serde_json::json!({"ready": false, "state": inspected.state, "bytes": inspected.bytes, "error": inspected.error}));
    }
    match paddle_forward(serde_json::json!({"cmd": "paddle_verify", "profile": prof.id})) {
        Ok(_) => Ok(serde_json::json!({"ready": true, "state": "ready", "bytes": inspected.bytes})),
        Err(e) => Ok(serde_json::json!({"ready": false, "state": "repair_required", "bytes": inspected.bytes, "error": e})),
    }
}

/// True when the file at `path` already matches its pinned size and SHA-256,
/// so installation can skip (and preserve) a valid existing file.
fn paddle_file_valid(path: &Path, size: u64, sha256_hex: &str) -> bool {
    std::fs::metadata(path).map(|m| m.len() == size).unwrap_or(false)
        && sha256(path).ok().as_deref() == Some(sha256_hex)
}

/// Validate a downloaded `.part` file against its pin before it may replace
/// anything. Size is per-file from the pin: a blanket minimum previously
/// rejected the legitimate 903-byte det.yml as "empty".
fn paddle_part_valid(part: &Path, pinned: &paddle::PinnedDownload) -> Result<(), String> {
    let len = std::fs::metadata(part).map(|m| m.len()).unwrap_or(0);
    if len == 0 {
        return Err(format!("{} download was empty (0 bytes)", pinned.name));
    }
    if len != pinned.size {
        return Err(format!("{} download incomplete: {} of {} bytes", pinned.name, len, pinned.size));
    }
    if !pinned.sha256.is_empty() {
        let actual = sha256(part).map_err(|e| format!("{}: {e}", pinned.name))?;
        if actual != pinned.sha256 {
            return Err(format!("{} SHA-256 mismatch (expected {}, got {})", pinned.name, pinned.sha256, actual));
        }
    }
    if pinned.name.ends_with(".yml") && !pinned.marker.is_empty() {
        let text = std::fs::read_to_string(part).map_err(|e| format!("{}: {e}", pinned.name))?;
        if !text.contains(pinned.marker) {
            return Err(format!("{} does not contain expected configuration '{}'", pinned.name, pinned.marker));
        }
    }
    Ok(())
}

/// Stream one file to its `.part` path, resuming with HTTP Range when a
/// partial file from an earlier attempt is present. Cancellation is honored
/// between chunks; the partial file is kept for resume.
async fn paddle_fetch(client: &reqwest::Client, url: &str, part: &Path, expected_size: u64, job: &Arc<ModelJob>) -> Result<(), String> {
    use std::io::Write;
    let mut done = std::fs::metadata(part).map(|m| m.len()).unwrap_or(0);
    if done > expected_size {
        let _ = std::fs::remove_file(part);
        done = 0;
    }
    let mut request = client.get(url);
    if done > 0 {
        request = request.header(reqwest::header::RANGE, format!("bytes={done}-"));
    }
    let mut resp = request.send().await.map_err(|e| format!("{url}: {e}"))?;
    let status = resp.status();
    if !status.is_success() {
        return Err(format!("{url}: HTTP {status}"));
    }
    let append = done > 0 && status == reqwest::StatusCode::PARTIAL_CONTENT;
    if append {
        job.bytes.fetch_add(done, Ordering::Relaxed);
    }
    let mut out = if append {
        std::fs::OpenOptions::new().append(true).open(part).map_err(|e| e.to_string())?
    } else {
        std::fs::File::create(part).map_err(|e| e.to_string())?
    };
    while let Some(chunk) = resp.chunk().await.map_err(|e| format!("{url}: {e}"))? {
        if job.cancel.load(Ordering::Relaxed) {
            let _ = out.flush();
            return Err("PaddleOCR download cancelled; partial files kept".into());
        }
        out.write_all(&chunk).map_err(|e| e.to_string())?;
        job.bytes.fetch_add(chunk.len() as u64, Ordering::Relaxed);
    }
    out.flush().map_err(|e| e.to_string())?;
    Ok(())
}

fn paddle_install(profile_id: &str) -> Result<(), String> {
    let prof = resolve_profile(profile_id)?;
    let job = paddle_job().clone();
    job.running.compare_exchange(false,true,Ordering::SeqCst,Ordering::Relaxed).map_err(|_|"PaddleOCR download already running".to_string())?;
    job.cancel.store(false,Ordering::Relaxed);
    job.bytes.store(0,Ordering::Relaxed);
    job.total.store(0,Ordering::Relaxed);
    *job.error.lock().unwrap()=None;
    *job.stage.lock().unwrap()="preparing download".into();
    std::thread::spawn(move||{
        let result = (|| -> Result<(),String> {
            let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|e|e.to_string())?;
            rt.block_on(async {
                use std::time::Duration;
                let dir = paddle::profile_dir(&data_root(), &prof);
                std::fs::create_dir_all(&dir).map_err(|e|e.to_string())?;
                let client = reqwest::Client::builder()
                    .connect_timeout(Duration::from_secs(30))
                    .timeout(Duration::from_secs(900))
                    .build().map_err(|e| format!("HTTP client: {e}"))?;
                let pins = paddle::downloads_profile(&prof);
                // Progress total covers every pinned file; already-valid files
                // are counted immediately and never re-downloaded.
                let mut needed: Vec<&paddle::PinnedDownload> = Vec::new();
                for pinned in &pins {
                    job.total.fetch_add(pinned.size, Ordering::Relaxed);
                    if pinned.sha256.is_empty() && std::fs::metadata(dir.join(pinned.name)).map(|m| m.len() == pinned.size).unwrap_or(false) || paddle_file_valid(&dir.join(pinned.name), pinned.size, pinned.sha256) {
                        job.bytes.fetch_add(pinned.size, Ordering::Relaxed);
                        let _ = std::fs::remove_file(dir.join(format!("{}.part", pinned.name)));
                    } else {
                        needed.push(pinned);
                    }
                }
                for pinned in needed {
                    let path = dir.join(pinned.name);
                    let part = dir.join(format!("{}.part", pinned.name));
                    let mut last_err = String::new();
                    let mut installed = false;
                    for attempt in 1..=3u32 {
                        if job.cancel.load(Ordering::Relaxed) { return Err("PaddleOCR download cancelled; partial files kept".into()) }
                        *job.stage.lock().unwrap()=format!("Downloading {} (attempt {}/3)", pinned.name, attempt);
                        match paddle_fetch(&client, pinned.url, &part, pinned.size, &job).await {
                            Ok(()) => match paddle_part_valid(&part, pinned) {
                                Ok(()) => { installed = true; break; }
                                Err(e) => {
                                    last_err = e;
                                    // Correct-size but wrong content will never
                                    // validate; discard it before the retry.
                                    let len = std::fs::metadata(&part).map(|m| m.len()).unwrap_or(0);
                                    if len >= pinned.size { let _ = std::fs::remove_file(&part); }
                                }
                            },
                            Err(e) => {
                                if e.contains("cancelled") { return Err(e) }
                                last_err = e;
                            }
                        }
                        if attempt < 3 {
                            for _ in 0..10 {
                                if job.cancel.load(Ordering::Relaxed) { return Err("PaddleOCR download cancelled; partial files kept".into()) }
                                tokio::time::sleep(Duration::from_millis(200)).await;
                            }
                        }
                    }
                    if !installed {
                        return Err(format!("{}: {} (existing valid files were kept)", pinned.name, last_err));
                    }
                    // Replace only now that the part file has fully validated;
                    // keep a backup until the rename has succeeded.
                    let backup = dir.join(format!("{}.bak", pinned.name));
                    let had_existing = path.exists();
                    if had_existing {
                        let _ = std::fs::remove_file(&backup);
                        std::fs::rename(&path, &backup).map_err(|e| format!("{}: could not back up existing file: {e}", pinned.name))?;
                    }
                    if let Err(e) = std::fs::rename(&part, &path) {
                        if had_existing { let _ = std::fs::rename(&backup, &path); }
                        return Err(format!("{}: could not install downloaded file: {e}", pinned.name));
                    }
                    if had_existing { let _ = std::fs::remove_file(&backup); }
                }
                *job.stage.lock().unwrap()="Building the character dictionary".into();
                let dict_path = dir.join(paddle::DICT_FILE);
                if prof.dict_txt {
                    let dict_text = std::fs::read_to_string(dir.join("dict.txt")).map_err(|e|e.to_string())?;
                    let current = std::fs::read_to_string(&dict_path).ok();
                    if current.as_deref() != Some(dict_text.as_str()) {
                        let dict_part = dir.join(format!("{}.part", paddle::DICT_FILE));
                        std::fs::write(&dict_part, &dict_text).map_err(|e|e.to_string())?;
                        std::fs::rename(&dict_part, &dict_path).map_err(|e|e.to_string())?;
                    }
                } else {
                    let yml = std::fs::read_to_string(dir.join("rec.yml")).map_err(|e|e.to_string())?;
                    let dict = paddle::dict_from_yml(&yml)?;
                    let dict_text = dict.join("\n");
                    let current = std::fs::read_to_string(&dict_path).ok();
                    if current.as_deref() != Some(dict_text.as_str()) {
                        let dict_part = dir.join(format!("{}.part", paddle::DICT_FILE));
                        std::fs::write(&dict_part, &dict_text).map_err(|e|e.to_string())?;
                        std::fs::rename(&dict_part, &dict_path).map_err(|e|e.to_string())?;
                    }
                }
                stop_paddle_child();
                *PADDLE.lock().map_err(|_|"engine state".to_string())? = None;
                let inspected = paddle::inspect_profile(&data_root(), &prof);
                if inspected.state != "installed" {
                    return Err(format!("Install check failed ({}): {}", inspected.state, inspected.error.unwrap_or_default()));
                }
                Ok(())
            })
        })();
        if let Err(e)=result { *job.error.lock().unwrap()=Some(e.clone()); *job.stage.lock().unwrap()=if e.contains("cancelled"){"cancelled".into()}else{"failed; retry is available".into()} } else { *job.stage.lock().unwrap()="complete".into() }
        job.running.store(false,Ordering::Release);
    });
    Ok(())
}
static MODEL_JOB: OnceLock<Arc<ModelJob>> = OnceLock::new();
struct ModelJob { running: AtomicBool, cancel: AtomicBool, bytes: AtomicU64, total: AtomicU64, stage: Mutex<String>, error: Mutex<Option<String>> }
fn model_job() -> &'static Arc<ModelJob> { MODEL_JOB.get_or_init(||Arc::new(ModelJob{running:AtomicBool::new(false),cancel:AtomicBool::new(false),bytes:AtomicU64::new(0),total:AtomicU64::new(0),stage:Mutex::new("idle".into()),error:Mutex::new(None)})) }

fn recognize_image(data: &[u8], width: u32, height: u32) -> Result<String, String> {
    if width == 0 || height == 0 || data.len() != width as usize * height as usize * 4 { return Err("Invalid captured image".into()); }
    if !models::list().iter().any(|m| m.complete && m.version.as_deref() == Some(models::OCRIA_NANO_VERSION)) { return Err("Install the original OCRia-nano model before OCR".into()); }
    let dir = liteparse::ocr::ocria::default_model_dir().ok_or("Model directory unavailable")?;
    let runtime = dir.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB);
    let engine = OCR_ENGINE.get_or_init(|| OcriaEngine::load(&dir, Some(&runtime), OcriaOptions::default()).map_err(|e| e.to_string())).as_ref().map_err(Clone::clone)?;
    let mut rgb = Vec::with_capacity(width as usize * height as usize * 3);
    for px in data.chunks_exact(4) { rgb.extend_from_slice(&px[..3]); }
    engine.run(&rgb, width, height).map(|lines| lines.into_iter().map(|line| line.text).collect::<Vec<_>>().join("
")).map_err(|e| e.to_string())
}

fn verify_model_files() -> Result<serde_json::Value, String> {
    let dir = liteparse::ocr::ocria::default_model_dir().ok_or("Model directory unavailable")?;
    let listed = models::list().into_iter().find(|m| m.complete && m.version.as_deref() == Some(models::OCRIA_NANO_VERSION));
    if listed.is_none() { return Ok(serde_json::json!({"state":"missing","verified":false,"dir":dir})); }
    let mut bytes = 0u64;
    for file in OCRIA_NANO_FILES.iter().filter(|f| !f.name.ends_with(".u8.onnx") || cfg!(target_arch = "x86_64")) {
        let path = dir.join(file.name);
        let len = match std::fs::metadata(&path) { Ok(m) => m.len(), Err(_) => return Ok(serde_json::json!({"state":"corrupted","verified":false,"error":format!("Missing {}",file.name),"dir":dir})) };
        if len != file.size || sha256(&path).ok().as_deref() != Some(file.sha256) {
            return Ok(serde_json::json!({"state":"corrupted","verified":false,"error":format!("Integrity check failed for {}",file.name),"dir":dir}));
        }
        bytes += len;
    }
    let runtime = dir.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB);
    if !runtime.is_file() || std::fs::metadata(&runtime).map(|m| m.len() == 0).unwrap_or(true) {
        return Ok(serde_json::json!({"state":"corrupted","verified":false,"error":"ONNX Runtime is missing or empty","dir":dir}));
    }
    Ok(serde_json::json!({"state":"installed","verified":true,"version":"1.5.0","bytes":bytes,"runtime_bytes":std::fs::metadata(runtime).map(|m|m.len()).unwrap_or(0),"dir":dir}))
}

fn load_image(path: &str) -> Result<serde_json::Value, String> {
    let image = image::ImageReader::open(path).map_err(|e|e.to_string())?.decode().map_err(|e|e.to_string())?.to_rgba8();
    let (width,height) = image.dimensions();
    Ok(serde_json::json!({"width":width,"height":height,"data":base64::engine::general_purpose::STANDARD.encode(image.into_raw())}))
}
#[tauri::command]
fn ocr_image(data: Vec<u8>, width: u32, height: u32) -> Result<String, String> { recognize_image(&data, width, height) }

#[tauri::command]
fn capture_screen_region() -> Result<Option<String>, String> {
    #[cfg(target_os = "windows")]
    {
        use std::process::Command;
        let path = std::env::temp_dir().join(format!("moss-snip-{}.png", std::process::id()));
        let ps_path = path.to_string_lossy().replace('\'', "''");
        let script = format!(r#"Add-Type -AssemblyName System.Windows.Forms; Add-Type -AssemblyName System.Drawing; $bounds=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp=New-Object Drawing.Bitmap $bounds.Width,$bounds.Height; $g=[Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($bounds.Location,[Drawing.Point]::Empty,$bounds.Size); $g.Dispose(); $form=New-Object Windows.Forms.Form; $form.FormBorderStyle='None'; $form.WindowState='Maximized'; $form.TopMost=$true; $form.Cursor=[Windows.Forms.Cursors]::Cross; $form.BackgroundImage=$bmp; $form.BackgroundImageLayout='Stretch'; $form.Opacity=.25; $start=$null; $end=$null; $form.Add_MouseDown({{$script:start=$_.Location}}); $form.Add_MouseUp({{$script:end=$_.Location;$form.Close()}}); $form.ShowDialog()|Out-Null; if($script:start -and $script:end){{$x=[Math]::Min($script:start.X,$script:end.X);$y=[Math]::Min($script:start.Y,$script:end.Y);$w=[Math]::Abs($script:end.X-$script:start.X);$h=[Math]::Abs($script:end.Y-$script:start.Y);if($w -gt 7 -and $h -gt 7){{$crop=$bmp.Clone((New-Object Drawing.Rectangle $x,$y,$w,$h),$bmp.PixelFormat);$crop.Save('{ps_path}');$crop.Dispose()}}}};$form.Dispose();$bmp.Dispose()"#);
        let status = Command::new("powershell.exe").args(["-NoProfile", "-STA", "-Command", &script]).status().map_err(|e| e.to_string())?;
        if !status.success() { return Err("Screen region selection failed".into()); }
        if !path.exists() { return Ok(None); }
        let bytes=std::fs::read(&path).map_err(|e|e.to_string())?; let _=std::fs::remove_file(&path);
        
        return Ok(Some(format!("data:image/png;base64,{}",base64::engine::general_purpose::STANDARD.encode(bytes))));
    }
    #[cfg(not(target_os = "windows"))]
    { Err("Smart Snip is currently available on Windows".into()) }
}

struct DownloadState(Arc<Mutex<DownloadProgress>>);

#[derive(Default, Clone, Serialize)]
struct DownloadProgress {
    running: bool,
    error: Option<String>,
}

#[derive(Serialize)]
struct ModelStatus {
    engine_version: &'static str,
    model_version: &'static str,
    installed: bool,
    installed_bytes: u64,
    downloaded_bytes: u64,
    expected_model_bytes: u64,
    running: bool,
    error: Option<String>,
}

fn directory_size(path: &std::path::Path) -> u64 {
    std::fs::read_dir(path).into_iter().flatten().flatten().map(|entry| {
        match entry.metadata() {
            Ok(meta) if meta.is_dir() => directory_size(&entry.path()),
            Ok(meta) => meta.len(),
            Err(_) => 0,
        }
    }).sum()
}

#[tauri::command]
fn model_status(state: tauri::State<'_, DownloadState>) -> ModelStatus {
    let progress = state.0.lock().unwrap().clone();
    let installed = models::list().into_iter().next();
    let partial = liteparse::ocr::ocria::default_model_dir()
        .and_then(|dir| dir.parent().map(|p| p.join(".ocria-nano.partial")));
    ModelStatus {
        engine_version: "2.23.3",
        model_version: models::OCRIA_NANO_VERSION,
        installed: installed.as_ref().is_some_and(|m| m.complete && m.version.as_deref() == Some(models::OCRIA_NANO_VERSION)),
        installed_bytes: installed.as_ref().map_or(0, |m| m.bytes),
        downloaded_bytes: partial.as_deref().map_or(0, directory_size),
        expected_model_bytes: liteparse::ocr::ocria::package::OCRIA_NANO_FILES.iter()
            .filter(|f| !f.name.ends_with(".u8.onnx") || cfg!(target_arch = "x86_64"))
            .map(|f| f.size).sum(),
        running: progress.running,
        error: progress.error,
    }
}

#[tauri::command]
fn install_model(state: tauri::State<'_, DownloadState>) -> Result<(), String> {
    {
        let mut progress = state.0.lock().map_err(|e| e.to_string())?;
        if progress.running { return Err("Download already running".into()); }
        progress.running = true;
        progress.error = None;
    }
    let app_state = state.inner().0.clone();
    tauri::async_runtime::spawn(async move {
        let result = models::pull("ocria-nano@1.5.0", &PullOptions { from: None, quiet: true }).await;
        if let Ok(mut progress) = app_state.lock() {
            progress.running = false;
            progress.error = result.err().map(|e| e.to_string());
        }
    });
    Ok(())
}

static WORKER_RT: OnceLock<tokio::runtime::Runtime> = OnceLock::new();

fn parse_pdf_page(path: &str, page_1_based: usize) -> Result<serde_json::Value, String> {
    if !models::list().iter().any(|m| m.complete && m.version.as_deref() == Some(models::OCRIA_NANO_VERSION)) {
        return Err("Install the original OCRia-nano model before extraction".into());
    }
    let rt = WORKER_RT.get_or_init(|| tokio::runtime::Builder::new_current_thread().enable_all().build().expect("tokio runtime"));
    let config = LiteParseConfig {
        ocr_enabled: true,
        ocr_backend: Some(OcrBackend::OcriaNano),
        target_pages: Some(page_1_based.to_string()),
        ..LiteParseConfig::default()
    };
    let parser = LiteParse::new(config);
    let bytes = std::fs::read(path).map_err(|e| e.to_string())?;
    let result = rt.block_on(parser.parse_input(liteparse::types::PdfInput::Bytes(bytes))).map_err(|e| e.to_string())?;
    if let Some(p) = result.pages.into_iter().next() {
        Ok(serde_json::json!({
            "page": p.page_number,
            "text": p.text,
            "markdown": p.markdown,
            "text_items": p.text_items,
        }))
    } else {
        Ok(serde_json::json!({
            "page": page_1_based,
            "text": result.text,
            "markdown": result.text,
            "text_items": [],
        }))
    }
}

#[tauri::command]
async fn parse_document(bytes: Vec<u8>) -> Result<String, String> {
    if !models::list().iter().any(|m| m.complete && m.version.as_deref() == Some(models::OCRIA_NANO_VERSION)) {
        return Err("Install the original OCRia-nano model before extraction".into());
    }
    let config = LiteParseConfig {
        ocr_enabled: true,
        ocr_backend: Some(OcrBackend::OcriaNano),
        ..LiteParseConfig::default()
    };
    let parser = LiteParse::new(config);
    let result = parser.parse_input(liteparse::types::PdfInput::Bytes(bytes)).await.map_err(|e| e.to_string())?;
    Ok(result.text)
}






fn sha256(path:&Path)->Result<String,String>{let bytes=std::fs::read(path).map_err(|e|e.to_string())?;Ok(format!("{:x}",Sha256::digest(bytes)))}
async fn fetch_pinned(file:&'static liteparse::ocr::ocria::package::PinnedFile, root:&Path, job:Arc<ModelJob>)->Result<(),String>{
 let dst=root.join(file.name);if dst.exists()&&dst.metadata().map_err(|e|e.to_string())?.len()==file.size&&sha256(&dst)?==file.sha256{return Ok(())}
 let part=root.join(format!("{}.part",file.name));let mut done=std::fs::metadata(&part).map(|m|m.len()).unwrap_or(0).min(file.size);
  if done==file.size {if sha256(&part)?==file.sha256{job.bytes.fetch_add(file.size,Ordering::Relaxed);std::fs::rename(&part,&dst).map_err(|e|e.to_string())?;return Ok(())}std::fs::remove_file(&part).map_err(|e|e.to_string())?;done=0}

 job.bytes.fetch_add(done,Ordering::Relaxed);
 let url=format!("{MODEL_BASE_URL}/{}",file.name);let client=reqwest::Client::new();let mut req=client.get(url);if done>0{req=req.header(reqwest::header::RANGE,format!("bytes={done}-"));}
 let mut resp=req.send().await.map_err(|e|e.to_string())?.error_for_status().map_err(|e|e.to_string())?;let append=done>0&&resp.status()==reqwest::StatusCode::PARTIAL_CONTENT;
 use std::io::Write;let mut out=std::fs::OpenOptions::new().create(true).write(true).append(append).truncate(!append).open(&part).map_err(|e|e.to_string())?;
 while let Some(chunk)=resp.chunk().await.map_err(|e|e.to_string())?{if job.cancel.load(Ordering::Relaxed){out.flush().map_err(|e|e.to_string())?;return Err("Model download cancelled; partial data retained for resume".into())}out.write_all(&chunk).map_err(|e|e.to_string())?;job.bytes.fetch_add(chunk.len() as u64,Ordering::Relaxed);}
 out.flush().map_err(|e|e.to_string())?;drop(out);if std::fs::metadata(&part).map_err(|e|e.to_string())?.len()!=file.size||sha256(&part)?!=file.sha256{let _=std::fs::remove_file(&part);return Err(format!("Size or SHA-256 verification failed for {}",file.name))}std::fs::rename(&part,&dst).map_err(|e|e.to_string())?;Ok(())
}
fn start_model_download(data:PathBuf)->Result<(),String>{
 let status=verify_model_files()?;if status.get("verified").and_then(|v|v.as_bool())==Some(true){return Err("Original OCRia-nano 1.5 is already installed and verified".into())}
 let job=model_job().clone();job.running.compare_exchange(false,true,Ordering::SeqCst,Ordering::Relaxed).map_err(|_|"Model download already running".to_string())?;job.cancel.store(false,Ordering::Relaxed);job.bytes.store(0,Ordering::Relaxed);*job.stage.lock().unwrap()="preparing download cache".into();*job.error.lock().unwrap()=None;
 std::thread::spawn(move||{let rt=tokio::runtime::Builder::new_current_thread().enable_all().build();let result=match rt{Err(e)=>Err(e.to_string()),Ok(rt)=>rt.block_on(async{let stage=data.join("downloads").join("ocria-nano-1.5");std::fs::create_dir_all(&stage).map_err(|e|e.to_string())?;let files=OCRIA_NANO_FILES.iter().filter(|f|!f.name.ends_with(".u8.onnx")||cfg!(target_arch="x86_64")).collect::<Vec<_>>();let total:u64=files.iter().map(|f|f.size).sum();
job.total.store(total,Ordering::Relaxed);for f in &files{if job.cancel.load(Ordering::Relaxed){return Err("Model download cancelled; verified files and partial files retained".into())}*job.stage.lock().unwrap()=format!("Downloading {}",f.name);let p=stage.join(f.name);if p.exists()&&p.metadata().map(|m|m.len()==f.size).unwrap_or(false)&&sha256(&p).ok().as_deref()==Some(f.sha256){job.bytes.fetch_add(f.size,Ordering::Relaxed);continue}fetch_pinned(f,&stage,job.clone()).await?;}*job.stage.lock().unwrap()="Saving model licence".into();let license=stage.join("LICENSE");if !license.exists(){let bytes=reqwest::get(format!("{MODEL_BASE_URL}/LICENSE")).await.map_err(|e|e.to_string())?.error_for_status().map_err(|e|e.to_string())?.bytes().await.map_err(|e|e.to_string())?;std::fs::write(&license,bytes).map_err(|e|e.to_string())?;}*job.stage.lock().unwrap()="Installing verified model and ONNX Runtime".into();if sha256(&license)?.as_str()!="f1cee1fc810a9ba0553df347ca1238eb43efb4c9c87f590a8b17a06af6dcfd46"{return Err("License checksum mismatch".into())}
if let Some(runtime)=core_runtime(){
    if job.cancel.load(Ordering::Relaxed){return Err("Cancelled".into())}
    return install_with_core(&stage,&runtime);
}
let options=PullOptions{from:Some(stage),quiet:true};tokio::select!{result=models::pull("ocria-nano@1.5.0",&options)=>result.map(|_|()).map_err(|e|e.to_string()),_ = async{loop{if job.cancel.load(Ordering::Relaxed){break}tokio::time::sleep(std::time::Duration::from_millis(120)).await}}=>Err("Model installation cancelled; verified model files are retained for retry".into())}})};if let Err(e)=result{*job.error.lock().unwrap()=Some(e.clone());*job.stage.lock().unwrap()=if e.contains("cancelled"){"cancelled".into()}else{"failed; retry is available".into()}}else{*job.stage.lock().unwrap()="complete".into()}job.running.store(false,Ordering::Release);});Ok(())
}
#[derive(serde::Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum Request { Status, PrepareModel, InstallModel, CancelModel, DownloadStatus, PageCount { path: String }, PageSize { path: String, page: i32 }, LoadImage { path: String }, Render { path: String, page: i32, width: i32, rotation: i32 }, Text { path: String, page: i32 }, TextPages { path: String }, ParsePdfPage { path: String, page: usize }, OcrImage { data: String, width: u32, height: u32 }, OcrPaddle { data: String, width: u32, height: u32, #[serde(default)] profile: Option<String> }, OcrTesseract { data: String, width: u32, height: u32, variant: String }, TesseractStatus, PaddleStatus { #[serde(default)] profile: Option<String> }, PaddleInstall { #[serde(default)] profile: Option<String> }, PaddleCancel, PaddleDownloadStatus, PaddleRemove { #[serde(default)] profile: Option<String> }, PaddleVerify { #[serde(default)] profile: Option<String> } }
#[derive(serde::Serialize)] struct Response { ok: bool, #[serde(skip_serializing_if="Option::is_none")] result: Option<serde_json::Value>, #[serde(skip_serializing_if="Option::is_none")] error: Option<String> }
fn process(req: Request) -> Result<serde_json::Value,String> { match req {
 Request::Status=>Ok(serde_json::json!({"model":verify_model_files()?})),
 Request::PrepareModel=>{let dir=liteparse::ocr::ocria::default_model_dir().ok_or("Model directory unavailable")?;let runtime=dir.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB);let _=OCR_ENGINE.get_or_init(||OcriaEngine::load(&dir,Some(&runtime),OcriaOptions::default()).map_err(|e|e.to_string())).as_ref().map_err(Clone::clone)?;Ok(serde_json::json!({"ready":true}))},
 Request::InstallModel=>{let data=std::env::var_os("MOSS_DATA_DIR").map(PathBuf::from).ok_or("MOSS_DATA_DIR is not set")?;start_model_download(data)?;Ok(serde_json::json!({"started":true}))},
 Request::CancelModel=>{model_job().cancel.store(true,Ordering::Relaxed);Ok(serde_json::json!({"cancel_requested":true}))},
 Request::DownloadStatus=>{let j=model_job();Ok(serde_json::json!({"running":j.running.load(Ordering::Acquire),"bytes":j.bytes.load(Ordering::Relaxed),"total":j.total.load(Ordering::Relaxed),"stage":j.stage.lock().unwrap().clone(),"error":j.error.lock().unwrap().clone()}))},
 Request::PageSize{path,page}=>{let lib=Library::try_init().map_err(|e|e.to_string())?;let doc=lib.load_document(&path,None).map_err(|e|e.to_string())?;let pg=doc.page(page).map_err(|e|e.to_string())?;Ok(serde_json::json!({"width_points":pg.width(),"height_points":pg.height()}))},
 Request::LoadImage{path}=>load_image(&path),
 Request::PageCount{path}=>{let lib=Library::try_init().map_err(|e|e.to_string())?;let doc=lib.load_document(&path,None).map_err(|e|e.to_string())?;Ok(serde_json::json!({"pages":doc.page_count()}))},
 Request::Render{path,page,width,rotation}=>{let lib=Library::try_init().map_err(|e|e.to_string())?;let doc=lib.load_document(&path,None).map_err(|e|e.to_string())?;let pg=doc.page(page).map_err(|e|e.to_string())?;if rotation!=0{pg.set_rotation((pg.rotation()+rotation/90).rem_euclid(4));}let h=((pg.height()/pg.width())*width as f32).round().max(1.0) as i32;let bitmap=unsafe{Bitmap::new(width,h)}.map_err(|e|e.to_string())?;bitmap.fill_rect(0,0,width,h,0xFFFFFFFF);pg.render_into(&bitmap,0,0,width,h,None,0);Ok(serde_json::json!({"width":width,"height":h,"format":"rgba8","data":base64::engine::general_purpose::STANDARD.encode(bitmap.to_rgba())}))},
 Request::Text{path,page}=>{let lib=Library::try_init().map_err(|e|e.to_string())?;let doc=lib.load_document(&path,None).map_err(|e|e.to_string())?;let pg=doc.page(page).map_err(|e|e.to_string())?;let t=pg.text().map_err(|e|e.to_string())?;Ok(serde_json::json!({"text":t.get_text(0,t.char_count())}))},
 Request::TextPages{path}=>{let lib=Library::try_init().map_err(|e|e.to_string())?;let doc=lib.load_document(&path,None).map_err(|e|e.to_string())?;let count=doc.page_count();let mut pages=Vec::new();for page in 0..count{let text=match doc.page(page){Ok(pg)=>match pg.text(){Ok(t)=>t.get_text(0,t.char_count()),Err(_)=>String::new()},Err(_)=>String::new()};pages.push(serde_json::json!({"page":page,"text":text}));}Ok(serde_json::json!({"pages":pages,"page_count":count}))},
 Request::ParsePdfPage{path,page}=>parse_pdf_page(&path,page),
 Request::OcrImage{data,width,height}=>{let bytes=base64::engine::general_purpose::STANDARD.decode(data).map_err(|e|e.to_string())?;let text=recognize_image(&bytes,width,height)?;Ok(serde_json::json!({"text":text}))},
 Request::OcrPaddle{data,width,height,profile}=>{let bytes=base64::engine::general_purpose::STANDARD.decode(data).map_err(|e|e.to_string())?;paddle_ocr(&bytes,width,height,profile.as_deref().unwrap_or("ar"))},
 Request::OcrTesseract{data,width,height,variant}=>{let bytes=base64::engine::general_purpose::STANDARD.decode(data).map_err(|e|e.to_string())?;ocr_tesseract(&bytes,width,height,&variant)},
 Request::TesseractStatus=>Ok(tesseract_status()),
 Request::PaddleStatus{profile}=>Ok(paddle_status(profile.as_deref().unwrap_or("ar"))),
 Request::PaddleInstall{profile}=>{paddle_install(profile.as_deref().unwrap_or("ar"))?;Ok(serde_json::json!({"started":true}))},
 Request::PaddleCancel=>{paddle_job().cancel.store(true,Ordering::Relaxed);Ok(serde_json::json!({"cancel_requested":true}))},
 Request::PaddleDownloadStatus=>{let j=paddle_job();Ok(serde_json::json!({"running":j.running.load(Ordering::Acquire),"bytes":j.bytes.load(Ordering::Relaxed),"total":j.total.load(Ordering::Relaxed),"stage":j.stage.lock().unwrap().clone(),"error":j.error.lock().unwrap().clone()}))},
 Request::PaddleRemove{profile}=>{let prof=resolve_profile(profile.as_deref().unwrap_or("ar"))?;stop_paddle_child();let dir=paddle::profile_dir(&data_root(),&prof);for name in paddle::profile_files(&prof){
for suffix in ["",".part"]{let path=dir.join(format!("{name}{suffix}"));if path.is_file(){std::fs::remove_file(path).map_err(|e|e.to_string())?}}}
Ok(serde_json::json!({"removed":true,"dir":dir}))},
 Request::PaddleVerify{profile}=>Ok(paddle_verify(profile.as_deref().unwrap_or("ar"))?)
} }
fn main(){let data=std::env::var_os("MOSS_DATA_DIR").map(PathBuf::from).unwrap_or_else(|| PathBuf::from("data"));std::env::set_var("LITEPARSE_MODEL_DIR",data.join("models"));if std::env::args().any(|x|x=="--paddle-worker"){paddle_worker_loop();return}if std::env::args().any(|x|x=="--worker"){for line in io::stdin().lock().lines(){let r=match line{Ok(s)=>match serde_json::from_str::<Request>(&s){Ok(q)=>match process(q){Ok(v)=>Response{ok:true,result:Some(v),error:None},Err(e)=>Response{ok:false,result:None,error:Some(e)}},Err(e)=>Response{ok:false,result:None,error:Some(e.to_string())}},Err(e)=>Response{ok:false,result:None,error:Some(e.to_string())}};println!("{}",serde_json::to_string(&r).unwrap());}return} let app=tauri::Builder::default().manage(DownloadState(Arc::new(Mutex::new(DownloadProgress::default())))).plugin(tauri_plugin_dialog::init()).plugin(tauri_plugin_fs::init()).invoke_handler(tauri::generate_handler![model_status,install_model,parse_document,ocr_image,capture_screen_region]).run(tauri::generate_context!());if let Err(e)=app{eprintln!("failed to launch Tauri: {e}")}}
