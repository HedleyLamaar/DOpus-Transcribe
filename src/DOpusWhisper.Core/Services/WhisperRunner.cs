using System.Diagnostics;
using System.Globalization;
using System.Text;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed record WhisperRunResult(
    List<TranscriptSegment> Segments,
    string ComputeDevice,
    TimeSpan Elapsed,
    string RawJson,
    string StdErrLog);

public sealed class WhisperRunner
{
    public static List<string> BuildArgumentList(
        string modelPath,
        string audioFilePath,
        string tempOutputPrefix,
        AppSettings settings)
    {
        var args = new List<string>
        {
            "-m", modelPath,
            "-f", audioFilePath,
            "-l", string.IsNullOrWhiteSpace(settings.Language) ? "en" : settings.Language.Trim(),
            "-pp",
            "-oj",
            "-of", tempOutputPrefix
        };

        if (settings.EnableHallucinationGuard)
        {
            args.Add("--no-speech-thold");
            args.Add(settings.NoSpeechThreshold.ToString("0.00", CultureInfo.InvariantCulture));
            args.Add("-mc");
            args.Add("0");
        }

        if (!string.IsNullOrWhiteSpace(settings.InitialPrompt))
        {
            args.Add("--prompt");
            args.Add(settings.InitialPrompt.Trim());
        }

        if (settings.EnableVad &&
            !string.IsNullOrWhiteSpace(settings.VadModelPath) &&
            File.Exists(settings.VadModelPath))
        {
            args.Add("--vad");
            args.Add("--vad-model");
            args.Add(settings.VadModelPath);
        }

        if (!string.IsNullOrWhiteSpace(settings.ExtraCliArgs))
        {
            args.AddRange(SplitCommandLine(settings.ExtraCliArgs));
        }

        return args;
    }

    public async Task<WhisperRunResult> RunAsync(
        string audioFilePath,
        AppSettings settings,
        IProgress<(double Percent, string Stage, string? Device)>? progress = null,
        CancellationToken cancellationToken = default,
        string? tempRootOverride = null)
    {
        var exePath = settings.WhisperCliPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            throw new FileNotFoundException($"whisper-cli executable not found at '{exePath}'.", exePath);
        }

        var modelPath = settings.SelectedModelPath;
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            throw new FileNotFoundException($"Whisper model file not found at '{modelPath}'.", modelPath);
        }

        var tempRoot = tempRootOverride ?? AppSettings.TempRootDirectory;
        var jobDir = Path.Combine(tempRoot, $"job_{Guid.NewGuid():N}");
        Directory.CreateDirectory(jobDir);

        var tempPrefix = Path.Combine(jobDir, "output");
        var tempJsonPath = tempPrefix + ".json";
        var effectiveInput = audioFilePath;
        var sw = Stopwatch.StartNew();

        try
        {
            // If extended format (requires FFmpeg), transcode to temp 16kHz mono WAV first
            if (!MediaFormatSupport.IsNativeSupported(audioFilePath))
            {
                var ffmpeg = MediaFormatSupport.DetectFfmpeg(settings.FfmpegPath);
                if (ffmpeg is null)
                {
                    throw new NotSupportedException(
                        $"Format '{Path.GetExtension(audioFilePath)}' requires FFmpeg. Supported native formats: .wav, .mp3, .flac, .ogg.");
                }

                progress?.Report((0, "Converting audio with FFmpeg…", null));
                var tempWav = Path.Combine(jobDir, "input_16k.wav");
                effectiveInput = await MediaFormatSupport.TranscodeToTempWavAsync(audioFilePath, tempWav, ffmpeg, cancellationToken)
                    .ConfigureAwait(false);
            }

            var argList = BuildArgumentList(modelPath, effectiveInput, tempPrefix, settings);
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = jobDir, // Never run with write expectations inside Program Files\whisper
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            foreach (var arg in argList)
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start '{exePath}'.");

            await using var killRegistration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // best effort
                }
            });

            var stderrBuilder = new StringBuilder();
            var device = "CPU";
            var lastReported = -1;

            progress?.Report((0, "Starting Whisper…", null));

            var stdoutTask = Task.Run(async () =>
            {
                try
                {
                    while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is not null)
                    {
                        // Drain stdout so buffer never deadlocks
                    }
                }
                catch (OperationCanceledException) { }
            }, cancellationToken);

            var stderrTask = Task.Run(async () =>
            {
                try
                {
                    string? line;
                    while ((line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false)) is not null)
                    {
                        lock (stderrBuilder)
                        {
                            if (stderrBuilder.Length < 65536)
                            {
                                stderrBuilder.AppendLine(line);
                            }
                        }

                        var detectedDevice = WhisperProgressParser.TryParseComputeDevice(line);
                        if (detectedDevice is not null && device == "CPU")
                        {
                            device = detectedDevice;
                            progress?.Report((Math.Max(0, lastReported), $"Loaded on {device}", device));
                        }

                        if (WhisperProgressParser.TryParseProgress(line, out var pct))
                        {
                            if (pct != lastReported)
                            {
                                lastReported = pct;
                                progress?.Report((pct, $"Transcribing… {pct}%", device));
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { }
            }, cancellationToken);

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            sw.Stop();

            cancellationToken.ThrowIfCancellationRequested();

            string stderrLog;
            lock (stderrBuilder)
            {
                stderrLog = stderrBuilder.ToString();
            }

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"whisper-cli exited with code {process.ExitCode}.{Environment.NewLine}{TrimTail(stderrLog, 1200)}");
            }

            if (!File.Exists(tempJsonPath))
            {
                throw new FileNotFoundException(
                    $"whisper-cli completed but did not produce expected JSON output '{tempJsonPath}'.{Environment.NewLine}{TrimTail(stderrLog, 800)}",
                    tempJsonPath);
            }

            var rawJson = await File.ReadAllTextAsync(tempJsonPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            var segments = WhisperJsonParser.Parse(rawJson);

            // Detect CUDA0 even if device line appeared before backend keyword
            if (device == "CPU" && stderrLog.Contains("CUDA0", StringComparison.OrdinalIgnoreCase))
            {
                device = "CUDA0";
            }

            progress?.Report((100, "Transcription complete", device));
            return new WhisperRunResult(segments, device, sw.Elapsed, rawJson, stderrLog);
        }
        finally
        {
            TryDeleteDirectory(jobDir);
        }
    }

    public static IEnumerable<string> SplitCommandLine(string commandLine)
    {
        var results = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    results.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }
        if (current.Length > 0)
        {
            results.Add(current.ToString());
        }
        return results;
    }

    private static string TrimTail(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text.Trim();
        return text.Substring(text.Length - maxChars).Trim();
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // best effort
        }
    }
}
