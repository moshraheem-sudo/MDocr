# Checkpoint

Status: IN_PROGRESS — Phase 1/2.

Target: D:\App Window\MOSS OCR Studio. Existing project preserved; no Git operations.

## Verified
- Rust 1.99.1, Cargo 1.99.1, Node 24.22.1, npm 11.19.1, Git 2.56.1 installed.
- Visual Studio Build Tools 2022 with x64 C++ tools installed; WebView2 Runtime 158.0.4370.61 installed.
- npm install completed with cache on D; frontend `npm run build` passed after PDF text layer/model-manager changes (before latest CSS scale correction).
- LiteParse crate 2.23.3 source inspected; its official model package is OCRia-nano 1.5.0 and its pull API verifies pinned SHA-256 hashes.

## In progress / unresolved
- Rust `cargo build --release` is still resolving/downloading crates on D. No Windows EXE is verified yet.
- Model download, actual inference, Arabic/English OCR, PDF interaction, offline behavior, and packaging remain untested.
- The current downloader uses the official LiteParse pull API. It shows actual partial-file bytes, but cancellation, rollback, and detailed per-file speed are not implemented.

## Next exact action
Wait for Cargo resolution, fix compiler errors, build and launch the Tauri EXE; then download the original model via the in-app command, run Arabic/English samples offline, and record measured sizes and failures.

## Modified source SHA-256
- `package.json`: `216d78d6fc992d8383299693ba4b6241564aebbb89e262c809ff9aece8499693`
- `package-lock.json`: `ed990411e46191d8ed026fc1944d44b2a596fceecf1332d91b65c6426aec2278`
- `src/App.tsx`: `20744acb0716ab8ce7c3a9d027f477f57b6e0cc119f1bc97a25351375fd51551`
- `src/style.css`: `89213a603097cf0cf6dab446bd5ccbb68aaf251a072c9240005ff31fafa2de92`
- `src/vite-env.d.ts`: `424faf9241dd699dda995b367ed36665732da1e6ec1f33b2fd40394488ecac92`
- `src-tauri/Cargo.toml`: `aa8486890bfb3f29e13ba8cb8dab57563799624cfce5425840c5f7ae7abd24d1`
- `src-tauri/src/main.rs`: `b4945527622d33bcf81bd91c51b3530f73485ff4e99dd85dc3dad6df59b986fb`
