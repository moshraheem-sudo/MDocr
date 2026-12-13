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
static PADDLE: Mutex<Option<Arc<paddle::Paddle>>> = Mutex::new(None);
static PADDLE_JOB: OnceLock<Arc<ModelJob>> = OnceLock::new();

fn paddle_job() -> &'static Arc<ModelJob> { PADDLE_JOB.get_or_init(||Arc::new(ModelJob{running:AtomicBool::new(false),cancel:AtomicBool::new(false),bytes:AtomicU64::new(0),total:AtomicU64::new(0),stage:Mutex::new("idle".into()),error:Mutex::new(None)})) }
fn data_root() -> PathBuf { std::env::var_os("MOSS_DATA_DIR").map(PathBuf::from).unwrap_or_else(||PathBuf::from(r"D:\App Window\MOSS OCR Studio\data")) }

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

fn paddle_ocr(data: &[u8], width: u32, height: u32) -> Result<serde_json::Value, String> {
    let dir = paddle::model_dir(&data_root());
    let (ok, _, err) = paddle::verify(&dir);
    if !ok { return Err(format!("Install PaddleOCR PP-OCRv5 Arabic before OCR ({})", err.unwrap_or_default())); }
    paddle_forward(serde_json::json!({
        "cmd": "ocr_paddle",
        "data": base64::engine::general_purpose::STANDARD.encode(data),
        "width": width, "height": height
    }))
}

/// The helper process: the same request loop, but only the PaddleOCR commands.
fn paddle_worker_loop() {
    for line in io::stdin().lock().lines() {
        let reply = match line {
            Ok(text) => match serde_json::from_str::<Request>(&text) {
                Ok(Request::OcrPaddle { data, width, height }) => {
                    let bytes = base64::engine::general_purpose::STANDARD.decode(data).map_err(|e| e.to_string());
                    match bytes.and_then(|bytes| paddle_local(&bytes, width, height)) {
                        Ok(v) => Response { ok: true, result: Some(v), error: None },
                        Err(e) => Response { ok: false, result: None, error: Some(e) },
                    }
                }
                Ok(_) => Response { ok: false, result: None, error: Some("Unsupported command for the PaddleOCR helper".into()) },
                Err(e) => Response { ok: false, result: None, error: Some(e.to_string()) },
            },
            Err(e) => Response { ok: false, result: None, error: Some(e.to_string()) },
        };
        println!("{}", serde_json::to_string(&reply).unwrap());
    }
}

/// Loads the models once, then keeps them for every page the helper receives.
fn paddle_local(data: &[u8], width: u32, height: u32) -> Result<serde_json::Value, String> {
    let mut slot = PADDLE.lock().map_err(|_| "Paddle engine state")?;
    if slot.is_none() {
        let dir = paddle::model_dir(&data_root());
        let (ok, _, err) = paddle::verify(&dir);
        if !ok { return Err(format!("Install PaddleOCR PP-OCRv5 Arabic before OCR ({})", err.unwrap_or_default())); }
        let runtime = liteparse::ocr::ocria::default_model_dir().map(|d| d.join("runtime").join(liteparse::ocr::ocria::RUNTIME_LIB)).filter(|p| p.is_file());
        *slot = Some(Arc::new(paddle::Paddle::load(&dir, runtime.as_deref())?));
    }
    let engine = slot.as_ref().ok_or("Paddle engine state")?;
    let lines = engine.run(data, width, height)?;
    let (det_ms, rec_ms) = engine.timings();
    Ok(serde_json::json!({
        "det_ms": det_ms, "rec_ms": rec_ms,
        "text": lines.iter().map(|l| l.text.clone()).collect::<Vec<_>>().join("\n"),
        "lines": lines.iter().map(|l| serde_json::json!({"text":l.text,"score":l.score,"box":l.box_})).collect::<Vec<_>>()
    }))
}

fn paddle_status() -> serde_json::Value {
    let dir = paddle::model_dir(&data_root());
    let (ok, bytes, error) = paddle::verify(&dir);
    serde_json::json!({"installed":ok,"verified":ok,"bytes":bytes,"dir":dir,"error":error})
}

