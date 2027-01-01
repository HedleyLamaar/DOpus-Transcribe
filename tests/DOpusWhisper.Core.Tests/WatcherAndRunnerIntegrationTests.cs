using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Xunit;

namespace DOpusWhisper.Core.Tests;

public class WatcherAndRunnerIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public WatcherAndRunnerIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dopus_int_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task FileStabilityMonitor_IgnoresTempFilesAndDebouncesStableAudio()
    {
        var readyFiles = new List<string>();
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var monitor = new FileStabilityMonitor(pollIntervalMs: 100);
        monitor.FileReady += (_, e) =>
        {
            readyFiles.Add(e.FilePath);
            tcs.TrySetResult(e.FilePath);
        };

        var cfg = new WatchedFolderConfig
        {
            Path = _tempDir,
            Enabled = true,
            SettleDelayMs = 250,
            ArrivalMode = WatchedArrivalMode.ManualTriage
        };

        monitor.UpdateWatches([cfg]);

        // Temp file should be ignored
        File.WriteAllText(Path.Combine(_tempDir, "downloading.mp3.crdownload"), "partial");
        // Valid wav file
        var validWav = Path.Combine(_tempDir, "Voice Note.wav");
        File.WriteAllBytes(validWav, new byte[256]);
        // Trigger duplicate event to confirm dedupe
        monitor.EnqueueCandidate(validWav, cfg);
        monitor.EnqueueCandidate(validWav, cfg);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(tcs.Task, completed);
        Assert.Equal(validWav, await tcs.Task);

        // Give monitor a second to verify no duplicate emission occurs
        await Task.Delay(400);
        Assert.Single(readyFiles);
    }

    [Fact]
    public async Task WhisperRunner_StreamsProgressParsesJsonCleansTempAndSupportsCancel()
    {
        var fakeCli = Path.Combine(_tempDir, "fake_whisper_cli.sh");
        var fakeModel = Path.Combine(_tempDir, "ggml-large-v3-turbo-q5_0.bin");
        var audioFile = Path.Combine(_tempDir, "Audio With Spaces.mp3");
        File.WriteAllText(fakeModel, "dummy");
        File.WriteAllBytes(audioFile, new byte[64]);

        var script = """
        #!/usr/bin/env bash
        OUT_PREFIX=""
        SLEEP_MODE=""
        while [[ $# -gt 0 ]]; do
          case "$1" in
            -of) OUT_PREFIX="$2"; shift 2 ;;
            --sleep) SLEEP_MODE="1"; shift ;;
            *) shift ;;
          esac
        done
        echo "ggml_cuda_init: found 1 CUDA devices: CUDA0: Quadro T2000" >&2
        if [[ -n "$SLEEP_MODE" ]]; then
          echo "progress = 10%" >&2
          sleep 30
          exit 0
        fi
        echo "progress = 25%" >&2
        echo "progress = 60%" >&2
        echo "progress = 100%" >&2
        cat > "${OUT_PREFIX}.json" <<'EOF'
        {"transcription":[{"offsets":{"from":0,"to":2000},"text":" Mock transcript works. "}]}
        EOF
        """;
        File.WriteAllText(fakeCli, script.Replace("\r\n", "\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(fakeCli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var tempWorkRoot = Path.Combine(_tempDir, "work");
        var settings = new AppSettings
        {
            WhisperCliPath = fakeCli,
            SelectedModelPath = fakeModel,
            Language = "en"
        };

        var runner = new WhisperRunner();
        var progressValues = new List<double>();
        var progress = new Progress<(double Percent, string Stage, string? Device)>(p =>
        {
            lock (progressValues) progressValues.Add(p.Percent);
        });

        var result = await runner.RunAsync(audioFile, settings, progress, CancellationToken.None, tempWorkRoot);
        await Task.Delay(100); // allow Progress<T> callbacks to flush

        Assert.Single(result.Segments);
        Assert.Equal("Mock transcript works.", result.Segments[0].Text);
        Assert.Equal("CUDA0", result.ComputeDevice);
        lock (progressValues)
        {
            Assert.Contains(100.0, progressValues);
        }
        // Temp job directory must be cleaned up
        Assert.Empty(Directory.GetDirectories(tempWorkRoot));

        // Verify cancellation kills child process quickly and cleans temp dir
        settings.ExtraCliArgs = "--sleep";
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync(audioFile, settings, null, cts.Token, tempWorkRoot));
        Assert.Empty(Directory.GetDirectories(tempWorkRoot));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }
}
