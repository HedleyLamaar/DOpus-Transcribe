using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed class WhisperServerClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(30) };
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private Process? _serverProcess;
    private string? _loadedModelPath;
    private int _runningPort;
    private Timer? _idleTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private int _idleMinutes = 5;

    public bool IsRunning => _serverProcess is { HasExited: false };

    public static bool IsAvailable(AppSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.WhisperServerPath) && File.Exists(settings.WhisperServerPath);

    public async Task<WhisperRunResult?> TryTranscribeAsync(
        string audioFilePath,
        AppSettings settings,
        IProgress<(double Percent, string Stage, string? Device)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!settings.UseWarmServer || !IsAvailable(settings))
        {
            return null;
        }

        if (!MediaFormatSupport.IsNativeSupported(audioFilePath))
        {
            // Let WhisperRunner handle FFmpeg transcoding fallback cleanly
            return null;
        }

        _idleMinutes = Math.Max(1, settings.ServerIdleUnloadMinutes);
        await EnsureServerRunningAsync(settings, progress, cancellationToken).ConfigureAwait(false);
        ResetIdleTimer();

        var sw = Stopwatch.StartNew();
        progress?.Report((10, "Warm server transcribing…", "WARM"));

        var endpoint = $"http://127.0.0.1:{_runningPort}/inference";
        using var form = new MultipartFormDataContent();
        await using var fs = new FileStream(audioFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var fileContent = new StreamContent(fs);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", Path.GetFileName(audioFilePath));
        form.Add(new StringContent("verbose_json"), "response_format");
        form.Add(new StringContent(string.IsNullOrWhiteSpace(settings.Language) ? "en" : settings.Language), "language");
        form.Add(new StringContent("0.0"), "temperature");

        if (settings.EnableHallucinationGuard)
        {
            form.Add(new StringContent(settings.NoSpeechThreshold.ToString("0.00", CultureInfo.InvariantCulture)), "no_speech_thold");
        }

        if (!string.IsNullOrWhiteSpace(settings.InitialPrompt))
        {
            form.Add(new StringContent(settings.InitialPrompt.Trim()), "prompt");
        }

        using var response = await _http.PostAsync(endpoint, form, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null; // Caller falls back to whisper-cli gracefully
        }

        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        sw.Stop();
        ResetIdleTimer();

        var segments = WhisperJsonParser.Parse(rawJson);
        progress?.Report((100, "Transcription complete (warm server)", "WARM"));
        return new WhisperRunResult(segments, "CUDA (Warm)", sw.Elapsed, rawJson, string.Empty);
    }

    private async Task EnsureServerRunningAsync(
        AppSettings settings,
        IProgress<(double Percent, string Stage, string? Device)>? progress,
        CancellationToken cancellationToken)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsRunning &&
                _runningPort == settings.ServerPort &&
                string.Equals(_loadedModelPath, settings.SelectedModelPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            StopServerUnlocked();

            progress?.Report((2, "Loading model into warm server…", null));

            var workDir = AppSettings.TempRootDirectory;
            Directory.CreateDirectory(workDir);

            var psi = new ProcessStartInfo
            {
                FileName = settings.WhisperServerPath,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add("127.0.0.1");
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(settings.ServerPort.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-m");
            psi.ArgumentList.Add(settings.SelectedModelPath);

            _serverProcess = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to launch '{settings.WhisperServerPath}'.");

            _runningPort = settings.ServerPort;
            _loadedModelPath = settings.SelectedModelPath;

            // Drain streams so whisper-server never blocks
            _serverProcess.BeginOutputReadLine();
            _serverProcess.BeginErrorReadLine();

            var healthUrl = $"http://127.0.0.1:{_runningPort}/";
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_serverProcess.HasExited)
                {
                    throw new InvalidOperationException($"whisper-server exited early with code {_serverProcess.ExitCode}.");
                }

                try
                {
                    using var resp = await _http.GetAsync(healthUrl, cancellationToken).ConfigureAwait(false);
                    if ((int)resp.StatusCode < 500)
                    {
                        return;
                    }
                }
                catch
                {
                    // Still starting up
                }

                await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            }

            StopServerUnlocked();
            throw new TimeoutException("Timed out waiting for whisper-server to become ready.");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private void ResetIdleTimer()
    {
        _lastActivityUtc = DateTime.UtcNow;
        _idleTimer?.Dispose();
        _idleTimer = new Timer(_ =>
        {
            if ((DateTime.UtcNow - _lastActivityUtc).TotalMinutes >= _idleMinutes)
            {
                Stop();
            }
        }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public void Stop()
    {
        _lifecycleLock.Wait();
        try
        {
            StopServerUnlocked();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private void StopServerUnlocked()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;

        if (_serverProcess is not null)
        {
            try
            {
                if (!_serverProcess.HasExited)
                {
                    _serverProcess.Kill(entireProcessTree: true);
                    _serverProcess.WaitForExit(3000);
                }
            }
            catch
            {
                // best effort
            }
            finally
            {
                _serverProcess.Dispose();
                _serverProcess = null;
                _loadedModelPath = null;
            }
        }
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
        _lifecycleLock.Dispose();
    }
}
