//! PaddleOCR-family ONNX OCR on ONNX Runtime, profile based.
//!
//! Profiles: `ar` PP-OCRv5 Arabic (default, unchanged), `en` PP-OCRv5 English,
//! `sq-tiny`/`sq-small`/`sq-medium` SquiddleOCR PP-OCRv6 recognizers (ONNX
//! conversions of Kraken's models). English and Squiddle profiles reuse the
//! Arabic profile's PP-OCRv5 detector weights - no duplicated detector.
//! Detection: PP-OCRv5_mobile_det DB, threshold 0.3, box score 0.6, unclip 1.0,
//! short side 640 / long cap 1280, multiples of 32 (measured tuning, see below).
//! Recognition: CTC greedy decode over the profile dictionary (class 0 blank,
//! classes 1..=dict are dictionary entries, any further class is a space),
//! input height 48 (PP-OCRv5) or 96 (Squiddle PP-OCRv6) per profile; a wrong
//! height fails honestly at run time. RTL profiles convert visual-order Arabic
//! lines back to logical order; LTR profiles return text as decoded.
//!
//! Both sessions stay loaded for the life of the worker process. Only one
//! profile's sessions are resident at a time (switching profiles replaces them).

use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};

use image::{imageops, RgbImage};
use ort::session::Session;
use ort::value::Tensor;

/// Detector input: small pages are enlarged to this short side, large pages reduced to
/// `DET_LONG_CAP` on the long side. The recogniser always crops from the full-resolution page,
/// so this only trades detection cost against box precision: on a 200 DPI A4 page 1280 costs
/// 0.86 s and 2000 costs 2.0 s, with the same five lines found.
const DET_SIDE: f32 = 640.0;
const DET_LONG_CAP: f32 = 1280.0;
const DET_THRESH: f32 = 0.3;
const BOX_THRESH: f32 = 0.6;
/// Box expansion. Measured on the Arabic corpus: 1.0 reads both test pages without an error,
/// 1.5 loses characters on some lines, 0.5 keeps a little too much of the line edges.
const UNCLIP: f32 = 1.0;
const REC_H: usize = 48;

pub const DET_FILE: &str = "det.onnx";
pub const REC_FILE: &str = "rec.onnx";
pub const DICT_FILE: &str = "rec_dict.txt";

pub struct Paddle {
    det: Mutex<Session>,
    rec: Mutex<Session>,
    dict: Vec<String>,
    rtl: bool,
    rec_h: usize,
    det_ms: std::sync::atomic::AtomicU64,
    rec_ms: std::sync::atomic::AtomicU64,
}

/// A recognised line: text in logical order, confidence, and its box in page pixels.
pub struct Line {
    pub text: String,
    pub score: f32,
    pub box_: [f32; 4],
}

fn is_arabic(c: char) -> bool {
    ('\u{0600}'..='\u{06ff}').contains(&c)
        || ('\u{0750}'..='\u{077f}').contains(&c)
        || ('\u{08a0}'..='\u{08ff}').contains(&c)
        || ('\u{fb50}'..='\u{fdfF}').contains(&c)
        || ('\u{fe70}'..='\u{feff}').contains(&c)
}

