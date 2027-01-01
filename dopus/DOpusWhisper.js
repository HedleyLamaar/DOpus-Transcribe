// DOpusWhisper - Directory Opus 13 Script Add-in (ES3-compatible JScript)
// Provides WhisperTranscribe command, WhisperMarkDone helper, and WhisperStatus / WhisperPreview columns.

function OnInit(initData) {
    initData.name = "DOpus Whisper Transcribe";
    initData.version = "1.0.0";
    initData.copyright = "(c) 2026 DOpusWhisper";
    initData.desc = "Local GPU-accelerated audio transcription via whisper.cpp with queue, folder watch, diarization, and docked/pop-out panel.";
    initData.default_enable = true;
    initData.min_version = "13.0";

    initData.config.AppExePath = "";
    initData.config.CloseRightPanes = true;
    initData.config.RestorePreviousPanes = true;
    initData.config.ShowUnsupportedWarning = true;

    initData.config_desc = DOpus.Create.Map(
        "AppExePath", "Optional override path to DOpusWhisper.App.exe (leave blank for %LOCALAPPDATA%\\DOpusWhisper\\DOpusWhisper.App.exe).",
        "CloseRightPanes", "Automatically close Viewer Pane and Metadata Pane before opening the Transcription Panel.",
        "RestorePreviousPanes", "Pass previous right-pane state so DOpusWhisper restores them on close (if enabled in app Settings).",
        "ShowUnsupportedWarning", "Show a message if selected files are not supported by whisper.cpp without FFmpeg."
    );
}

function OnAboutScript(aboutData) {
    aboutData.name = "DOpus Whisper Transcribe";
    aboutData.version = "1.0.0";
    aboutData.desc = "Integrates Directory Opus 13 with local whisper.cpp (CUDA) and sherpa-onnx offline speaker diarization.";
}

function OnAddCommands(addCmdData) {
    var cmd = addCmdData.AddCommand();
    cmd.name = "WhisperTranscribe";
    cmd.method = "OnWhisperTranscribe";
    cmd.desc = "Close right sidebar panes and open DOpusWhisper transcription panel with selected audio files.";
    cmd.label = "Transcribe with Whisper";
    cmd.template = "QUEUE/S,PANEL/S,TOGGLE/S,POPOUT/S,SETTINGS/S";
    cmd.hide = false;
    cmd.icon = "sound";

    var markCmd = addCmdData.AddCommand();
    markCmd.name = "WhisperMarkDone";
    markCmd.method = "OnWhisperMarkDone";
    markCmd.desc = "Refresh Whisper columns and optionally apply an Opus label to a transcribed file.";
    markCmd.label = "Whisper Mark Done";
    markCmd.template = "FILE/K,LABEL/K";
    markCmd.hide = true;
}

function OnAddColumns(addColData) {
    var colStatus = addColData.AddColumn();
    colStatus.name = "WhisperStatus";
    colStatus.method = "OnWhisperStatusColumn";
    colStatus.label = "Transcribed";
    colStatus.justify = "left";
    colStatus.autogroup = true;
    colStatus.autorefresh = true;
    colStatus.defwidth = 88;
    colStatus.desc = "Shows whether matching transcript sidecar files (.txt/.srt/.vtt/.md) exist next to an audio file.";

    var colPreview = addColData.AddColumn();
    colPreview.name = "WhisperPreview";
    colPreview.method = "OnWhisperPreviewColumn";
    colPreview.label = "Transcript Preview";
    colPreview.justify = "left";
    colPreview.autorefresh = true;
    colPreview.defwidth = 240;
    colPreview.desc = "Shows the opening snippet of the matching .txt transcript sidecar file.";
}

