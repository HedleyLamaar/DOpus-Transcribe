using System.Diagnostics;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed class TranscriptionJobCallbacks
{
    public Func<AppSettings>? GetSettings { get; set; }
    public Func<QueueItem, TranscriptDocument, string, Task<string?>>? PromptSavePathAsync { get; set; }
    public Func<string, Task<bool>>? RecycleFileAsync { get; set; }
    public Func<string, IReadOnlyList<string>, Task>? NotifyDOpusCompletedAsync { get; set; }
    public Action<string>? StopPreviewIfMatching { get; set; }
    public Action<TranscriptionProgressInfo>? OnProgress { get; set; }
    public Action<QueueItem, TranscriptDocument?>? OnItemUpdated { get; set; }
    public Action<QueueItem, TranscriptDocument>? OnJobCompleted { get; set; }
    public Action<string>? OnStatusMessage { get; set; }
}

public sealed class TranscriptionOrchestrator : IDisposable
{
    private readonly WhisperRunner _whisperRunner;
    private readonly WhisperServerClient _serverClient;
    private readonly SherpaDiarizationService? _diarizationService;
    private readonly VoiceProfileStore _profileStore;
    private readonly TranscriptionJobCallbacks _callbacks;

    private CancellationTokenSource? _activeCts;
    private readonly SemaphoreSlim _gpuGate = new(1, 1);

    public bool IsBusy => _gpuGate.CurrentCount == 0;

    public TranscriptionOrchestrator(
        WhisperRunner whisperRunner,
        WhisperServerClient serverClient,
        SherpaDiarizationService? diarizationService,
        VoiceProfileStore profileStore,
        TranscriptionJobCallbacks callbacks)
    {
        _whisperRunner = whisperRunner;
        _serverClient = serverClient;
        _diarizationService = diarizationService;
        _profileStore = profileStore;
        _callbacks = callbacks;
    }

    public void CancelActiveJob()
    {
        try { _activeCts?.Cancel(); } catch { }
    }

    public async Task<TranscriptDocument?> ProcessItemAsync(
        QueueItem item,
        AppSettings settings,
        WatchedFolderConfig? sourceFolderConfig = null,
        CancellationToken externalCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);

        await _gpuGate.WaitAsync(externalCancellation).ConfigureAwait(false);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
        _activeCts = linkedCts;
        var ct = linkedCts.Token;
        var totalSw = Stopwatch.StartNew();