/// PaddleOCR reads a line in image order (left to right of the picture), which for Arabic is
/// the reverse of reading order. Turn the runs back: split the line into right-to-left,
/// left-to-right and neutral runs, give each neutral run the direction of its neighbours,
/// then reverse the order of the runs and the characters of the right-to-left ones. A pure
/// English line is left unchanged.
pub fn visual_to_logical(text: &str) -> String {
    if !text.chars().any(is_arabic) {
        return text.to_string();
    }
    let class = |c: char| -> u8 {
        if is_arabic(c) {
            1
        } else if c.is_ascii_alphanumeric() || ('\u{0660}'..='\u{0669}').contains(&c) {
            2
        } else {
            0
        }
    };
    let mut runs: Vec<(u8, String)> = Vec::new();
    for c in text.chars() {
        let k = class(c);
        match runs.last_mut() {
            Some((kind, s)) if *kind == k => s.push(c),
            _ => runs.push((k, c.to_string())),
        }
    }
    let kinds: Vec<u8> = runs.iter().map(|(k, _)| *k).collect();
    for i in 0..runs.len() {
        if runs[i].0 != 0 {
            continue;
        }
        let prev = kinds[..i].iter().rev().find(|k| **k != 0).copied();
        let next = kinds[i + 1..].iter().find(|k| **k != 0).copied();
        runs[i].0 = match (prev, next) {
            (Some(p), Some(n)) => if p == n { p } else { n },
            (Some(p), None) => p,
            (None, Some(n)) => n,
            (None, None) => 1,
        };
    }
    let mut out = String::with_capacity(text.len());
    for (kind, s) in runs.iter().rev() {
        if *kind == 1 {
            out.extend(s.chars().rev());
        } else {
            out.push_str(s);
        }
    }
    out
}

fn env(runtime: Option<&Path>) -> Result<&'static ort::environment::Environment, String> {
    static ENV: OnceLock<Result<ort::environment::Environment, String>> = OnceLock::new();
    let r = ENV.get_or_init(|| {
        let builder = match runtime {
            Some(p) => ort::init_from(p).map_err(|e| format!("ONNX Runtime: {e}"))?,
            None => ort::init(),
        };
        builder.build().map_err(|e| e.to_string())
    });
    r.as_ref().map_err(Clone::clone)
}

fn session(path: &Path, runtime: Option<&Path>, threads: usize) -> Result<Session, String> {
    if !path.is_file() {
        return Err(format!("Missing {}", path.display()));
    }
    let e = env(runtime)?;
    let cpu = ort::ep::CPU::default().with_arena_allocator(false).build();
    let b = Session::builder(e).map_err(|x| x.to_string())?;
    let b = b
        .with_auto_device(ort::session::builder::AutoDevicePolicy::PreferCPU)
        .map_err(|x| x.to_string())?
        .with_execution_providers([cpu])
        .map_err(|x| x.to_string())?;
    let mut b = b
        .with_independent_thread_pool()
        .and_then(|b| b.with_intra_threads(threads))
        .and_then(|b| b.with_intra_op_spinning(false))
        .map_err(|x| x.to_string())?;
    b.commit_from_file(path).map_err(|x| x.to_string())
}

impl Paddle {
    pub fn load(dir: &Path, runtime: Option<&Path>) -> Result<Self, String> {
        Self::load_profile(dir, dir, runtime, &profile("ar").unwrap())
    }

    /// Load the shared detector and this profile's recognizer from their
    /// respective directories. Profiles with `shared_det` reuse the Arabic
    /// Paddle model's detector without copying its weights.
    pub fn load_profile(det_dir: &Path, rec_dir: &Path, runtime: Option<&Path>, prof: &Profile) -> Result<Self, String> {
        // Safe Mode: cap ONNX threads at 2 (env MOSS_ORT_THREADS may lower it to 1-2; never above 2 in Safe Mode).
        let env_threads = std::env::var("MOSS_ORT_THREADS").ok().and_then(|v| v.parse::<usize>().ok());
        let threads = env_threads.map(|n| n.clamp(1, 2)).unwrap_or_else(|| std::thread::available_parallelism().map(|n| n.get()).unwrap_or(2).min(2));
        let det = session(&det_dir.join(DET_FILE), runtime, threads)?;
        let rec = session(&rec_dir.join(REC_FILE), runtime, threads)?;
        let raw = std::fs::read_to_string(rec_dir.join(DICT_FILE)).map_err(|e| format!("rec_dict.txt: {e}"))?;
        let dict: Vec<String> = raw.lines().map(|l| l.to_string()).collect();
        if dict.len() < 100 {
            return Err("rec_dict.txt has too few characters".into());
        }
        Ok(Paddle { det: Mutex::new(det), rec: Mutex::new(rec), dict, rtl: prof.rtl, rec_h: prof.rec_height as usize, det_ms: Default::default(), rec_ms: Default::default() })
    }

