using System.Diagnostics;

namespace DOpusWhisper.Core.Services;

public static class MediaFormatSupport
{
    public static readonly HashSet<string> NativeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".ogg"
    };

    public static readonly HashSet<string> FfmpegExtendedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m4a", ".mp4", ".mkv", ".webm", ".opus", ".aac", ".wma", ".mov", ".avi"
    };

    public static readonly HashSet<string> IgnoredTempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".part", ".crdownload", ".opdownload", ".download", ".partial"
    };

    public static string? DetectFfmpeg(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return Path.GetFullPath(configuredPath);
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var candidates = OperatingSystem.IsWindows()
            ? new[] { "ffmpeg.exe", "ffmpeg.cmd" }
            : new[] { "ffmpeg" };

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (string.IsNullOrEmpty(trimmed)) continue;

            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.Combine(trimmed, candidate);
                    if (File.Exists(full))
                    {
                        return full;
                    }
                }
                catch
                {
                    // ignore malformed PATH entries
                }
            }
        }

        return null;
    }

    public static bool IsIgnoredTempFile(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(name)) return true;
        if (name.StartsWith("~$", StringComparison.Ordinal)) return true;
        if (name.StartsWith(".", StringComparison.Ordinal) && name.EndsWith(".swp", StringComparison.OrdinalIgnoreCase)) return true;

        var ext = Path.GetExtension(name);
        return IgnoredTempExtensions.Contains(ext);
    }

    public static bool IsNativeSupported(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return !string.IsNullOrEmpty(ext) && NativeExtensions.Contains(ext);
    }

    public static bool IsFfmpegExtended(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return !string.IsNullOrEmpty(ext) && FfmpegExtendedExtensions.Contains(ext);
    }

    public static bool IsSupported(string filePath, string? configuredFfmpegPath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        if (IsIgnoredTempFile(filePath)) return false;
        if (IsNativeSupported(filePath)) return true;
        if (IsFfmpegExtended(filePath) && DetectFfmpeg(configuredFfmpegPath) is not null) return true;
        return false;
    }

    public static IReadOnlyCollection<string> GetSupportedExtensions(string? configuredFfmpegPath = null)
    {
        var list = new List<string>(NativeExtensions);
        if (DetectFfmpeg(configuredFfmpegPath) is not null)
        {
            list.AddRange(FfmpegExtendedExtensions);
        }
        return list;
    }

    public static async Task<string> TranscodeToTempWavAsync(
        string inputPath,
        string outputWavPath,
        string ffmpegPath,
        CancellationToken cancellationToken = default)
    {
        var outDir = Path.GetDirectoryName(outputWavPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add("16000");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-c:a");
        psi.ArgumentList.Add("pcm_s16le");
        psi.ArgumentList.Add(outputWavPath);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch ffmpeg at '{ffmpegPath}'.");

        await using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch { /* best effort */ }
        });

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        _ = await stdoutTask.ConfigureAwait(false);

        if (process.ExitCode != 0 || !File.Exists(outputWavPath))
        {
            throw new InvalidOperationException($"FFmpeg transcode failed (exit {process.ExitCode}): {stderr.Trim()}");
        }

        return outputWavPath;
    }
}
