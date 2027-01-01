using System.Diagnostics;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public static class PostTranscribeHookRunner
{
    /// <summary>
    /// Runs an optional post-transcribe command replacing placeholders:
    /// {audio}, {transcript}, {dir}, {stem}, {model}, {language}.
    /// </summary>
    public static async Task<(bool Ok, string Message)> RunAsync(
        string commandTemplate,
        string audioFilePath,
        string? primaryTranscriptPath,
        TranscriptDocument doc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(commandTemplate))
        {
            return (true, string.Empty);
        }

        var dir = Path.GetDirectoryName(primaryTranscriptPath ?? audioFilePath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(audioFilePath);

        var expanded = commandTemplate
            .Replace("{audio}", audioFilePath, StringComparison.OrdinalIgnoreCase)
            .Replace("{transcript}", primaryTranscriptPath ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{dir}", dir, StringComparison.OrdinalIgnoreCase)
            .Replace("{stem}", stem, StringComparison.OrdinalIgnoreCase)
            .Replace("{model}", doc.ModelName, StringComparison.OrdinalIgnoreCase)
            .Replace("{language}", doc.Language, StringComparison.OrdinalIgnoreCase);

        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/d /c \"{expanded}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
            }
            else
            {
                psi = new ProcessStartInfo
                {
                    FileName = "/bin/sh",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(expanded);
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, "Failed to start post-transcribe hook process.");
            }

            var errTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var outTask = process.StandardOutput.ReadToEndAsync(cancellationToken);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(120));

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var err = await errTask.ConfigureAwait(false);
            _ = await outTask.ConfigureAwait(false);

            return process.ExitCode == 0
                ? (true, "Hook succeeded")
                : (false, $"Hook exited with code {process.ExitCode}: {err.Trim()}");
        }
        catch (Exception ex)
        {
            return (false, $"Hook error: {ex.Message}");
        }
    }
}