    /// Recognise one RGBA page image.
    pub fn run(&self, rgba: &[u8], width: u32, height: u32) -> Result<Vec<Line>, String> {
        if width == 0 || height == 0 || rgba.len() != width as usize * height as usize * 4 {
            return Err("Invalid captured image".into());
        }
        let mut img = RgbImage::new(width, height);
        for (i, px) in rgba.chunks_exact(4).enumerate() {
            img.as_mut()[i * 3] = px[0];
            img.as_mut()[i * 3 + 1] = px[1];
            img.as_mut()[i * 3 + 2] = px[2];
        }
        self.run_rgb(&img)
    }

    /// Milliseconds spent in detection and in recognition of the last page.
    pub fn timings(&self) -> (f64, f64) { (self.det_ms.load(std::sync::atomic::Ordering::Relaxed) as f64, self.rec_ms.load(std::sync::atomic::Ordering::Relaxed) as f64) }

    pub fn run_rgb(&self, img: &RgbImage) -> Result<Vec<Line>, String> {
        let started = std::time::Instant::now();
        let (w, h) = (img.width() as f32, img.height() as f32);
        // Detector input: short side at least DET_SIDE, long side at most DET_LONG_CAP, /32.
        let mut ratio = if w.min(h) < DET_SIDE { DET_SIDE / w.min(h) } else { 1.0 };
        if w.max(h) * ratio > DET_LONG_CAP {
            ratio = DET_LONG_CAP / w.max(h);
        }
        let nw = ((w * ratio / 32.0).round() as u32 * 32).max(32);
        let nh = ((h * ratio / 32.0).round() as u32 * 32).max(32);
        let small = imageops::resize(img, nw, nh, imageops::FilterType::Triangle);

        let mean = [0.485f32, 0.456, 0.406];
        let std = [0.229f32, 0.224, 0.225];
        let plane = (nw * nh) as usize;
        let mut input = vec![0f32; plane * 3];
        for (i, px) in small.as_raw().chunks_exact(3).enumerate() {
            for c in 0..3 {
                input[c * plane + i] = (px[c] as f32 / 255.0 - mean[c]) / std[c];
            }
        }

        let t = Tensor::from_array(([1usize, 3, nh as usize, nw as usize], input)).map_err(|e| e.to_string())?;
        let prob = {
            let mut det = self.det.lock().map_err(|_| "detector busy")?;
            let out = det.run(ort::inputs!["x" => t]).map_err(|e| e.to_string())?;
            let (shape, data) = out[0].try_extract_tensor::<f32>().map_err(|e| e.to_string())?;
            if shape.len() != 4 {
                return Err(format!("unexpected detector output shape {shape:?}"));
            }
            data.to_vec()
        };
        let det_ms = started.elapsed().as_millis() as u64;
        self.det_ms.store(det_ms, std::sync::atomic::Ordering::Relaxed);
        let rec_started = std::time::Instant::now();
        let boxes = db_boxes(&prob, nw as usize, nh as usize, w / nw as f32, h / nh as f32);

        let mut lines = Vec::new();
        for b in &boxes {
            // A small margin keeps ascenders, descenders and diacritics inside the crop.
            let pad = ((b[3] - b[1]) * 0.02).max(1.0);
            let x0 = (b[0] - pad).floor().max(0.0) as u32;
            let y0 = (b[1] - pad).floor().max(0.0) as u32;
            let x1 = (b[2] + pad).ceil().min(w).max(x0 as f32 + 1.0) as u32;
            let y1 = (b[3] + pad).ceil().min(h).max(y0 as f32 + 1.0) as u32;
            let crop = image::imageops::crop_imm(img, x0, y0, x1 - x0, y1 - y0).to_image();
            let (ch, cw) = (crop.height() as f32, crop.width() as f32);
            let rw = ((cw * self.rec_h as f32 / ch).round() as u32).max(16);
            let rz = imageops::resize(&crop, rw, self.rec_h as u32, imageops::FilterType::CatmullRom);
            let plane = (rw as usize) * self.rec_h;
            let mut input = vec![0f32; plane * 3];
            for (i, px) in rz.as_raw().chunks_exact(3).enumerate() {
                for c in 0..3 {
                    input[c * plane + i] = (px[c] as f32 / 255.0 - 0.5) / 0.5;
                }
            }
            let t = Tensor::from_array(([1usize, 3, self.rec_h, rw as usize], input)).map_err(|e| e.to_string())?;
            let (text, score) = {
                let mut rec = self.rec.lock().map_err(|_| "recogniser busy")?;
                let out = rec.run(ort::inputs!["x" => t]).map_err(|e| e.to_string())?;
                let (shape, data) = out[0].try_extract_tensor::<f32>().map_err(|e| e.to_string())?;
                if shape.len() != 3 {
                    return Err(format!("unexpected recogniser output shape {shape:?}"));
                }
                decode(&data, shape[1] as usize, shape[2] as usize, &self.dict)
            };
            let text = text.trim().to_string();
            if !text.is_empty() {
                lines.push(Line { text: if self.rtl { visual_to_logical(&text) } else { text }, score, box_: *b });
            }
        }
        self.rec_ms.store(rec_started.elapsed().as_millis() as u64, std::sync::atomic::Ordering::Relaxed);
        Ok(lines)
    }
}