function OnWhisperTranscribe(scriptCmdData) {
    var func = scriptCmdData.func;
    var args = func.args;
    var srcTab = func.sourcetab;
    var lister = srcTab ? srcTab.lister : null;

    var exePath = ResolveAppExePath();
    var fsu = DOpus.FSUtil;
    if (!fsu.Exists(exePath)) {
        var dlg = func.Dlg();
        dlg.title = "DOpus Whisper Transcribe";
        dlg.message = "Could not locate DOpusWhisper.App.exe at:\n" + exePath + "\n\nRun Install-DOpusWhisper.ps1 or configure AppExePath in Script Preferences.";
        dlg.buttons = "OK";
        dlg.icon = "error";
        dlg.Show();
        return;
    }

    var isQueue = args.got_arg.QUEUE;
    var isPanelOnly = args.got_arg.PANEL;
    var isToggle = args.got_arg.TOGGLE;
    var isPopOut = args.got_arg.POPOUT;
    var isSettings = args.got_arg.SETTINGS;

    var ffmpegUnlocked = DetectFfmpegUnlocked();
    var eligible = [];
    var unsupportedCount = 0;

    if (!isPanelOnly && !isSettings && srcTab && srcTab.selected_files.count > 0) {
        var en = new Enumerator(srcTab.selected_files);
        for (; !en.atEnd(); en.moveNext()) {
            var item = en.item();
            var fp = String(item.realpath);
            if (IsSupportedAudio(fp, ffmpegUnlocked)) {
                eligible.push(fp);
            } else {
                unsupportedCount++;
            }
        }
    }

    if (unsupportedCount > 0 && eligible.length === 0 && !isPanelOnly && !isToggle && !isSettings && Script.config.ShowUnsupportedWarning) {
        var warnDlg = func.Dlg();
        warnDlg.title = "DOpus Whisper Transcribe";
        warnDlg.message = "Selected file format(s) are not supported without FFmpeg.\n\nNative supported formats: .wav, .mp3, .flac, .ogg\n(Install FFmpeg on PATH to automatically unlock .m4a, .mp4, .mkv, .webm, .opus.)";
        warnDlg.buttons = "OK";
        warnDlg.icon = "warning";
        warnDlg.Show();
        return;
    }

    // Record prior right-pane states before closing them
    var prevViewPane = 0;
    var prevMetaPane = 0;
    var listerTitle = "";
    var listerRect = "";

    if (lister) {
        try {
            prevViewPane = lister.viewpane ? lister.viewpane : 0;
            prevMetaPane = lister.metapane ? lister.metapane : 0;
            listerTitle = String(lister.title);
            listerRect = lister.left + "," + lister.top + "," + lister.right + "," + lister.bottom;
        } catch (e) {
            // Ignore snapshot read issues
        }

        if (Script.config.CloseRightPanes && !isPopOut) {
            var cmdObj = func.command;
            cmdObj.ClearFiles();
            cmdObj.AddLine("Set VIEWPANE=Off");
            cmdObj.AddLine("Set METAPANE=Off");
            cmdObj.Run();
        }
    }

    // Build launch command line
    var cmdLine = QuoteArg(exePath);

    if (isQueue) {
        cmdLine += " --queue";
    }
    if (isToggle) {
        cmdLine += " --toggle";
    }
    if (isPopOut) {
        cmdLine += " --popout";
    }
    if (isSettings) {
        cmdLine += " --settings";
    }

    if (eligible.length > 0) {
        var listFile = WriteTempFileList(eligible);
        if (listFile !== "") {
            cmdLine += " --file-list " + QuoteArg(listFile);
        }
    }

    if (listerTitle !== "") {
        cmdLine += " --lister-title " + QuoteArg(listerTitle);
    }
    if (listerRect !== "") {
        cmdLine += " --lister-rect " + QuoteArg(listerRect);
    }
    if (Script.config.RestorePreviousPanes) {
        cmdLine += " --prev-viewpane " + prevViewPane + " --prev-metapane " + prevMetaPane;
    }

    var wsh = new ActiveXObject("WScript.Shell");
    // 1 = SW_SHOWNORMAL, false = non-blocking
    wsh.Run(cmdLine, 1, false);
}

function OnWhisperMarkDone(scriptCmdData) {
    var args = scriptCmdData.func.args;
    var filePath = args.got_arg.FILE ? String(args.FILE) : "";
    var labelName = args.got_arg.LABEL ? String(args.LABEL) : "";

    if (filePath !== "" && labelName !== "" && DOpus.FSUtil.Exists(filePath)) {
        var cmd = DOpus.Create.Command();
        cmd.AddFile(filePath);
        cmd.AddLine("Properties SETLABEL=" + QuoteArg(labelName));
        cmd.Run();
    }

    Script.RefreshColumn("WhisperStatus");
    Script.RefreshColumn("WhisperPreview");
}

function OnWhisperStatusColumn(scriptColData) {
    if (scriptColData.item.is_dir) {
        return;
    }

    var fp = String(scriptColData.item.realpath);
    if (!IsSupportedAudio(fp, true)) {
        return;
    }

    var dir = String(scriptColData.item.path);
    var stem = String(scriptColData.item.name_stem);
    var found = [];
    var exts = [".txt", ".srt", ".vtt", ".md"];
    var fsu = DOpus.FSUtil;

    for (var i = 0; i < exts.length; i++) {
        var candidate = JoinPath(dir, stem + exts[i]);
        if (fsu.Exists(candidate)) {
            found.push(exts[i].substring(1).toUpperCase());
        }
    }

    if (found.length > 0) {
        scriptColData.value = "\u2713 " + found.join(", ");
        scriptColData.group = "Transcribed";
    } else {
        scriptColData.value = "\u2014";
        scriptColData.group = "Not Transcribed";
    }
}

