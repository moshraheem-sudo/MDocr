import { useEffect, useRef, useState } from "react";
import * as pdfjsLib from "pdfjs-dist";
import workerUrl from "pdfjs-dist/build/pdf.worker.min.mjs?url";
import { open } from "@tauri-apps/plugin-dialog";
import { invoke } from "@tauri-apps/api/core";
import "pdfjs-dist/web/pdf_viewer.css";

pdfjsLib.GlobalWorkerOptions.workerSrc = workerUrl;
type Pdf = pdfjsLib.PDFDocumentProxy;
type DocumentTab = { name: string; file: File; pdf: Pdf; page: number };
type ModelStatus = { engine_version: string; model_version: string; installed: boolean; installed_bytes: number; downloaded_bytes: number; expected_model_bytes: number; running: boolean; error: string | null };

export default function App() {
  const [tabs, setTabs] = useState<DocumentTab[]>([]);
  const [active, setActive] = useState(0);
  const [zoom, setZoom] = useState(1);
  const [error, setError] = useState("");
  const [result, setResult] = useState("");
  const canvas = useRef<HTMLCanvasElement>(null);
  const textLayer = useRef<HTMLDivElement>(null);
  const [model, setModel] = useState<ModelStatus | null>(null);
  const [extracting, setExtracting] = useState(false);
  const [selectRegion, setSelectRegion] = useState(false);
  const selection = useRef({ startX: 0, startY: 0, endX: 0, endY: 0 });
  const tab = tabs[active];

  useEffect(() => {
    const refresh = () => { void invoke<ModelStatus>("model_status").then(setModel).catch(() => {}); };
    refresh();
    const timer = window.setInterval(refresh, 500);
    return () => window.clearInterval(timer);
  }, []);

  async function downloadModel() {
    try { await invoke("install_model"); setError(""); }
    catch (e) { setError(String(e)); }
  }

  async function extract() {
    if (!tab) return;
    setExtracting(true);
    try {
      const bytes = Array.from(new Uint8Array(await tab.file.arrayBuffer()));
      setResult(await invoke<string>("parse_document", { bytes }));
      setError("");
    } catch (e) { setError(String(e)); }
    finally { setExtracting(false); }
  }

  async function ocrPixels(data: Uint8ClampedArray | Uint8Array, width: number, height: number) {
    setExtracting(true);
    try {
      setResult(await invoke<string>("ocr_image", { data: Array.from(data), width, height }));
      setError("");
    } catch (e) { setError(String(e)); }
    finally { setExtracting(false); }
  }

  async function snipScreen() {
    try {
      const dataUrl = await invoke<string | null>("capture_screen_region");
      if (!dataUrl) return;
      const image = new Image(); image.src = dataUrl;
      await image.decode();
      const c = document.createElement("canvas"); c.width = image.naturalWidth; c.height = image.naturalHeight;
      const ctx = c.getContext("2d"); if (!ctx) throw new Error("Could not read captured region");
      ctx.drawImage(image, 0, 0);
      await ocrPixels(ctx.getImageData(0, 0, c.width, c.height).data, c.width, c.height);
    } catch (e) { setError(String(e)); }
  }

  async function ocrCanvasRegion() {
    if (!canvas.current) return;
    const rect = canvas.current.getBoundingClientRect();
    const x1 = Math.max(0, Math.floor((Math.min(selection.current.startX, selection.current.endX) - rect.left) * canvas.current.width / rect.width));
    const y1 = Math.max(0, Math.floor((Math.min(selection.current.startY, selection.current.endY) - rect.top) * canvas.current.height / rect.height));
    const x2 = Math.min(canvas.current.width, Math.ceil((Math.max(selection.current.startX, selection.current.endX) - rect.left) * canvas.current.width / rect.width));
    const y2 = Math.min(canvas.current.height, Math.ceil((Math.max(selection.current.startY, selection.current.endY) - rect.top) * canvas.current.height / rect.height));
    if (x2 - x1 < 8 || y2 - y1 < 8) { setSelectRegion(false); return; }
    const crop = document.createElement("canvas"); crop.width = x2 - x1; crop.height = y2 - y1;
    const ctx = crop.getContext("2d"); if (!ctx) return;
    ctx.drawImage(canvas.current, x1, y1, crop.width, crop.height, 0, 0, crop.width, crop.height);
    setSelectRegion(false);
    await ocrPixels(ctx.getImageData(0, 0, crop.width, crop.height).data, crop.width, crop.height);
  }

  async function addFile(file: File) {
    if (!file.name.toLowerCase().endsWith(".pdf")) { setError("Choose a PDF document."); return; }
    try {
      const pdf = await pdfjsLib.getDocument({ data: await file.arrayBuffer() }).promise;
      setTabs(current => [...current, { name: file.name, file, pdf, page: 1 }]);
      setActive(tabs.length);
      setResult(""); setError("");
    } catch (e) { setError(String(e)); }
  }

  async function chooseFile() {
    const path = await open({ multiple: false, filters: [{ name: "PDF", extensions: ["pdf"] }] });
    if (!path) return;
    try {
      const { readFile } = await import("@tauri-apps/plugin-fs");
      const bytes = await readFile(path);
      await addFile(new File([bytes], path.split(/[\/]/).pop() || "document.pdf", { type: "application/pdf" }));
    } catch (e) { setError(String(e)); }
  }

  function changePage(page: number) { setTabs(current => current.map((item, i) => i === active ? { ...item, page } : item)); }
  useEffect(() => {
    if (!tab || !canvas.current) return;
    let cancelled = false;
    let task: { cancel: () => void; promise: Promise<void> } | undefined;
    (async () => {
      try {
        const page = await tab.pdf.getPage(tab.page);
        if (cancelled || !canvas.current) return;
        const viewport = page.getViewport({ scale: zoom });
        const ctx = canvas.current.getContext("2d");
        if (!ctx) return;
        canvas.current.width = Math.ceil(viewport.width);
        canvas.current.height = Math.ceil(viewport.height);
        task = page.render({ canvasContext: ctx, viewport });
        await task.promise;
        if (cancelled || !textLayer.current) return;
        textLayer.current.replaceChildren();
        textLayer.current.style.width = `${viewport.width}px`;
        textLayer.current.style.height = `${viewport.height}px`;
        textLayer.current.style.setProperty("--scale-factor", String(zoom));
        const textContent = await page.getTextContent();
        if (!cancelled) await new pdfjsLib.TextLayer({ textContentSource: textContent, container: textLayer.current, viewport }).render();
      } catch (e) { if (!cancelled && !(e instanceof Error && e.name === "RenderingCancelledException")) setError(String(e)); }
    })();
    return () => { cancelled = true; task?.cancel(); };
  }, [tab, zoom]);

  return <div className="app" onDragOver={e => e.preventDefault()} onDrop={e => { e.preventDefault(); const file = e.dataTransfer.files[0]; if (file) void addFile(file); }}>
    <header><strong>MOSS <span>OCR Studio</span></strong><nav><button onClick={() => void chooseFile()}>Open PDF</button><button disabled={!tab} onClick={() => changePage(Math.max(1, tab.page - 1))}>◀</button><span>{tab ? `${tab.page} / ${tab.pdf.numPages}` : "No document"}</span><button disabled={!tab} onClick={() => changePage(Math.min(tab.pdf.numPages, tab.page + 1))}>▶</button><button onClick={() => setZoom(Math.max(.5, zoom - .25))}>−</button><span>{Math.round(zoom * 100)}%</span><button onClick={() => setZoom(Math.min(3, zoom + .25))}>+</button><button disabled={!tab || !model?.installed} onClick={() => setSelectRegion(v => !v)}>{selectRegion ? "Cancel region" : "OCR region"}</button><button disabled={!model?.installed || extracting} onClick={() => void snipScreen()}>Smart Snip</button></nav></header>
    <div className="tabs">{tabs.map((item, i) => <button key={`${item.name}-${i}`} className={i === active ? "selected" : ""} onClick={() => setActive(i)}>{item.name}</button>)}</div>
    <div className="body"><aside><h3>Pages</h3>{tab && Array.from({ length: tab.pdf.numPages }, (_, i) => <button key={i} className={i + 1 === tab.page ? "selected" : ""} onClick={() => changePage(i + 1)}>Page {i + 1}</button>)}</aside><main>{tab ? <div className={`pdf-page${selectRegion ? " selecting" : ""}`} onPointerDown={e => { if (selectRegion) { selection.current.startX=e.clientX; selection.current.startY=e.clientY; selection.current.endX=e.clientX; selection.current.endY=e.clientY; (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId); } }} onPointerMove={e => { if (selectRegion && e.buttons) { selection.current.endX=e.clientX; selection.current.endY=e.clientY; } }} onPointerUp={() => { if (selectRegion) void ocrCanvasRegion(); }}><canvas ref={canvas}/><div ref={textLayer} className="textLayer"/></div> : <div className="empty"><h1>Your document workspace</h1><p>Open or drop a PDF to begin reading.</p><button onClick={() => void chooseFile()}>Open PDF</button></div>}</main><section><h3>OCRia-nano 1.5</h3><p className="notice">Model weights have a separate license. Review <a href="https://huggingface.co/llamaindex/OCRia-nano/blob/main/LICENSE" target="_blank" rel="noreferrer">the official terms</a> before downloading. Personal and research use is subject to those terms.</p><p className="notice">{model?.installed ? `Installed: ${(model.installed_bytes / 1e6).toFixed(1)} MB` : model?.running ? `Downloading: ${(model.downloaded_bytes / 1e6).toFixed(1)} MB of at least ${(model.expected_model_bytes / 1e6).toFixed(1)} MB of model files` : "Model not installed"}</p>{model?.error && <p className="notice">{model.error}</p>}<button disabled={model?.running} onClick={() => void downloadModel()}>{model?.running ? "Downloading…" : model?.installed ? "Repair / update model" : "Download official model"}</button><button disabled={!tab || !model?.installed || extracting} onClick={() => void extract()}>{extracting ? "Extracting…" : "Extract with OCRia"}</button><button disabled={!model?.installed || extracting} onClick={() => void snipScreen()}>Smart Snip screen</button><h3>Extracted text</h3><textarea aria-label="Extracted text" value={result} onChange={e => setResult(e.target.value)} placeholder="OCRia output will appear here."/></section></div>
    <footer><span>{error || (tab ? tab.name : "Ready")}</span><span>OCRia model: {model?.installed ? "installed" : model?.running ? "downloading" : "not installed"}</span></footer>
  </div>;
}