/// Greedy CTC decode of `steps x classes` logits: class 0 is blank, class i > 0 is `dict[i-1]`,
/// and the last class is a space.
fn decode(data: &[f32], steps: usize, classes: usize, dict: &[String]) -> (String, f32) {
    let mut text = String::new();
    let mut score = 0f64;
    let mut n = 0usize;
    let mut prev = 0usize;
    for s in 0..steps {
        let row = &data[s * classes..(s + 1) * classes];
        let (mut best, mut besti) = (f32::MIN, 0usize);
        for (i, v) in row.iter().enumerate() {
            if *v > best {
                best = *v;
                besti = i;
            }
        }
        if besti != 0 && besti != prev {
            if besti <= dict.len() {
                text.push_str(&dict[besti - 1]);
            } else {
                text.push(' ');
            }
            score += best as f64;
            n += 1;
        }
        prev = besti;
    }
    (text, if n > 0 { (score / n as f64) as f32 } else { 0.0 })
}

/// DB post-processing: connected regions of the probability map, scored, expanded and sorted
/// into reading order. Boxes come back in page pixels.
fn db_boxes(prob: &[f32], w: usize, h: usize, sx: f32, sy: f32) -> Vec<[f32; 4]> {
    let mut label = vec![0u32; w * h];
    let mut boxes: Vec<[f32; 4]> = Vec::new();
    let mut next = 0u32;
    let mut stack: Vec<usize> = Vec::new();
    for start in 0..w * h {
        if label[start] != 0 || prob[start] <= DET_THRESH {
            continue;
        }
        next += 1;
        label[start] = next;
        stack.push(start);
        let (mut x0, mut y0, mut x1, mut y1) = (w, h, 0usize, 0usize);
        let (mut area, mut sum) = (0usize, 0f64);
        while let Some(p) = stack.pop() {
            let (x, y) = (p % w, p / w);
            area += 1;
            sum += prob[p] as f64;
            x0 = x0.min(x);
            y0 = y0.min(y);
            x1 = x1.max(x);
            y1 = y1.max(y);
            for (dx, dy) in [(0i32, 1i32), (0, -1), (1, 0), (-1, 0)] {
                let nx = x as i32 + dx;
                let ny = y as i32 + dy;
                if nx < 0 || ny < 0 || nx >= w as i32 || ny >= h as i32 {
                    continue;
                }
                let q = ny as usize * w + nx as usize;
                if label[q] == 0 && prob[q] > DET_THRESH {
                    label[q] = next;
                    stack.push(q);
                }
            }
        }
        let (bw, bh) = ((x1 - x0 + 1) as f32, (y1 - y0 + 1) as f32);
        if area < 3 || bh < 3.0 {
            continue;
        }
        let mean = sum / area as f64;
        if mean < BOX_THRESH as f64 {
            continue;
        }
        let d = bw * bh * UNCLIP / (2.0 * (bw + bh));
        boxes.push([
            ((x0 as f32 - d).max(0.0)) * sx,
            ((y0 as f32 - d).max(0.0)) * sy,
            ((x1 as f32 + d).min(w as f32)) * sx,
            ((y1 as f32 + d).min(h as f32)) * sy,
        ]);
    }
    // Reading order: band by vertical centre (10 px bands at detector scale), then left to right.
    let band = 10.0 / sy.max(0.001);
    boxes.sort_by(|a, b| {
        let ca = (a[1] + a[3]) * 0.5;
        let cb = (b[1] + b[3]) * 0.5;
        let ba = (ca / band) as i64;
        let bb = (cb / band) as i64;
        ba.cmp(&bb).then(a[0].partial_cmp(&b[0]).unwrap_or(std::cmp::Ordering::Equal))
    });
    boxes
}