function OnWhisperPreviewColumn(scriptColData) {
    if (scriptColData.item.is_dir) {
        return;
    }

    var fp = String(scriptColData.item.realpath);
    if (!IsSupportedAudio(fp, true)) {
        return;
    }

    var txtPath = JoinPath(String(scriptColData.item.path), String(scriptColData.item.name_stem) + ".txt");
    if (!DOpus.FSUtil.Exists(txtPath)) {
        return;
    }

    try {
        var stream = new ActiveXObject("ADODB.Stream");
        stream.Type = 2; // text
        stream.Charset = "utf-8";
        stream.Open();
        stream.LoadFromFile(txtPath);
        var text = stream.ReadText(240);
        stream.Close();

        text = text.replace(/\r?\n/g, " ").replace(/\s+/g, " ");
        text = text.replace(/^\s+|\s+$/g, "");
        if (text.length > 140) {
            text = text.substring(0, 137) + "...";
        }
        scriptColData.value = text;
    } catch (e) {
        // Ignore locked/unreadable text files
    }
}

function ResolveAppExePath() {
    var configured = String(Script.config.AppExePath || "");
    if (configured !== "") {
        return configured;
    }
    var wsh = new ActiveXObject("WScript.Shell");
    var localApp = wsh.ExpandEnvironmentStrings("%LOCALAPPDATA%");
    return JoinPath(localApp, "DOpusWhisper\\DOpusWhisper.App.exe");
}

function DetectFfmpegUnlocked() {
    var wsh = new ActiveXObject("WScript.Shell");
    var fsu = DOpus.FSUtil;
    var localApp = wsh.ExpandEnvironmentStrings("%LOCALAPPDATA%");
    var settingsPath = JoinPath(localApp, "DOpusWhisper\\settings.json");

    if (fsu.Exists(settingsPath)) {
        try {
            var s = new ActiveXObject("ADODB.Stream");
            s.Type = 2;
            s.Charset = "utf-8";
            s.Open();
            s.LoadFromFile(settingsPath);
            var raw = s.ReadText(-1);
            s.Close();
            var m = /"ffmpegPath"\s*:\s*"([^"]+)"/i.exec(raw);
            if (m && m[1]) {
                var ffPath = m[1].replace(/\\\\/g, "\\");
                if (fsu.Exists(ffPath)) {
                    return true;
                }
            }
        } catch (e) {
            // Fall through to PATH scan
        }
    }

    var pathEnv = wsh.ExpandEnvironmentStrings("%PATH%");
    var parts = pathEnv.split(";");
    for (var i = 0; i < parts.length; i++) {
        var dir = parts[i].replace(/^"|"$/g, "");
        if (dir !== "" && fsu.Exists(JoinPath(dir, "ffmpeg.exe"))) {
            return true;
        }
    }
    return false;
}

function IsSupportedAudio(filePath, includeFfmpegFormats) {
    var dot = filePath.lastIndexOf(".");
    if (dot < 0) {
        return false;
    }
    var ext = filePath.substring(dot).toLowerCase();
    var nativeExts = [".wav", ".mp3", ".flac", ".ogg"];
    for (var i = 0; i < nativeExts.length; i++) {
        if (ext === nativeExts[i]) {
            return true;
        }
    }
    if (includeFfmpegFormats) {
        var extExts = [".m4a", ".mp4", ".mkv", ".webm", ".opus", ".aac", ".wma", ".mov", ".avi"];
        for (var j = 0; j < extExts.length; j++) {
            if (ext === extExts[j]) {
                return true;
            }
        }
    }
    return false;
}

function WriteTempFileList(paths) {
    try {
        var wsh = new ActiveXObject("WScript.Shell");
        var fso = new ActiveXObject("Scripting.FileSystemObject");
        var tempRoot = JoinPath(wsh.ExpandEnvironmentStrings("%TEMP%"), "DOpusWhisper");
        if (!fso.FolderExists(tempRoot)) {
            fso.CreateFolder(tempRoot);
        }
        var stamp = new Date().getTime() + "_" + Math.floor(Math.random() * 100000);
        var filePath = JoinPath(tempRoot, "ipc_" + stamp + ".txt");

        var stream = new ActiveXObject("ADODB.Stream");
        stream.Type = 2; // text
        stream.Charset = "utf-8";
        stream.Open();
        stream.WriteText(paths.join("\r\n"), 0);
        stream.SaveToFile(filePath, 2); // overwrite
        stream.Close();
        return filePath;
    } catch (e) {
        return "";
    }
}

function JoinPath(baseDir, child) {
    if (baseDir.charAt(baseDir.length - 1) === "\\") {
        return baseDir + child;
    }
    return baseDir + "\\" + child;
}

function QuoteArg(val) {
    return "\"" + String(val).replace(/"/g, "\\\"") + "\"";
}