        try
        {
            if (!File.Exists(item.FilePath))
            {
                item.Status = QueueItemStatus.Failed;
                item.ErrorMessage = "Audio file no longer exists.";
                item.StatusDetail = item.ErrorMessage;
                _callbacks.OnItemUpdated?.Invoke(item, null);
                return null;
            }

            // Already-transcribed skip guard
            var existing = OutputPathResolver.FindExistingTranscripts(
                item.FilePath,
                settings.AutoSaveDefaultFolder ? settings.DefaultOutputFolder : null);
            item.ExistingTranscriptPaths = existing;
            item.HasExistingTranscript = existing.Count > 0;

            if (settings.SkipAlreadyTranscribed && item.HasExistingTranscript)
            {
                item.Status = QueueItemStatus.Skipped;
                item.ProgressPercent = 100;
                item.StatusDetail = "Skipped (transcript already exists)";
                _callbacks.OnItemUpdated?.Invoke(item, null);
                return null;
            }

            var meta = AudioMetadataService.ReadMetadata(item.FilePath);
            if (item.FileCreatedAt == default) item.FileCreatedAt = meta.CreatedAt;
            if (item.Duration <= TimeSpan.Zero) item.Duration = meta.Duration;
            item.FileSizeBytes = meta.FileSizeBytes;

            var canDiarize = settings.EnableDiarization &&
                             _diarizationService is not null &&
                             SherpaDiarizationService.CanExtractEmbeddings(settings);
            var whisperWeight = canDiarize ? 75.0 : 100.0;

            item.Status = QueueItemStatus.Running;
            item.ProgressPercent = 0;
            item.ErrorMessage = null;
            item.StatusDetail = "Starting Whisper…";
            _callbacks.OnItemUpdated?.Invoke(item, null);

            var whisperProgress = new Progress<(double Percent, string Stage, string? Device)>(p =>
            {
                var overall = Math.Clamp(p.Percent * whisperWeight / 100.0, 0, whisperWeight);
                item.ProgressPercent = overall;
                item.StatusDetail = p.Stage;
                _callbacks.OnProgress?.Invoke(new TranscriptionProgressInfo
                {
                    JobId = item.Id,
                    FileName = item.FileName,
                    Stage = p.Stage,
                    Percent = overall,
                    ComputeDevice = p.Device,
                    Elapsed = totalSw.Elapsed,
                    RealTimeFactor = ComputeRtf(item.Duration, totalSw.Elapsed, overall)
                });
                _callbacks.OnItemUpdated?.Invoke(item, null);
            });

            // Stage 1: Whisper transcription (optional warm server with CLI fallback)
            WhisperRunResult? whisperResult = null;
            if (settings.UseWarmServer && WhisperServerClient.IsAvailable(settings))
            {
                try
                {
                    whisperResult = await _serverClient
                        .TryTranscribeAsync(item.FilePath, settings, whisperProgress, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _callbacks.OnStatusMessage?.Invoke($"Warm server unavailable ({ex.Message}); falling back to whisper-cli.");
                }
            }

            whisperResult ??= await _whisperRunner
                .RunAsync(item.FilePath, settings, whisperProgress, ct)
                .ConfigureAwait(false);

            var doc = new TranscriptDocument
            {
                SourceFilePath = item.FilePath,
                SourceFileName = Path.GetFileName(item.FilePath),
                FileCreatedAt = item.FileCreatedAt,
                AudioDuration = item.Duration,
                TranscribedAt = DateTime.Now,
                ModelName = Path.GetFileName(settings.SelectedModelPath),
                Language = settings.Language,
                ComputeDevice = whisperResult.ComputeDevice,
                ProcessingTime = totalSw.Elapsed,
                Segments = whisperResult.Segments
            };

            // Stage 2: Offline speaker diarization + voice profile attribution
            if (canDiarize && _diarizationService is not null)
            {
                item.Status = QueueItemStatus.Diarizing;
                item.StatusDetail = "Analyzing speakers…";
                _callbacks.OnItemUpdated?.Invoke(item, null);

                var diarizeProgress = new Progress<(double Percent, string Stage)>(p =>
                {
                    var overall = 75.0 + Math.Clamp(p.Percent * 23.0 / 100.0, 0, 23.0);
                    item.ProgressPercent = overall;
                    item.StatusDetail = p.Stage;
                    _callbacks.OnProgress?.Invoke(new TranscriptionProgressInfo
                    {
                        JobId = item.Id,
                        FileName = item.FileName,
                        Stage = p.Stage,
                        Percent = overall,
                        ComputeDevice = doc.ComputeDevice,
                        Elapsed = totalSw.Elapsed
                    });
                    _callbacks.OnItemUpdated?.Invoke(item, null);
                });

                try
                {
                    var diarization = await _diarizationService
                        .DiarizeAsync(item.FilePath, doc.Segments, settings, diarizeProgress, ct)
                        .ConfigureAwait(false);

                    SpeakerAlignmentEngine.ApplyDiarization(doc, diarization, _profileStore, settings.VoiceMatchThreshold);
                    if (!string.IsNullOrWhiteSpace(diarization.DiagnosticNote))
                    {
                        _callbacks.OnStatusMessage?.Invoke(diarization.DiagnosticNote);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _callbacks.OnStatusMessage?.Invoke($"Diarization skipped: {ex.Message}");
                }
            }
            else if (settings.EnableDiarization && !SherpaDiarizationService.CanExtractEmbeddings(settings))
            {
                _callbacks.OnStatusMessage?.Invoke("Diarization skipped — download Sherpa-ONNX models in Settings → Voice Profiles.");
            }

            totalSw.Stop();
            doc.ProcessingTime = totalSw.Elapsed;
            item.ElapsedProcessingTime = totalSw.Elapsed;
            item.RealTimeFactor = doc.RealTimeFactor;

            // Stage 3: Save outputs per user's mutually-exclusive mode
            item.OutputPaths.Clear();
            var savedPaths = await SaveOutputsAsync(doc, settings, ct).ConfigureAwait(false);
            item.OutputPaths.AddRange(savedPaths);
            if (savedPaths.Count > 0)
            {
                item.HasExistingTranscript = true;
                item.ExistingTranscriptPaths = OutputPathResolver.FindExistingTranscripts(
                    item.FilePath,
                    settings.AutoSaveDefaultFolder ? settings.DefaultOutputFolder : null);
            }

            // Optional post-transcribe hook
            if (!string.IsNullOrWhiteSpace(settings.PostTranscribeHookCommand))
            {
                var hookResult = await PostTranscribeHookRunner
                    .RunAsync(settings.PostTranscribeHookCommand, item.FilePath, savedPaths.FirstOrDefault(), doc, ct)
                    .ConfigureAwait(false);
                if (!hookResult.Ok)
                {
                    _callbacks.OnStatusMessage?.Invoke(hookResult.Message);
                }
            }

            // Watched folder post-process action (Keep / MoveToProcessed / Recycle)
            if (sourceFolderConfig is not null && sourceFolderConfig.PostProcessAction != PostProcessAction.Keep)
            {
                await ApplyPostProcessActionAsync(item.FilePath, sourceFolderConfig.PostProcessAction).ConfigureAwait(false);
            }

            // Notify Directory Opus (column refresh / optional label)
            if (_callbacks.NotifyDOpusCompletedAsync is not null)
            {
                await _callbacks.NotifyDOpusCompletedAsync(item.FilePath, savedPaths).ConfigureAwait(false);
            }

            item.Status = QueueItemStatus.Completed;
            item.ProgressPercent = 100;
            item.StatusDetail = savedPaths.Count > 0
                ? $"Saved {string.Join(", ", savedPaths.Select(p => Path.GetExtension(p).ToUpperInvariant()))}"
                : "Completed (unsaved)";

            _callbacks.OnProgress?.Invoke(new TranscriptionProgressInfo
            {
                JobId = item.Id,
                FileName = item.FileName,
                Stage = item.StatusDetail,
                Percent = 100,
                ComputeDevice = doc.ComputeDevice,
                Elapsed = totalSw.Elapsed,
                RealTimeFactor = doc.RealTimeFactor
            });

            _callbacks.OnItemUpdated?.Invoke(item, doc);
            _callbacks.OnJobCompleted?.Invoke(item, doc);
            return doc;
        }
        catch (OperationCanceledException)
        {
            item.Status = QueueItemStatus.Canceled;
            item.StatusDetail = "Canceled";
            _callbacks.OnItemUpdated?.Invoke(item, null);
            return null;
        }
        catch (Exception ex)
        {
            item.Status = QueueItemStatus.Failed;
            item.ErrorMessage = ex.Message;
            item.StatusDetail = $"Failed: {ex.Message}";
            _callbacks.OnItemUpdated?.Invoke(item, null);
            return null;
        }
        finally
        {
            _activeCts = null;
            _gpuGate.Release();
        }
    }

    public async Task<List<string>> SaveOutputsAsync(
        TranscriptDocument doc,
        AppSettings settings,
        CancellationToken cancellationToken = default,
        string? forceExplicitFilePath = null)
    {
        var formats = settings.OutputFormats == OutputFormatFlags.None
            ? OutputFormatFlags.Txt
            : settings.OutputFormats;

        string? explicitPath = forceExplicitFilePath;
        if (explicitPath is null && settings.EffectiveSaveMode == SaveDestinationMode.PromptSaveAs)
        {
            if (_callbacks.PromptSavePathAsync is not null)
            {
                var firstExt = OutputPathResolver.GetSelectedExtensions(formats)[0];
                var dummyItem = new QueueItem { FilePath = doc.SourceFilePath, FileName = doc.SourceFileName };
                explicitPath = await _callbacks.PromptSavePathAsync(dummyItem, doc, firstExt).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(explicitPath))
                {
                    return [];
                }
            }
            else
            {
                return [];
            }
        }

        var pathMap = OutputPathResolver.ResolveOutputPaths(
            doc.SourceFilePath,
            settings,
            formats,
            explicitFullFilePath: explicitPath);

        var written = new List<string>();
        foreach (var (format, outPath) in pathMap)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = TranscriptFormatter.Format(doc, format, settings.IncludeTimestampsInTxt, settings.IncludeSpeakersInTxt);
            AtomicFileHelper.WriteTextAtomic(outPath, content);
            written.Add(outPath);
        }