/// Model directory for the Paddle engine inside the data root.
pub fn model_dir(root: &Path) -> PathBuf {
    root.join("models").join("paddle-ppocrv5-ar")
}

/// Files the engine needs, with the download source of the ones fetched from Hugging Face.
pub fn files() -> Vec<&'static str> {
    vec![DET_FILE, "det.yml", REC_FILE, "rec.yml", DICT_FILE]
}

/// One downloadable file pinned by exact size and SHA-256, so an empty or
/// truncated response can never replace a valid file: the installer validates
/// the `.part` download against the pin before renaming anything.
/// `name` is the local filename the worker expects; `url` is the official
/// upstream filename (`inference.onnx` / `inference.yml` in each repository).
pub struct PinnedDownload {
    pub name: &'static str,
    pub url: &'static str,
    pub size: u64,
    /// Empty means integrity is size + contract checks only (no publisher hash used).
    pub sha256: &'static str,
    /// Substring the YAML must contain (empty = no marker check).
    pub marker: &'static str,
}

/// Download sources used by the installer (`rec_dict.txt` is built from `rec.yml`).
/// Detection: PaddlePaddle/PP-OCRv5_mobile_det_onnx; recognition:
/// PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx (both official repositories).
pub fn downloads() -> Vec<PinnedDownload> {
    vec![
        PinnedDownload {
            name: DET_FILE,
            url: "https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.onnx",
            size: 4_826_518,
            sha256: "a431985659dc921974177a95adcfbb90fd9e51989a5e04d70d0b75f597b6e61d",
            marker: "",
        },
        PinnedDownload {
            name: "det.yml",
            url: "https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.yml",
            size: 903,
            sha256: "98069072e1b6b37d727fd9d9f11725faa46d6ea0de012f2ed26caea011c37699",
            marker: "model_name: PP-OCRv5_mobile_det",
        },
        PinnedDownload {
            name: REC_FILE,
            url: "https://huggingface.co/PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.onnx",
            size: 7_998_947,
            sha256: "799113ebf267fbe742deb99eb36e8d42c9ddc5291ceacf92add41b4d52a59110",
            marker: "",
        },
        PinnedDownload {
            name: "rec.yml",
            url: "https://huggingface.co/PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.yml",
            size: 6_165,
            sha256: "21368419e6c016c31db55d316d59e11c128e1913e6e6fe10287084710043d3a6",
            marker: "model_name: arabic_PP-OCRv5_mobile_rec",
        },
    ]
}

