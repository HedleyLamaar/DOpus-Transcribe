# DOpus Transcribe — Directory Opus 13 GPU Audio Transcription Plugin

Local GPU-accelerated audio transcription for **Directory Opus 13** using your verified `whisper.cpp` CUDA build (`b5907`, `ggml-large-v3-turbo-q5_0.bin`) paired with offline speaker diarization and saved voice profiles via `sherpa-onnx` (**zero Python, zero FFmpeg required**).

## Key Features

- **Directory Opus 13 Integration (`.osp` + `.dcf` toolbar)**
  - Right-click eligible audio files (`.wav`, `.mp3`, `.flac`, `.ogg`) or click the **Transcribe** toolbar button.
  - Automatically closes **Viewer Pane** and **Metadata Pane** (`Set VIEWPANE=Off`, `Set METAPANE=Off`) and snaps the Transcription Panel flush to the right edge of your Lister (tracking move/resize/minimize, overlaying cleanly on maximized Listers).
  - Optional restoration of the previous Viewer/Metadata pane when the panel closes.
  - **Pop Out / Dock (`⤢` / `⤡`)** button toggles between a compact docked right sidebar and a spacious 2-column standalone window (`1060×720`) with a resizable splitter.
  - Native DOpus custom columns: **Transcribed** (`WhisperStatus`) and **Transcript Preview** (`WhisperPreview`), plus optional DOpus color label tagging.
- **Read-Only Safety & Flexible Save Modes**
  - Never writes to `C:\Program Files\whisper`. App data, profiles, queue state, and diarization models live in `%LOCALAPPDATA%\DOpusWhisper\`; temporary run artifacts live in `%TEMP%\DOpusWhisper\`.
  - All paths are strictly quoted to support spaces in model paths and filenames.
  - **Two mutually exclusive save toggles:** **Same Folder** vs. **Default Folder** — turning **both off** automatically prompts **Save As…** upon completion.
  - **Conflict policy:** **Auto New File (Timestamped)** (`<name>_yyyy-MM-dd_HHmmss.<ext>`) vs. **Overwrite**, written atomically.
  - **Multi-format export:** `.txt` (timestamps optional), `.srt`, `.vtt`, and `.md` (YAML frontmatter + bold speaker turns).
- **Queue & Watched Folder Inbox (Manual Triage)**
  - Persistent queue survives restarts; displays **Filename**, **Created**, **Length**, **State**, and `✓` badge when a transcript already exists.
  - File-write stability guard ignores `.tmp`/`.part`/`.crdownload` and waits until newly saved files are unlocked and unchanged before adding to the queue.
  - Default arrival mode is **Manual Triage** (per-folder toggle for **Auto-Transcribe**).
  - **Delete (🗑 Recycle)** sends files straight to the **Windows Recycle Bin** with **no confirmation dialog**.
  - Drag-and-drop audio files directly onto the panel.
- **Offline Speaker Diarization & Saved Voice Profiles (`sherpa-onnx`)**
  - Runs sequentially after `whisper-cli.exe` exits so your **4 GB Quadro T2000 VRAM** is never oversubscribed.
  - One-click download in **Settings → Voice Profiles** (~33 MB total, zero Python, no Hugging Face token).
  - **One-click retroactive speaker rename:** Click any color-coded speaker pill in the results view to rename across all turns, update saved files, and optionally save/append the voice profile for future recordings.
- **Inline Audio Preview & Click-to-Seek**
  - Audition queue files before deciding **Transcribe** vs. **Recycle**, or click any segment timestamp to jump right to that moment in the recording.
- **Engine Enhancements**
  - Live `stderr` `-pp` progress bar with elapsed time and `× RT` speed indicator + true process-tree **Cancel**.
  - Silence / hallucination guard (`--no-speech-thold`, `-mc 0`), optional Silero VAD (`--vad`), and custom vocabulary (`--prompt`).
  - Optional **warm `whisper-server.exe` mode** with idle auto-unload.
  - Optional post-transcribe hook command (`{audio}`, `{transcript}`, `{dir}`, `{stem}`, `{model}`, `{language}`).
  - Automatic **FFmpeg detection**: native `.wav/.mp3/.flac/.ogg` today; installing `ffmpeg.exe` on `PATH` unlocks `.m4a`, `.mp4`, `.mkv`, `.webm`, `.opus`, `.aac`, `.wma`.

## Quick Start on Windows 11 (`TBG-WIN11-LAPTOP`)

1. Copy the published `dist\DOpusWhisper-win-x64` folder (or unzip `DOpusWhisper-win-x64.zip`) to Windows.
2. Run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-DOpusWhisper.ps1
   ```
   *(Add `-DownloadDiarizationModels` to pre-download the ~33 MB `sherpa-onnx` models during install, or click **Download / Verify Models** later inside Settings.)*
3. In Directory Opus 13:
   - Verify **DOpus Transcribe** is enabled in **Settings → Preferences → Toolbars → Scripts**.
   - Enter **Customize Toolbars** and drag `dopus\DOpusWhisper_Toolbar.dcf` onto a toolbar.
   - Follow [`dopus/ContextMenu_Setup.md`](dopus/ContextMenu_Setup.md) to bind right-click menu items to `.wav`, `.mp3`, `.flac`, `.ogg`.

## Packaging Your Own Installer

- **Portable ZIP (requires .NET 8 Desktop Runtime):** `.\installer\Package-Release.ps1`
- **Self-Contained ZIP (no .NET runtime required on target PC):** `.\installer\Package-Release.ps1 -SelfContained`
- **Single-EXE Windows Setup:** Compile `installer\DOpusWhisper.iss` with Inno Setup (`iscc installer\DOpusWhisper.iss`).

## Development & Building

- `src/DOpusWhisper.Core` — Cross-platform `.NET 8` library (models, stores, Whisper runner/warm server, Sherpa-ONNX diarization, folder watcher, formatters, IPC, GitHub update checker).
- `src/DOpusWhisper.App` — `.NET 8` WPF Windows sidecar panel.
- `tests/DOpusWhisper.Core.Tests` — xUnit test suite.
- `dopus/` — Directory Opus 13 JScript add-in (`DOpusWhisper.js`), packaged `.osp`, `.dcf` toolbar button, and setup guide.
- `installer/` — PowerShell installer/uninstaller/updater/packager and Inno Setup script.

```bash
dotnet build DOpusWhisper.sln -c Release
dotnet test tests/DOpusWhisper.Core.Tests/DOpusWhisper.Core.Tests.csproj -c Release
```

## Author & License

- **Author:** Berkeley Goodloe ([github.com/HedleyLamaar](https://github.com/HedleyLamaar))
- **License:** Free to use without modification. See [`LICENSE`](LICENSE).