        return written;
    }

    private async Task ApplyPostProcessActionAsync(string audioPath, PostProcessAction action)
    {
        if (!File.Exists(audioPath)) return;
        _callbacks.StopPreviewIfMatching?.Invoke(audioPath);

        if (action == PostProcessAction.MoveToProcessed)
        {
            var dir = Path.GetDirectoryName(audioPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                var processedDir = Path.Combine(dir, "_Processed");
                Directory.CreateDirectory(processedDir);
                var dest = Path.Combine(processedDir, Path.GetFileName(audioPath));
                if (File.Exists(dest))
                {
                    dest = Path.Combine(processedDir, $"{Path.GetFileNameWithoutExtension(audioPath)}_{DateTime.Now:yyyy-MM-dd_HHmmss}{Path.GetExtension(audioPath)}");
                }
                File.Move(audioPath, dest);
            }
        }
        else if (action == PostProcessAction.Recycle && _callbacks.RecycleFileAsync is not null)
        {
            await _callbacks.RecycleFileAsync(audioPath).ConfigureAwait(false);
        }
    }

    private static double? ComputeRtf(TimeSpan duration, TimeSpan elapsed, double progressPercent)
    {
        if (duration.TotalSeconds <= 0 || elapsed.TotalSeconds < 0.3 || progressPercent < 5) return null;
        var audioDone = duration.TotalSeconds * (progressPercent / 100.0);
        return audioDone / elapsed.TotalSeconds;
    }

    public void Dispose()
    {
        CancelActiveJob();
        _serverClient.Dispose();
        _gpuGate.Dispose();
    }
}
