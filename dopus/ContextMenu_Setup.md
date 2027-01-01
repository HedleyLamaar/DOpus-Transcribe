# Directory Opus 13 Right-Click Context Menu Setup

Bind **Transcribe with Whisper** and **Add to Whisper Queue** specifically to eligible audio formats so they never clutter right-click menus for unrelated files.

## Step-by-Step Instructions

1. Open Directory Opus 13 and go to **Settings → File Types…**
2. You can add the menu to either the **Music** File Type Group (quickest) or individual extensions (`.wav`, `.mp3`, `.flac`, `.ogg`).
   - **Recommended (strict native formats only):** Edit each of `.wav`, `.mp3`, `.flac`, `.ogg` (or create a custom **Whisper Audio** File Type Group containing exactly `.wav`, `.mp3`, `.flac`, `.ogg`).
   - If you later install FFmpeg on `PATH`, you can add `.m4a`, `.mp4`, `.mkv`, `.webm`, `.opus` to that same group and DOpusWhisper will unlock them automatically.
3. Double-click the File Type Group (or extension) → click the **Context Menu** tab → click **New…**
4. Create Entry 1 — **Transcribe Now**:
   - **Action:** `Transcribe with Whisper`
   - **Type:** `Run an Opus function (not supported in Explorer)`
   - **Function:** `WhisperTranscribe`
5. Create Entry 2 — **Queue for Later**:
   - **Action:** `Add to Whisper Queue`
   - **Type:** `Run an Opus function (not supported in Explorer)`
   - **Function:** `WhisperTranscribe QUEUE`
6. *(Optional)* Create Entry 3 — **Pop-Out Spacious View**:
   - **Action:** `Transcribe with Whisper (Pop Out)`
   - **Type:** `Run an Opus function (not supported in Explorer)`
   - **Function:** `WhisperTranscribe POPOUT`
7. Click **OK** to save.

## Adding the Custom Toolbar Button

1. In Directory Opus 13, go to **Settings → Customize Toolbars…**
2. Drag `DOpusWhisper_Toolbar.dcf` directly onto any toolbar.
3. Click **OK** in the Customize dialog.

## Enabling Custom Lister Columns

Right-click any column header in Details mode → **Columns → Script** → enable:
- **Transcribed** (`WhisperStatus`): displays `✓ TXT`, `✓ TXT, SRT`, or `—`
- **Transcript Preview** (`WhisperPreview`): displays the first 140 characters of the matching `.txt` sidecar
