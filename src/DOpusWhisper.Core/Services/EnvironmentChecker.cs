using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class EnvironmentChecker
{
    public static List<string> DiscoverWhisperModels(string? modelsDirectory)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(modelsDirectory) || !Directory.Exists(modelsDirectory))
        {
            return list;
        }

        try
        {
            list.AddRange(
                Directory.EnumerateFiles(modelsDirectory, "*.bin", SearchOption.TopDirectoryOnly)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            // ignore inaccessible dir
        }

        return list;
    }

    public static string GetDOpusScriptAddInsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "GPSoftware", "Directory Opus", "Script AddIns");
    }

    public static EnvironmentReport Check(AppSettings settings)
    {
        var models = DiscoverWhisperModels(settings.ModelsDirectory);
        var ffmpeg = MediaFormatSupport.DetectFfmpeg(settings.FfmpegPath);
        var addInsPath = GetDOpusScriptAddInsPath();

        var report = new EnvironmentReport
        {
            WhisperCliFound = !string.IsNullOrWhiteSpace(settings.WhisperCliPath) && File.Exists(settings.WhisperCliPath),
            WhisperServerFound = WhisperServerClient.IsAvailable(settings),
            SelectedModelFound = !string.IsNullOrWhiteSpace(settings.SelectedModelPath) && File.Exists(settings.SelectedModelPath),
            DiscoveredModels = models,
            FfmpegFound = ffmpeg is not null,
            FfmpegPath = ffmpeg,
            SherpaSegmentationModelFound = File.Exists(settings.SegmentationModelPath),
            SherpaEmbeddingModelFound = File.Exists(settings.EmbeddingModelPath),
            VadModelFound = !string.IsNullOrWhiteSpace(settings.VadModelPath) && File.Exists(settings.VadModelPath),
            DOpusRtFound = !string.IsNullOrWhiteSpace(settings.DOpusRtPath) && File.Exists(settings.DOpusRtPath),
            DOpusScriptAddInsFound = Directory.Exists(addInsPath),
            DOpusScriptAddInsPath = addInsPath,
            AppDataPath = AppSettings.AppDataDirectory
        };

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "whisper-cli.exe",
            IsOk = report.WhisperCliFound,
            StatusText = report.WhisperCliFound ? "Found" : "Missing",
            Detail = settings.WhisperCliPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Selected Whisper Model",
            IsOk = report.SelectedModelFound,
            StatusText = report.SelectedModelFound ? $"Found ({models.Count} in folder)" : "Missing",
            Detail = settings.SelectedModelPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "whisper-server.exe (Warm Mode)",
            IsOk = report.WhisperServerFound,
            IsOptional = true,
            StatusText = report.WhisperServerFound ? "Available" : "Not present (CLI mode active)",
            Detail = settings.WhisperServerPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "FFmpeg (Extended Formats)",
            IsOk = report.FfmpegFound,
            IsOptional = true,
            StatusText = report.FfmpegFound ? "Detected (.m4a/.mp4/.mkv unlocked)" : "Not installed (.wav/.mp3/.flac/.ogg native)",
            Detail = report.FfmpegPath ?? "Not found on PATH"
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Diarization Segmentation Model",
            IsOk = report.SherpaSegmentationModelFound,
            IsOptional = true,
            StatusText = report.SherpaSegmentationModelFound ? "Installed" : "Not downloaded",
            Detail = settings.SegmentationModelPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Speaker Embedding Model",
            IsOk = report.SherpaEmbeddingModelFound,
            IsOptional = true,
            StatusText = report.SherpaEmbeddingModelFound ? "Installed" : "Not downloaded",
            Detail = settings.EmbeddingModelPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Silero VAD Model (--vad)",
            IsOk = report.VadModelFound,
            IsOptional = true,
            StatusText = report.VadModelFound ? "Found" : "Optional (not set)",
            Detail = string.IsNullOrWhiteSpace(settings.VadModelPath) ? "Configure in Engine tab to enable --vad" : settings.VadModelPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Directory Opus (dopusrt.exe)",
            IsOk = report.DOpusRtFound,
            IsOptional = true,
            StatusText = report.DOpusRtFound ? "Found" : "Not found",
            Detail = settings.DOpusRtPath
        });

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "DOpus Script AddIns Folder",
            IsOk = report.DOpusScriptAddInsFound,
            IsOptional = true,
            StatusText = report.DOpusScriptAddInsFound ? "Found" : "Not found",
            Detail = addInsPath
        });

        return report;
    }

    public static string FormatReport(EnvironmentReport report, AppSettings settings)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== DOpus Transcribe Environment Diagnostics ===");
        sb.AppendLine($"Version: v{GitHubUpdateService.GetCurrentVersionString()}");
        sb.AppendLine($"OS: {Environment.OSVersion}");
        sb.AppendLine($"AppData: {report.AppDataPath}");
        sb.AppendLine($"UI Scale: {settings.UiScale:P0} | Result Font Size: {settings.ResultFontSize:0.#}pt | Docked Width: {settings.DockedWidth:0}px");
        sb.AppendLine();
        foreach (var c in report.Checks)
        {
            var mark = c.IsOk ? "[OK]" : (c.IsOptional ? "[INFO]" : "[MISSING]");
            sb.AppendLine($"{mark} {c.Name}: {c.StatusText}");
            sb.AppendLine($"       Path: {c.Detail}");
        }
        sb.AppendLine();
        if (report.DiscoveredModels.Count > 0)
        {
            sb.AppendLine($"Discovered .bin models in {settings.ModelsDirectory}:");
            foreach (var m in report.DiscoveredModels)
            {
                sb.AppendLine($"  - {m}");
            }
        }
        else
        {
            sb.AppendLine($"No .bin models found in: {settings.ModelsDirectory}");
        }
        return sb.ToString().TrimEnd();
    }
}