fn paddle_install() -> Result<(), String> {
    let job = paddle_job().clone();
    job.running.compare_exchange(false,true,Ordering::SeqCst,Ordering::Relaxed).map_err(|_|"PaddleOCR download already running".to_string())?;
    job.cancel.store(false,Ordering::Relaxed);
    job.bytes.store(0,Ordering::Relaxed);
    *job.error.lock().unwrap()=None;
    *job.stage.lock().unwrap()="preparing download".into();
    std::thread::spawn(move||{
        let result = (|| -> Result<(),String> {
            let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|e|e.to_string())?;
            rt.block_on(async {
                let dir = paddle::model_dir(&data_root());
                std::fs::create_dir_all(&dir).map_err(|e|e.to_string())?;
                let client = reqwest::Client::new();
                for (name,url) in paddle::downloads() {
                    if job.cancel.load(Ordering::Relaxed) { return Err("PaddleOCR download cancelled; partial files kept".into()) }
                    *job.stage.lock().unwrap()=format!("Downloading {}",name);
                    let path = dir.join(name);
                    let part = dir.join(format!("{}.part",name));
                    let mut resp = client.get(url).send().await.map_err(|e|format!("{name}: {e}"))?.error_for_status().map_err(|e|format!("{name}: {e}"))?;
                    if let Some(len) = resp.content_length() { job.total.fetch_add(len,Ordering::Relaxed); }
                    use std::io::Write;
                    let mut out = std::fs::File::create(&part).map_err(|e|e.to_string())?;
                    while let Some(chunk) = resp.chunk().await.map_err(|e|e.to_string())? {
                        if job.cancel.load(Ordering::Relaxed) { return Err("PaddleOCR download cancelled; partial files kept".into()) }
                        out.write_all(&chunk).map_err(|e|e.to_string())?;
                        job.bytes.fetch_add(chunk.len() as u64,Ordering::Relaxed);
                    }
                    out.flush().map_err(|e|e.to_string())?;
                    drop(out);
                    if std::fs::metadata(&part).map(|m|m.len()).unwrap_or(0) < 1024 { return Err(format!("{name} download was empty")) }
                    std::fs::rename(&part,&path).map_err(|e|e.to_string())?;
                }
                *job.stage.lock().unwrap()="Building the character dictionary".into();
                let yml = std::fs::read_to_string(dir.join("rec.yml")).map_err(|e|e.to_string())?;
                let dict = paddle::dict_from_yml(&yml)?;
                std::fs::write(dir.join(paddle::DICT_FILE), dict.join("\n")).map_err(|e|e.to_string())?;
                let (ok,_,err) = paddle::verify(&dir);
                if !ok { return Err(format!("Install check failed: {}", err.unwrap_or_default())) }
                *PADDLE.lock().map_err(|_|"engine state".to_string())? = None;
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
 std::thread::spawn(move||{let rt=tokio::runtime::Builder::new_current_thread().enable_all().build();let result=match rt{Err(e)=>Err(e.to_string()),Ok(rt)=>rt.block_on(async{let stage=data.join("downloads").join("ocria-nano-1.5");std::fs::create_dir_all(&stage).map_err(|e|e.to_string())?;let files=OCRIA_NANO_FILES.iter().filter(|f|!f.name.ends_with(".u8.onnx")||cfg!(target_arch="x86_64")).collect::<Vec<_>>();job.total.store(files.iter().map(|f|f.size).sum(),Ordering::Relaxed);for f in &files{if job.cancel.load(Ordering::Relaxed){return Err("Model download cancelled; verified files and partial files retained".into())}*job.stage.lock().unwrap()=format!("Downloading {}",f.name);let p=stage.join(f.name);if p.exists()&&p.metadata().map(|m|m.len()==f.size).unwrap_or(false)&&sha256(&p).ok().as_deref()==Some(f.sha256){job.bytes.fetch_add(f.size,Ordering::Relaxed);continue}fetch_pinned(f,&stage,job.clone()).await?;}*job.stage.lock().unwrap()="Saving model licence".into();let license=stage.join("LICENSE");if !license.exists(){let bytes=reqwest::get(format!("{MODEL_BASE_URL}/LICENSE")).await.map_err(|e|e.to_string())?.error_for_status().map_err(|e|e.to_string())?.bytes().await.map_err(|e|e.to_string())?;std::fs::write(license,bytes).map_err(|e|e.to_string())?;}*job.stage.lock().unwrap()="Installing verified model and ONNX Runtime".into();let options=PullOptions{from:Some(stage),quiet:true};tokio::select!{result=models::pull("ocria-nano@1.5.0",&options)=>result.map_err(|e|e.to_string()),_ = async{loop{if job.cancel.load(Ordering::Relaxed){break}tokio::time::sleep(std::time::Duration::from_millis(120)).await}}=>Err("Model installation cancelled; verified model files are retained for retry".into())}})};if let Err(e)=result{*job.error.lock().unwrap()=Some(e.clone());*job.stage.lock().unwrap()=if e.contains("cancelled"){"cancelled".into()}else{"failed; retry is available".into()}}else{*job.stage.lock().unwrap()="complete".into()}job.running.store(false,Ordering::Release);});Ok(())
}
#[derive(serde::Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum Request { Status, PrepareModel, InstallModel, CancelModel, DownloadStatus, PageCount { path: String }, PageSize { path: String, page: i32 }, LoadImage { path: String }, Render { path: String, page: i32, width: i32, rotation: i32 }, Text { path: String, page: i32 }, TextPages { path: String }, OcrImage { data: String, width: u32, height: u32 }, OcrPaddle { data: String, width: u32, height: u32 }, PaddleStatus, PaddleInstall, PaddleCancel, PaddleDownloadStatus, PaddleRemove }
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
 Request::OcrImage{data,width,height}=>{let bytes=base64::engine::general_purpose::STANDARD.decode(data).map_err(|e|e.to_string())?;let text=recognize_image(&bytes,width,height)?;Ok(serde_json::json!({"text":text}))},
 Request::OcrPaddle{data,width,height}=>{let bytes=base64::engine::general_purpose::STANDARD.decode(data).map_err(|e|e.to_string())?;paddle_ocr(&bytes,width,height)},
 Request::PaddleStatus=>Ok(paddle_status()),
 Request::PaddleInstall=>{paddle_install()?;Ok(serde_json::json!({"started":true}))},
 Request::PaddleCancel=>{paddle_job().cancel.store(true,Ordering::Relaxed);Ok(serde_json::json!({"cancel_requested":true}))},
 Request::PaddleDownloadStatus=>{let j=paddle_job();Ok(serde_json::json!({"running":j.running.load(Ordering::Acquire),"bytes":j.bytes.load(Ordering::Relaxed),"total":j.total.load(Ordering::Relaxed),"stage":j.stage.lock().unwrap().clone(),"error":j.error.lock().unwrap().clone()}))},
 Request::PaddleRemove=>{stop_paddle_child();let dir=paddle::model_dir(&data_root());if dir.exists(){std::fs::remove_dir_all(&dir).map_err(|e|e.to_string())?}Ok(serde_json::json!({"removed":true,"dir":dir}))}
} }
fn main(){let data=std::env::var_os("MOSS_DATA_DIR").map(PathBuf::from).unwrap_or_else(||PathBuf::from(r"D:\App Window\MOSS OCR Studio\data"));std::env::set_var("LITEPARSE_MODEL_DIR",data.join("models"));if std::env::args().any(|x|x=="--paddle-worker"){paddle_worker_loop();return}if std::env::args().any(|x|x=="--worker"){for line in io::stdin().lock().lines(){let r=match line{Ok(s)=>match serde_json::from_str::<Request>(&s){Ok(q)=>match process(q){Ok(v)=>Response{ok:true,result:Some(v),error:None},Err(e)=>Response{ok:false,result:None,error:Some(e)}},Err(e)=>Response{ok:false,result:None,error:Some(e.to_string())}},Err(e)=>Response{ok:false,result:None,error:Some(e.to_string())}};println!("{}",serde_json::to_string(&r).unwrap());}return} let app=tauri::Builder::default().manage(DownloadState(Arc::new(Mutex::new(DownloadProgress::default())))).plugin(tauri_plugin_dialog::init()).plugin(tauri_plugin_fs::init()).invoke_handler(tauri::generate_handler![model_status,install_model,parse_document,ocr_image,capture_screen_region]).run(tauri::generate_context!());if let Err(e)=app{eprintln!("failed to launch Tauri: {e}")}}
