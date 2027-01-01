using System.Diagnostics;
using DOpusWhisper.Core.Models;
using Microsoft.Win32;

namespace DOpusWhisper.App.Services;

public sealed class DOpusBridgeService
{
    public static string? LocateDOpusRt(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        const string defaultPath = @"C:\Program Files\GPSoftware\Directory Opus\dopusrt.exe";
        if (File.Exists(defaultPath)) return defaultPath;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\dopus.exe");
            var dopusExe = key?.GetValue(null) as string;
            if (!string.IsNullOrWhiteSpace(dopusExe))
            {
                var candidate = Path.Combine(Path.GetDirectoryName(dopusExe) ?? string.Empty, "dopusrt.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // ignore registry lookup failure
        }

        return null;
    }

    public void NotifyTranscriptionComplete(AppSettings settings, string audioFilePath)
    {
        var dopusRt = LocateDOpusRt(settings.DOpusRtPath);
        if (dopusRt is null) return;

        var escapedAudio = audioFilePath.Replace("\"", "\\\"");
        if (settings.ApplyDOpusLabelOnComplete && !string.IsNullOrWhiteSpace(settings.DOpusLabelName))
        {
            var label = settings.DOpusLabelName.Trim();
            RunDOpusCommand(dopusRt, $"/acmd WhisperMarkDone FILE=\"{escapedAudio}\" LABEL=\"{label}\"");
        }
        else
        {
            RunDOpusCommand(dopusRt, "/acmd Go REFRESH=all");
        }
    }

    public void RestorePreviousPanes(AppSettings settings, int prevViewPane, int prevMetaPane)
    {
        if (!settings.RestorePreviousPaneOnClose) return;
        if (prevViewPane == 0 && prevMetaPane == 0) return;

        var dopusRt = LocateDOpusRt(settings.DOpusRtPath);
        if (dopusRt is null) return;

        if (prevViewPane > 0)
        {
            var layout = prevViewPane == 2 ? "horiz" : "vert";
            RunDOpusCommand(dopusRt, $"/acmd Set VIEWPANE={layout}");
        }

        if (prevMetaPane > 0)
        {
            var layout = prevMetaPane == 2 ? "horiz" : "vert";
            RunDOpusCommand(dopusRt, $"/acmd Set METAPANE={layout}");
        }
    }

    public void CloseRightPanes(AppSettings settings)
    {
        var dopusRt = LocateDOpusRt(settings.DOpusRtPath);
        if (dopusRt is null) return;
        RunDOpusCommand(dopusRt, "/acmd Set VIEWPANE=Off");
        RunDOpusCommand(dopusRt, "/acmd Set METAPANE=Off");
    }

    private static void RunDOpusCommand(string dopusRtPath, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = dopusRtPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch
        {
            // best effort
        }
    }
}