/// One recognizer profile. English and Squiddle profiles share the Arabic
/// profile's detector directory (`shared_det`), so no detector is duplicated.
#[derive(Clone, Copy)]
pub struct Profile {
    pub id: &'static str,
    pub dir_name: &'static str,
    pub rtl: bool,
    pub shared_det: bool,
    /// True when the dictionary ships as a plain dict.txt that must be copied
    /// to rec_dict.txt (Squiddle); false when it is derived from rec.yml.
    pub dict_txt: bool,
    pub rec_marker: &'static str,
    /// Recognizer input height: PP-OCRv5 models use 48; Squiddle PP-OCRv6
    /// packages declare 96 px lines (their inference.yml/squiddle.json
    /// contract). A mismatch fails honestly at session run time, never silently.
    pub rec_height: u32,
}

pub fn profile(id: &str) -> Option<Profile> {
    Some(match id {
        "" | "ar" => Profile { id: "ar", dir_name: "paddle-ppocrv5-ar", rtl: true, shared_det: false, dict_txt: false, rec_marker: "model_name: arabic_PP-OCRv5_mobile_rec", rec_height: 48 },
        "en" => Profile { id: "en", dir_name: "paddle-ppocrv5-en", rtl: false, shared_det: true, dict_txt: false, rec_marker: "model_name: en_PP-OCRv5_mobile_rec", rec_height: 48 },
        "sq-tiny" => Profile { id: "sq-tiny", dir_name: "squiddle-ppocrv6-tiny-rec", rtl: true, shared_det: true, dict_txt: true, rec_marker: "", rec_height: 96 },
        "sq-small" => Profile { id: "sq-small", dir_name: "squiddle-ppocrv6-small-rec", rtl: true, shared_det: true, dict_txt: true, rec_marker: "", rec_height: 96 },
        "sq-medium" => Profile { id: "sq-medium", dir_name: "squiddle-ppocrv6-medium-rec", rtl: true, shared_det: true, dict_txt: true, rec_marker: "", rec_height: 96 },
        _ => return None,
    })
}

pub fn profile_dir(root: &Path, p: &Profile) -> PathBuf {
    root.join("models").join(p.dir_name)
}

/// File names each profile owns in its own directory (detector excluded when shared).
pub fn profile_files(p: &Profile) -> Vec<&'static str> {
    let mut v: Vec<&'static str> = if p.shared_det { vec![] } else { vec![DET_FILE, "det.yml"] };
    v.push(REC_FILE);
    v.push("rec.yml");
    if p.dict_txt { v.push("dict.txt"); }
    v.push(DICT_FILE);
    v
}

