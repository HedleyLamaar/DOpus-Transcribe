using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class OutputPathResolver
{
    public static readonly string[] TranscriptExtensions = [".txt", ".srt", ".vtt", ".md"];

    public static IReadOnlyList<string> GetSelectedExtensions(OutputFormatFlags formats)
    {
        var list = new List<string>();
        if (formats.HasFlag(OutputFormatFlags.Txt)) list.Add(".txt");
        if (formats.HasFlag(OutputFormatFlags.Srt)) list.Add(".srt");
        if (formats.HasFlag(OutputFormatFlags.Vtt)) list.Add(".vtt");
        if (formats.HasFlag(OutputFormatFlags.Md)) list.Add(".md");
        if (list.Count == 0) list.Add(".txt");
        return list;
    }

    public static string ResolveTargetDirectory(
        string sourceAudioPath,
        AppSettings settings,
        string? explicitDestinationDirectory = null)
    {
        string targetDir;
        if (!string.IsNullOrWhiteSpace(explicitDestinationDirectory))
        {
            targetDir = explicitDestinationDirectory;
        }
        else if (settings.EffectiveSaveMode == SaveDestinationMode.DefaultFolder)
        {
            targetDir = string.IsNullOrWhiteSpace(settings.DefaultOutputFolder)
                ? AppSettings.DefaultTranscriptsDirectory()
                : settings.DefaultOutputFolder;
        }
        else
        {
            targetDir = Path.GetDirectoryName(sourceAudioPath) ?? AppSettings.DefaultTranscriptsDirectory();
        }

        EnsureNotReadOnlyWhisperDirectory(targetDir, settings);
        return targetDir;
    }

    public static void EnsureNotReadOnlyWhisperDirectory(string targetPath, AppSettings settings)
    {
        var normalizedTarget = NormalizeForComparison(targetPath);
        var whisperDir = !string.IsNullOrWhiteSpace(settings.WhisperCliPath)
            ? GetDirectoryPortion(settings.WhisperCliPath)
            : @"C:\Program Files\whisper";

        if (!string.IsNullOrWhiteSpace(whisperDir))
        {
            var normalizedWhisper = NormalizeForComparison(whisperDir);
            if (IsSameOrSubPath(normalizedTarget, normalizedWhisper))
            {
                throw new InvalidOperationException(
                    $"Refusing to write inside read-only Whisper installation folder: '{whisperDir}'.");
            }
        }
    }

    private static string GetDirectoryPortion(string path)
    {
        var normalized = path.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        return lastSlash > 0 ? normalized.Substring(0, lastSlash) : string.Empty;
    }

    public static Dictionary<OutputFormatFlags, string> ResolveOutputPaths(
        string sourceAudioPath,
        AppSettings settings,
        OutputFormatFlags formats,
        DateTime? timestampOverride = null,
        string? explicitFullFilePath = null)
    {
        var result = new Dictionary<OutputFormatFlags, string>();
        var flagsToWrite = EnumerateFlags(formats).ToList();
        if (flagsToWrite.Count == 0) flagsToWrite.Add(OutputFormatFlags.Txt);

        string targetDir;
        string baseStem;

        if (!string.IsNullOrWhiteSpace(explicitFullFilePath))
        {
            targetDir = Path.GetDirectoryName(explicitFullFilePath) ?? AppSettings.DefaultTranscriptsDirectory();
            baseStem = Path.GetFileNameWithoutExtension(explicitFullFilePath);
            EnsureNotReadOnlyWhisperDirectory(targetDir, settings);
        }
        else
        {
            targetDir = ResolveTargetDirectory(sourceAudioPath, settings);
            baseStem = Path.GetFileNameWithoutExtension(sourceAudioPath);
        }

        var exts = flagsToWrite.Select(ExtensionFor).ToList();

        if (settings.ConflictResolution == ConflictResolution.Overwrite)
        {
            foreach (var flag in flagsToWrite)
            {
                var path = Path.Combine(targetDir, baseStem + ExtensionFor(flag));
                EnsureNotReadOnlyWhisperDirectory(path, settings);
                result[flag] = path;
            }
            return result;
        }

        // AutoNewTimestamp: if base name has no existing conflict across selected formats, use clean base name;
        // otherwise append _yyyy-MM-dd_HHmmss (and _2, _3... if that also collides).
        var anyBaseExists = exts.Any(ext => File.Exists(Path.Combine(targetDir, baseStem + ext)));
        string chosenStem = baseStem;

        if (anyBaseExists)
        {
            var stamp = (timestampOverride ?? DateTime.Now).ToString("yyyy-MM-dd_HHmmss");
            chosenStem = $"{baseStem}_{stamp}";
            var counter = 2;
            while (exts.Any(ext => File.Exists(Path.Combine(targetDir, chosenStem + ext))))
            {
                chosenStem = $"{baseStem}_{stamp}_{counter}";
                counter++;
            }
        }

        foreach (var flag in flagsToWrite)
        {
            var path = Path.Combine(targetDir, chosenStem + ExtensionFor(flag));
            EnsureNotReadOnlyWhisperDirectory(path, settings);
            result[flag] = path;
        }

        return result;
    }

    public static List<string> FindExistingTranscripts(string sourceAudioPath, string? additionalOutputFolder = null)
    {
        var found = new List<string>();
        var stem = Path.GetFileNameWithoutExtension(sourceAudioPath);
        var dirs = new List<string>();

        var srcDir = Path.GetDirectoryName(sourceAudioPath);
        if (!string.IsNullOrWhiteSpace(srcDir)) dirs.Add(srcDir);
        if (!string.IsNullOrWhiteSpace(additionalOutputFolder) &&
            !dirs.Contains(additionalOutputFolder, StringComparer.OrdinalIgnoreCase))
        {
            dirs.Add(additionalOutputFolder);
        }

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var ext in TranscriptExtensions)
            {
                var candidate = Path.Combine(dir, stem + ext);
                if (File.Exists(candidate))
                {
                    found.Add(candidate);
                }
            }

            // Also match timestamped sidecars created by AutoNewTimestamp
            try
            {
                foreach (var ext in TranscriptExtensions)
                {
                    var pattern = $"{stem}_*{ext}";
                    foreach (var file in Directory.EnumerateFiles(dir, pattern))
                    {
                        if (IsTimestampedVariant(Path.GetFileNameWithoutExtension(file), stem) &&
                            !found.Contains(file, StringComparer.OrdinalIgnoreCase))
                        {
                            found.Add(file);
                        }
                    }
                }
            }
            catch
            {
                // ignore unreadable folders
            }
        }

        return found;
    }

    public static string ExtensionFor(OutputFormatFlags flag) => flag switch
    {
        OutputFormatFlags.Txt => ".txt",
        OutputFormatFlags.Srt => ".srt",
        OutputFormatFlags.Vtt => ".vtt",
        OutputFormatFlags.Md => ".md",
        _ => ".txt"
    };

    public static IEnumerable<OutputFormatFlags> EnumerateFlags(OutputFormatFlags formats)
    {
        if (formats.HasFlag(OutputFormatFlags.Txt)) yield return OutputFormatFlags.Txt;
        if (formats.HasFlag(OutputFormatFlags.Srt)) yield return OutputFormatFlags.Srt;
        if (formats.HasFlag(OutputFormatFlags.Vtt)) yield return OutputFormatFlags.Vtt;
        if (formats.HasFlag(OutputFormatFlags.Md)) yield return OutputFormatFlags.Md;
    }

    private static bool IsTimestampedVariant(string candidateStem, string baseStem)
    {
        if (candidateStem.Length < baseStem.Length + 18) return false;
        if (!candidateStem.StartsWith(baseStem + "_", StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = candidateStem.Substring(baseStem.Length + 1);
        // Matches yyyy-MM-dd_HHmmss or yyyy-MM-dd_HHmmss_N
        return suffix.Length >= 17 &&
               char.IsDigit(suffix[0]) && char.IsDigit(suffix[3]) &&
               suffix[4] == '-' && suffix[7] == '-' && suffix[10] == '_';
    }

    private static string NormalizeForComparison(string path)
    {
        // Normalize Windows-style paths on Linux unit tests too
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        if (normalized.Contains(':') && !OperatingSystem.IsWindows())
        {
            return normalized;
        }
        try
        {
            return Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
        }
        catch
        {
            return normalized;
        }
    }

    private static bool IsSameOrSubPath(string candidate, string root)
    {
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)) return true;
        return candidate.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
    }
}