/// Downloads for a profile. SHA-256 pins are the publishers' file hashes
/// (Hugging Face LFS oid = SHA-256 of file content), verified at install and
/// inspection time. YAML/dict.txt pins carry an exact size only (no publisher
/// hash used) plus the contract checks in `inspect_at`.
pub fn downloads_profile(p: &Profile) -> Vec<PinnedDownload> {
    match p.id {
        "en" => vec![
            PinnedDownload { name: REC_FILE, url: "https://huggingface.co/PaddlePaddle/en_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.onnx", size: 7_848_423, sha256: "b5f833dfc5d0eb71da397b4efa06ebeee9b431b690a47d6af40d77d8eabc557f", marker: "" },
            PinnedDownload { name: "rec.yml", url: "https://huggingface.co/PaddlePaddle/en_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.yml", size: 3_964, sha256: "", marker: "model_name: en_PP-OCRv5_mobile_rec" },
        ],
        "sq-tiny" => vec![
            PinnedDownload { name: REC_FILE, url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_tiny_rec/inference.onnx", size: 3_153_019, sha256: "0500b067edb2e8a93545b66cec335e1d29703a4ba6ff284f28c778c72b7e52c2", marker: "" },
            PinnedDownload { name: "rec.yml", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_tiny_rec/inference.yml", size: 12_786, sha256: "", marker: "" },
            PinnedDownload { name: "dict.txt", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_tiny_rec/dict.txt", size: 5_615, sha256: "", marker: "" },
        ],
        "sq-small" => vec![
            PinnedDownload { name: REC_FILE, url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_small_rec/inference.onnx", size: 13_590_885, sha256: "4b6c9e60afefe9f1ec7db596d14e2a8ed39b48ad10730e335be339b7260d337e", marker: "" },
            PinnedDownload { name: "rec.yml", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_small_rec/inference.yml", size: 12_787, sha256: "", marker: "" },
            PinnedDownload { name: "dict.txt", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_small_rec/dict.txt", size: 5_615, sha256: "", marker: "" },
        ],
        "sq-medium" => vec![
            PinnedDownload { name: REC_FILE, url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_medium_rec/inference.onnx", size: 64_149_038, sha256: "518414e36752dc69f2205e962a219ab5098fdc2fdab31a074c8508f55737e529", marker: "" },
            PinnedDownload { name: "rec.yml", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_medium_rec/inference.yml", size: 12_788, sha256: "", marker: "" },
            PinnedDownload { name: "dict.txt", url: "https://huggingface.co/storytracer/squiddleocr/resolve/main/models/squiddle_PP-OCRv6_medium_rec/dict.txt", size: 5_615, sha256: "", marker: "" },
        ],
        _ => downloads(),
    }
}

/// Build `rec_dict.txt` from the `character_dict` list of `rec.yml`.
pub fn dict_from_yml(yml: &str) -> Result<Vec<String>, String> {
    let mut out = Vec::new();
    let mut inside = false;
    for line in yml.lines() {
        if !inside {
            if line.trim_start().starts_with("character_dict:") {
                inside = true;
            }
            continue;
        }
        let item = line.trim_start();
        let Some(rest) = item.strip_prefix("- ") else {
            if rest_is_end(item) {
                break;
            }
            continue;
        };
        let v = rest.trim();
        let v = if let Some(inner) = v.strip_prefix('\'').and_then(|s| s.strip_suffix('\'')) {
            inner.replace("''", "'")
        } else if let Some(inner) = v.strip_prefix('"').and_then(|s| s.strip_suffix('"')) {
            inner.to_string()
        } else {
            v.to_string()
        };
        out.push(v);
    }
    if out.len() < 100 {
        return Err("rec.yml has no character_dict".into());
    }
    Ok(out)
}

fn rest_is_end(item: &str) -> bool {
    !item.is_empty() && !item.starts_with('-') && !item.starts_with('#')
}

/// Full integrity inspection of the model directory. `state` is one of
/// not_installed / partial / repair_required / installed. "Installed" means
/// every required file exists, is non-empty, matches its pinned size and
/// SHA-256, the YAML configurations name the expected models, and
/// `rec_dict.txt` matches the `character_dict` parsed from `rec.yml`.
/// Inference readiness is separate and is only claimed after the worker
/// actually loads both ONNX sessions (see the `paddle_verify` command).
pub struct Inspection {
    pub state: String,
    pub bytes: u64,
    pub missing: Vec<String>,
    pub corrupt: Vec<String>,
    pub partials: Vec<String>,
    pub error: Option<String>,
}

fn sha256_hex(path: &Path) -> Option<String> {
    use sha2::{Digest, Sha256};
    let bytes = std::fs::read(path).ok()?;
    Some(format!("{:x}", Sha256::digest(bytes)))
}

pub fn inspect(dir: &Path) -> Inspection {
    inspect_at(dir, dir, &profile("ar").unwrap())
}

pub fn inspect_profile(root: &Path, p: &Profile) -> Inspection {
    let dir = profile_dir(root, p);
    let det_dir = if p.shared_det { model_dir(root) } else { dir.clone() };
    inspect_at(&dir, &det_dir, p)
}

fn inspect_at(dir: &Path, det_dir: &Path, p: &Profile) -> Inspection {
    let mut entries: Vec<(&str, PathBuf)> = Vec::new();
    entries.push((DET_FILE, det_dir.join(DET_FILE)));
    entries.push(("det.yml", det_dir.join("det.yml")));
    for name in profile_files(p) {
        if name == DET_FILE || name == "det.yml" { continue; }
        entries.push((name, dir.join(name)));
    }
    let required = entries.len();
    let mut bytes = 0u64;
    let mut missing: Vec<String> = Vec::new();
    let mut corrupt: Vec<String> = Vec::new();
    for (name, path) in &entries {
        match std::fs::metadata(path) {
            Ok(m) if m.len() > 0 => bytes += m.len(),
            _ => missing.push(name.to_string()),
        }
    }
    for pinned in downloads_profile(p) {
        let path = if pinned.name == DET_FILE || pinned.name == "det.yml" { det_dir.join(pinned.name) } else { dir.join(pinned.name) };
        if missing.iter().any(|n| n == pinned.name) {
            continue;
        }
        let len_ok = std::fs::metadata(&path).map(|m| m.len() == pinned.size).unwrap_or(false);
        let hash_ok = pinned.sha256.is_empty() || sha256_hex(&path).as_deref() == Some(pinned.sha256);
        if !len_ok || !hash_ok {
            corrupt.push(pinned.name.to_string());
        }
    }
    // YAML configuration and dictionary/recognition compatibility.
    let det_yml = std::fs::read_to_string(det_dir.join("det.yml")).unwrap_or_default();
    if !missing.iter().any(|n| n == "det.yml") && !det_yml.contains("model_name: PP-OCRv5_mobile_det") {
        corrupt.push("det.yml".to_string());
    }
    let rec_yml = std::fs::read_to_string(dir.join("rec.yml")).unwrap_or_default();
    let mut dict_expected: Option<Vec<String>> = None;
    if !missing.iter().any(|n| n == "rec.yml") {
        if !p.rec_marker.is_empty() && !rec_yml.contains(p.rec_marker) {
            corrupt.push("rec.yml".to_string());
        }
        if !p.dict_txt {
            match dict_from_yml(&rec_yml) {
                Ok(dict) => dict_expected = Some(dict),
                Err(_) => corrupt.push("rec.yml".to_string()),
            }
        }
    }
    if p.dict_txt && !missing.iter().any(|n| n == "dict.txt") {
        if let Ok(raw) = std::fs::read_to_string(dir.join("dict.txt")) {
            dict_expected = Some(raw.lines().map(|l| l.to_string()).collect());
        } else {
            corrupt.push("dict.txt".to_string());
        }
    }
    if !missing.iter().any(|n| n == DICT_FILE) {
        let local_ok = match (&dict_expected, std::fs::read_to_string(dir.join(DICT_FILE))) {
            (Some(expected), Ok(raw)) => {
                let local: Vec<String> = raw.lines().map(|l| l.to_string()).collect();
                local.len() >= 100 && &local == expected
            }
            _ => false,
        };
        if !local_ok {
            corrupt.push(DICT_FILE.to_string());
        }
    }
    corrupt.sort();
    corrupt.dedup();
    let partials: Vec<String> = profile_files(p)
        .into_iter()
        .filter(|name| {
            let base = if *name == DET_FILE || *name == "det.yml" { det_dir } else { dir };
            base.join(format!("{name}.part")).exists()
        })
        .map(|name| format!("{name}.part"))
        .collect();
    let state = if missing.len() == required {
        "not_installed"
    } else if !missing.is_empty() {
        "partial"
    } else if !corrupt.is_empty() {
        "repair_required"
    } else {
        "installed"
    };
    let error = if !missing.is_empty() {
        Some(format!("Missing: {}", missing.join(", ")))
    } else if !corrupt.is_empty() {
        Some(format!("Integrity check failed: {}", corrupt.join(", ")))
    } else {
        None
    };
    Inspection { state: state.to_string(), bytes, missing, corrupt, partials, error }
}

/// Compatibility wrapper: true only when the directory fully verifies.
pub fn verify(dir: &Path) -> (bool, u64, Option<String>) {
    let inspected = inspect(dir);
    (inspected.state == "installed", inspected.bytes, inspected.error)
}

pub fn verify_profile(root: &Path, p: &Profile) -> (bool, u64, Option<String>) {
    let inspected = inspect_profile(root, p);
    (inspected.state == "installed", inspected.bytes, inspected.error)
}
