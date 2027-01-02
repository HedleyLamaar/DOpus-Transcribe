using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using DOpusWhisper.App.Services;
using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Microsoft.Win32;

namespace DOpusWhisper.App.ViewModels;

public sealed class QueueItemRow : ObservableObject
{
    public QueueItem Model { get; }

    public QueueItemRow(QueueItem model)
    {
        Model = model;
    }

    public string Id => Model.Id;
    public string FilePath => Model.FilePath;
    public string FileName => Model.FileName;
    public string CreatedFormatted => Model.CreatedFormatted;
    public string DurationFormatted => Model.DurationFormatted;
    public QueueItemStatus Status => Model.Status;
    public string StatusDisplay => Model.StatusDisplay;
    public string? StatusDetail => Model.StatusDetail;
    public bool HasExistingTranscript => Model.HasExistingTranscript;
    public string ExistingBadge => Model.HasExistingTranscript ? "✓" : string.Empty;
    public bool IsWatchedInbox => Model.Status == QueueItemStatus.Inbox;
    public double ProgressPercent => Model.ProgressPercent;

    public void Refresh()
    {
        OnPropertyChanged(nameof(CreatedFormatted));
        OnPropertyChanged(nameof(DurationFormatted));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusDisplay));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(HasExistingTranscript));
        OnPropertyChanged(nameof(ExistingBadge));
        OnPropertyChanged(nameof(IsWatchedInbox));
        OnPropertyChanged(nameof(ProgressPercent));
    }
}

public sealed class TranscriptSegmentRow : ObservableObject
{
    private readonly Action<TranscriptSegmentRow>? _onTextEdited;
    private readonly Func<string?, string>? _resolveSpeakerColor;
    private bool _isActivePlayback;

    public TranscriptSegment Model { get; }
    public string StartTimestampShort => Model.StartTimestampShort;
    public string EndTimestampShort => Model.EndTimestampShort;
    public string SpeakerLabel => string.IsNullOrWhiteSpace(Model.SpeakerLabel) ? string.Empty : Model.SpeakerLabel;
    public bool HasSpeaker => !string.IsNullOrWhiteSpace(Model.SpeakerLabel);
    public int? SpeakerClusterId => Model.SpeakerClusterId;
    public string SpeakerColorHex => _resolveSpeakerColor?.Invoke(SpeakerLabel) ?? SpeakerColorPalette.GetFallbackColorForLabel(SpeakerLabel);
    public string SpeakerForegroundHex => SpeakerColorPalette.IsLightColor(SpeakerColorHex) ? "#0F172A" : "#FFFFFF";

    public string Text
    {
        get => Model.Text;
        set
        {
            if (TranscriptEditor.UpdateSegmentText(Model, value))
            {
                OnPropertyChanged();
                _onTextEdited?.Invoke(this);
            }
        }
    }

    public bool IsActivePlayback
    {
        get => _isActivePlayback;
        set => SetProperty(ref _isActivePlayback, value);
    }

    public TranscriptSegmentRow(
        TranscriptSegment model,
        Action<TranscriptSegmentRow>? onTextEdited = null,
        Func<string?, string>? resolveSpeakerColor = null)
    {
        Model = model;
        _onTextEdited = onTextEdited;
        _resolveSpeakerColor = resolveSpeakerColor;
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(StartTimestampShort));
        OnPropertyChanged(nameof(EndTimestampShort));
        OnPropertyChanged(nameof(SpeakerLabel));
        OnPropertyChanged(nameof(HasSpeaker));
        OnPropertyChanged(nameof(SpeakerColorHex));
        OnPropertyChanged(nameof(SpeakerForegroundHex));
        OnPropertyChanged(nameof(Text));
    }
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly QueueStore _queueStore;
    private readonly VoiceProfileStore _profileStore;
    private readonly SherpaDiarizationService _diarizationService;
    private readonly TranscriptionOrchestrator _orchestrator;
    private readonly FileStabilityMonitor _watcher;
    private readonly AudioPreviewPlayer _previewPlayer;
    private readonly DOpusBridgeService _dopusBridge;
    private readonly Dictionary<string, TranscriptDocument> _completedDocs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _sessionSpeakerColors = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _recentSpeakerNames = [];

    private AppSettings _settings;
    private bool _isPoppedOut;
    private bool _isQueueExpanded = true;
    private bool _showPlainTextResults;
    private bool _clickToPlayResults = true;
    private bool _hasUnsavedChanges;
    private bool _isRunningAll;
    private bool _isBusy;
    private double _activeProgress;
    private string _activeFileName = "Idle — select or drop audio files";
    private string _activeStage = "Ready";
    private string _activeSpeedText = string.Empty;
    private string _computeBadge = "Ready";
    private string _statusMessage = string.Empty;
    private string _resultsTitle = "RESULTS";
    private string _plainTextResult = string.Empty;
    private QueueItemRow? _selectedQueueItem;
    private TranscriptDocument? _currentDocument;
    private List<string> _lastSavedPaths = [];

    private bool _isPlaying;
    private double _previewPositionSeconds;
    private double _previewDurationSeconds = 1;
    private string _previewTimeText = "00:00 / 00:00";
    private bool _isUserSeeking;

    public ObservableCollection<QueueItemRow> QueueItems { get; } = [];
    public ObservableCollection<TranscriptSegmentRow> SegmentRows { get; } = [];

    public AppSettings Settings => _settings;

    public bool IsPoppedOut
    {
        get => _isPoppedOut;
        set
        {
            if (SetProperty(ref _isPoppedOut, value))
            {
                OnPropertyChanged(nameof(PopOutButtonText));
                OnPropertyChanged(nameof(PopOutTooltip));
                PopOutChanged?.Invoke(this, value);
            }
        }
    }

    public string PopOutButtonText => IsPoppedOut ? "⤡ Dock" : "⤢ Pop Out";
    public string PopOutTooltip => IsPoppedOut ? "Re-dock beside Directory Opus Lister" : "Pop out into a spacious standalone window";

    public bool IsQueueExpanded
    {
        get => _isQueueExpanded;
        set => SetProperty(ref _isQueueExpanded, value);
    }

    public bool ShowPlainTextResults
    {
        get => _showPlainTextResults;
        set => SetProperty(ref _showPlainTextResults, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CancelCommand.RaiseCanExecuteChanged();
                TranscribeSelectedCommand.RaiseCanExecuteChanged();
                RunAllCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public double ActiveProgress
    {
        get => _activeProgress;
        set => SetProperty(ref _activeProgress, value);
    }

    public string ActiveFileName
    {
        get => _activeFileName;
        set => SetProperty(ref _activeFileName, value);
    }

    public string ActiveStage
    {
        get => _activeStage;
        set => SetProperty(ref _activeStage, value);
    }

    public string ActiveSpeedText
    {
        get => _activeSpeedText;
        set
        {
            if (SetProperty(ref _activeSpeedText, value))
            {
                OnPropertyChanged(nameof(HasActiveSpeedText));
            }
        }
    }

    public bool HasActiveSpeedText => !string.IsNullOrWhiteSpace(_activeSpeedText);

    public string ComputeBadge
    {
        get => _computeBadge;
        set => SetProperty(ref _computeBadge, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string ResultsTitle
    {
        get => _resultsTitle;
        set => SetProperty(ref _resultsTitle, value);
    }

    public string PlainTextResult
    {
        get => _plainTextResult;
        set => SetProperty(ref _plainTextResult, value);
    }

    public QueueItemRow? SelectedQueueItem
    {
        get => _selectedQueueItem;
        set
        {
            if (SetProperty(ref _selectedQueueItem, value))
            {
                if (value is not null && _completedDocs.TryGetValue(value.FilePath, out var doc))
                {
                    DisplayDocument(doc, value.Model.OutputPaths);
                }
            }
        }
    }

    // Mutually exclusive Save Destination toggles (both OFF => Prompt Save As)
    public bool AutoSaveSameFolder
    {
        get => _settings.AutoSaveSameFolder;
        set
        {
            if (_settings.AutoSaveSameFolder == value) return;
            _settings.AutoSaveSameFolder = value;
            if (value) _settings.AutoSaveDefaultFolder = false;
            PersistSettings();
            NotifySaveToggles();
        }
    }

    public bool AutoSaveDefaultFolder
    {
        get => _settings.AutoSaveDefaultFolder;
        set
        {
            if (_settings.AutoSaveDefaultFolder == value) return;
            _settings.AutoSaveDefaultFolder = value;
            if (value) _settings.AutoSaveSameFolder = false;
            PersistSettings();
            NotifySaveToggles();
        }
    }

    public string SaveModeIndicator => _settings.EffectiveSaveMode switch
    {
        SaveDestinationMode.SameFolder => "Auto-save next to audio",
        SaveDestinationMode.DefaultFolder => "Auto-save to default folder",
        _ => "Prompt Save As when done"
    };

    public bool IsOverwriteMode
    {
        get => _settings.ConflictResolution == ConflictResolution.Overwrite;
        set
        {
            _settings.ConflictResolution = value ? ConflictResolution.Overwrite : ConflictResolution.AutoNewTimestamp;
            PersistSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ConflictButtonLabel));
        }
    }

    public string ConflictButtonLabel => IsOverwriteMode ? "Overwriting" : "Unique";

    public bool EnableDiarization
    {
        get => _settings.EnableDiarization;
        set
        {
            if (_settings.EnableDiarization == value) return;
            _settings.EnableDiarization = value;
            PersistSettings();
            OnPropertyChanged();
        }
    }

    public bool IncludeTimestampsInTxt
    {
        get => _settings.IncludeTimestampsInTxt;
        set
        {
            if (_settings.IncludeTimestampsInTxt == value) return;
            _settings.IncludeTimestampsInTxt = value;
            PersistSettings();
            OnPropertyChanged();
            RefreshDisplayedText();
        }
    }

    public bool FormatTxt
    {
        get => _settings.OutputFormats.HasFlag(OutputFormatFlags.Txt);
        set => ToggleFormat(OutputFormatFlags.Txt, value);
    }

    public bool FormatSrt
    {
        get => _settings.OutputFormats.HasFlag(OutputFormatFlags.Srt);
        set => ToggleFormat(OutputFormatFlags.Srt, value);
    }

    public bool FormatVtt
    {
        get => _settings.OutputFormats.HasFlag(OutputFormatFlags.Vtt);
        set => ToggleFormat(OutputFormatFlags.Vtt, value);
    }

    public bool FormatMd
    {
        get => _settings.OutputFormats.HasFlag(OutputFormatFlags.Md);
        set => ToggleFormat(OutputFormatFlags.Md, value);
    }

    public bool ClickToPlayResults
    {
        get => _clickToPlayResults;
        set => SetProperty(ref _clickToPlayResults, value);
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set => SetProperty(ref _hasUnsavedChanges, value);
    }

    public string WatchingSummary
    {
        get
        {
            var count = _settings.WatchedFolders.Count(f => f.Enabled && Directory.Exists(f.Path));
            return count == 0 ? "No active watched folders" : $"Watching {count} folder{(count == 1 ? "" : "s")}";
        }
    }

    public string QueueCountHeader => $"QUEUE / INBOX ({QueueItems.Count})";

    public double UiScale => Math.Clamp(_settings.UiScale, 0.8, 1.8);
    public double ResultFontSize => Math.Clamp(_settings.ResultFontSize, 9, 28);

    // Preview player state
    public bool IsPlaying { get => _isPlaying; private set => SetProperty(ref _isPlaying, value); }
    public double PreviewPositionSeconds { get => _previewPositionSeconds; set => SetProperty(ref _previewPositionSeconds, value); }
    public double PreviewDurationSeconds { get => _previewDurationSeconds; set => SetProperty(ref _previewDurationSeconds, value); }
    public string PreviewTimeText { get => _previewTimeText; set => SetProperty(ref _previewTimeText, value); }
    public bool IsUserSeeking { get => _isUserSeeking; set => _isUserSeeking = value; }
    public string PlayPauseIcon => IsPlaying ? "⏸" : "▶";
    public bool HasActiveResult => _currentDocument is not null;

    // Events for View interactions
    public event EventHandler<bool>? PopOutChanged;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? CloseRequested;
    public event EventHandler<TranscriptSegmentRow>? RenameSpeakerRequested;

    // Commands
    public RelayCommand TogglePopOutCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ToggleConflictCommand { get; }
    public RelayCommand TranscribeSelectedCommand { get; }
    public RelayCommand RunAllCommand { get; }
    public RelayCommand PreviewSelectedCommand { get; }
    public RelayCommand TogglePlayPauseCommand { get; }
    public RelayCommand StopPreviewCommand { get; }
    public RelayCommand RemoveSelectedCommand { get; }
    public RelayCommand DeleteSelectedToRecycleCommand { get; }
    public RelayCommand ClearCompletedCommand { get; }
    public RelayCommand CopyResultsCommand { get; }
    public RelayCommand SaveNowCommand { get; }
    public RelayCommand SaveAsCommand { get; }
    public RelayCommand OpenSavedFileCommand { get; }
    public RelayCommand ClearResultsCommand { get; }
    public RelayCommand AddFilesCommand { get; }
    public RelayCommand<TranscriptSegmentRow> SeekToSegmentCommand { get; }
    public RelayCommand<TranscriptSegmentRow> RenameSpeakerCommand { get; }

    public MainViewModel(
        SettingsStore settingsStore,
        QueueStore queueStore,
        VoiceProfileStore profileStore,
        DOpusBridgeService dopusBridge)
    {
        _settingsStore = settingsStore;
        _queueStore = queueStore;
        _profileStore = profileStore;
        _dopusBridge = dopusBridge;

        _settings = _settingsStore.Load();
        _previewPlayer = new AudioPreviewPlayer();
        _previewPlayer.StateChanged += OnPreviewStateChanged;

        var decoder = new WindowsAudioDecoder();
        _diarizationService = new SherpaDiarizationService(decoder);

        var callbacks = new TranscriptionJobCallbacks
        {
            GetSettings = () => _settings.Clone(),
            PromptSavePathAsync = PromptSavePathOnUiAsync,
            RecycleFileAsync = path => Task.FromResult(RecycleBinHelper.SendToRecycleBin(path)),
            NotifyDOpusCompletedAsync = (audio, _) =>
            {
                _dopusBridge.NotifyTranscriptionComplete(_settings, audio);
                return Task.CompletedTask;
            },
            StopPreviewIfMatching = path => Application.Current?.Dispatcher.Invoke(() => _previewPlayer.StopIfMatching(path)),
            OnProgress = info => Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                ActiveFileName = info.FileName;
                ActiveStage = info.Stage;
                ActiveProgress = info.Percent;
                if (!string.IsNullOrWhiteSpace(info.ComputeDevice))
                {
                    ComputeBadge = $"{info.ComputeDevice} · {Path.GetFileNameWithoutExtension(_settings.SelectedModelPath).Replace("ggml-", "")}";
                }
                ActiveSpeedText = info.RealTimeFactor.HasValue
                    ? $"{info.RealTimeFactor.Value:0.0}× RT · {info.Elapsed:mm\\:ss}"
                    : $"{info.Elapsed:mm\\:ss}";
            }),
            OnItemUpdated = (item, doc) => Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                var row = QueueItems.FirstOrDefault(r => r.Id == item.Id);
                row?.Refresh();
                if (doc is not null)
                {
                    _completedDocs[item.FilePath] = doc;
                    DisplayDocument(doc, item.OutputPaths);
                }
                PersistQueue();
            }),
            OnJobCompleted = (item, doc) => Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_settings.CopyToClipboardOnComplete)
                {
                    CopyTextToClipboard(TranscriptFormatter.FormatTxt(doc, _settings.IncludeTimestampsInTxt, _settings.IncludeSpeakersInTxt));
                    StatusMessage = $"Copied transcript of {item.FileName} to clipboard.";
                }
            }),
            OnStatusMessage = msg => Application.Current?.Dispatcher.InvokeAsync(() => StatusMessage = msg)
        };

        _orchestrator = new TranscriptionOrchestrator(
            new WhisperRunner(),
            new WhisperServerClient(),
            _diarizationService,
            _profileStore,
            callbacks);

        _watcher = new FileStabilityMonitor();
        _watcher.FileReady += OnWatchedFileReady;

        // Wire commands
        TogglePopOutCommand = new RelayCommand(() => IsPoppedOut = !IsPoppedOut);
        OpenSettingsCommand = new RelayCommand(() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        CancelCommand = new RelayCommand(() => _orchestrator.CancelActiveJob(), () => IsBusy);
        ToggleConflictCommand = new RelayCommand(() => IsOverwriteMode = !IsOverwriteMode);
        TranscribeSelectedCommand = new RelayCommand(() => _ = TranscribeSelectedAsync(), () => !IsBusy && SelectedQueueItem is not null);
        RunAllCommand = new RelayCommand(() => _ = RunAllPendingAsync(), () => !IsBusy);
        PreviewSelectedCommand = new RelayCommand(PreviewSelected);
        TogglePlayPauseCommand = new RelayCommand(() =>
        {
            if (_previewPlayer.CurrentFilePath is null) PreviewSelected();
            else _previewPlayer.TogglePlayPause();
        });
        StopPreviewCommand = new RelayCommand(() => _previewPlayer.Stop());
        RemoveSelectedCommand = new RelayCommand(RemoveSelected);
        DeleteSelectedToRecycleCommand = new RelayCommand(DeleteSelectedToRecycle);
        ClearCompletedCommand = new RelayCommand(ClearCompleted);
        CopyResultsCommand = new RelayCommand(CopyResults);
        SaveNowCommand = new RelayCommand(() => _ = SaveCurrentDocumentAsync(forceSaveAs: false));
        SaveAsCommand = new RelayCommand(() => _ = SaveCurrentDocumentAsync(forceSaveAs: true));
        OpenSavedFileCommand = new RelayCommand(OpenFirstSavedFile);
        ClearResultsCommand = new RelayCommand(ClearResults);
        AddFilesCommand = new RelayCommand(BrowseAndAddFiles);
        SeekToSegmentCommand = new RelayCommand<TranscriptSegmentRow>(SeekToSegment);
        RenameSpeakerCommand = new RelayCommand<TranscriptSegmentRow>(seg =>
        {
            if (seg is not null && _currentDocument is not null)
                RenameSpeakerRequested?.Invoke(this, seg);
        });

        AppSettings.GlobalShowToolTips = _settings.ShowToolTips;
        UpdateModelBadge();
        LoadPersistedQueue();
        ReloadWatchers();
        _isPoppedOut = _settings.StartPoppedOut;
    }

    public SettingsViewModel CreateSettingsViewModel() =>
        new(_settings.Clone(), _profileStore, _diarizationService, updated =>
        {
            _settings = updated.Clone();
            AppSettings.GlobalShowToolTips = _settings.ShowToolTips;
            PersistSettings();
            NotifySaveToggles();
            OnPropertyChanged(nameof(IsOverwriteMode));
            OnPropertyChanged(nameof(ConflictButtonLabel));
            OnPropertyChanged(nameof(EnableDiarization));
            OnPropertyChanged(nameof(IncludeTimestampsInTxt));
            OnPropertyChanged(nameof(FormatTxt));
            OnPropertyChanged(nameof(FormatSrt));
            OnPropertyChanged(nameof(FormatVtt));
            OnPropertyChanged(nameof(FormatMd));
            OnPropertyChanged(nameof(WatchingSummary));
            OnPropertyChanged(nameof(UiScale));
            OnPropertyChanged(nameof(ResultFontSize));
            UpdateModelBadge();
            ReloadWatchers();
            RefreshSegmentColors();
            StatusMessage = "Settings saved.";
        });

    public void AddFiles(IEnumerable<string> paths, QueueItemSource source, bool startImmediately)
    {
        var addedRows = new List<QueueItemRow>();
        var skippedUnsupported = 0;

        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var path = raw.Trim();
            if (!File.Exists(path)) continue;

            if (!MediaFormatSupport.IsSupported(path, _settings.FfmpegPath))
            {
                skippedUnsupported++;
                continue;
            }

            var existingRow = QueueItems.FirstOrDefault(r =>
                string.Equals(r.FilePath, path, StringComparison.OrdinalIgnoreCase) &&
                r.Status is QueueItemStatus.Pending or QueueItemStatus.Inbox or QueueItemStatus.Running or QueueItemStatus.Diarizing);

            if (existingRow is not null)
            {
                if (startImmediately && existingRow.Status == QueueItemStatus.Inbox)
                {
                    existingRow.Model.Status = QueueItemStatus.Pending;
                    existingRow.Refresh();
                }
                addedRows.Add(existingRow);
                continue;
            }

            var meta = AudioMetadataService.ReadMetadata(path);
            var existingTranscripts = OutputPathResolver.FindExistingTranscripts(
                path,
                _settings.AutoSaveDefaultFolder ? _settings.DefaultOutputFolder : null);

            var item = new QueueItem
            {
                FilePath = path,
                FileName = Path.GetFileName(path),
                FileCreatedAt = meta.CreatedAt,
                FileSizeBytes = meta.FileSizeBytes,
                Duration = meta.Duration,
                Source = source,
                Status = source == QueueItemSource.WatchedFolder ? QueueItemStatus.Inbox : QueueItemStatus.Pending,
                HasExistingTranscript = existingTranscripts.Count > 0,
                ExistingTranscriptPaths = existingTranscripts
            };

            var row = new QueueItemRow(item);
            QueueItems.Add(row);
            addedRows.Add(row);
        }

        if (skippedUnsupported > 0)
        {
            StatusMessage = $"Skipped {skippedUnsupported} unsupported file(s). Native: .wav/.mp3/.flac/.ogg (install FFmpeg to unlock more).";
        }

        if (addedRows.Count > 0)
        {
            SelectedQueueItem = addedRows[0];
            OnPropertyChanged(nameof(QueueCountHeader));
            PersistQueue();

            if (startImmediately && !IsBusy)
            {
                _ = RunAllPendingAsync();
            }
        }
    }

    public async Task TranscribeSelectedAsync()
    {
        if (IsBusy || SelectedQueueItem is null) return;
        if (SelectedQueueItem.Model.Status == QueueItemStatus.Inbox)
        {
            SelectedQueueItem.Model.Status = QueueItemStatus.Pending;
            SelectedQueueItem.Refresh();
        }
        await ExecuteSingleRowAsync(SelectedQueueItem);
    }

    public async Task RunAllPendingAsync()
    {
        if (IsBusy || _isRunningAll) return;
        _isRunningAll = true;
        try
        {
            while (true)
            {
                var next = QueueItems.FirstOrDefault(r => r.Status == QueueItemStatus.Pending);
                if (next is null) break;
                SelectedQueueItem = next;
                await ExecuteSingleRowAsync(next);
                if (next.Status == QueueItemStatus.Canceled) break;
            }
        }
        finally
        {
            _isRunningAll = false;
        }
    }

    private async Task ExecuteSingleRowAsync(QueueItemRow row)
    {
        IsBusy = true;
        try
        {
            WatchedFolderConfig? folderCfg = null;
            if (!string.IsNullOrWhiteSpace(row.Model.WatchedFolderId))
            {
                folderCfg = _settings.WatchedFolders.FirstOrDefault(f => f.Id == row.Model.WatchedFolderId);
            }

            await _orchestrator.ProcessItemAsync(row.Model, _settings.Clone(), folderCfg);
        }
        finally
        {
            IsBusy = false;
            PersistQueue();
        }
    }

    public (IReadOnlyList<string> OrderedSpeakers, IReadOnlyCollection<string> ProfileNames) GetSpeakerPickerOptions()
    {
        var profiles = _profileStore.GetAllOrderedByRecent();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();

        void AddIfValid(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var trimmed = name.Trim();
            if (seen.Add(trimmed))
            {
                ordered.Add(trimmed);
            }
        }

        foreach (var recent in _recentSpeakerNames)
        {
            AddIfValid(recent);
        }

        foreach (var p in profiles)
        {
            AddIfValid(p.Name);
        }

        if (_currentDocument is not null)
        {
            foreach (var sp in _currentDocument.UniqueSpeakers)
            {
                if (!Regex.IsMatch(sp, @"^Speaker\s+\d+$", RegexOptions.IgnoreCase))
                {
                    AddIfValid(sp);
                }
            }
        }

        return (ordered, profiles.Select(p => p.Name).ToList());
    }

    public async Task ApplySpeakerRenameAsync(TranscriptSegmentRow segRow, string newName, bool applyToAllMatching, bool saveAsVoiceProfile)
    {
        if (_currentDocument is null || string.IsNullOrWhiteSpace(newName)) return;

        var trimmedName = newName.Trim();
        _recentSpeakerNames.RemoveAll(s => string.Equals(s, trimmedName, StringComparison.OrdinalIgnoreCase));
        _recentSpeakerNames.Insert(0, trimmedName);

        string? profileId = null;
        if (saveAsVoiceProfile)
        {
            try
            {
                var clusterId = segRow.SpeakerClusterId;
                float[]? embedding = null;

                if (applyToAllMatching && clusterId.HasValue && _currentDocument.ClusterEmbeddings.TryGetValue(clusterId.Value, out var existingEmb) && existingEmb.Length > 0)
                {
                    embedding = existingEmb;
                }
                else
                {
                    var matchingRanges = applyToAllMatching
                        ? _currentDocument.Segments
                            .Where(s => clusterId.HasValue ? s.SpeakerClusterId == clusterId : string.Equals(s.SpeakerLabel, segRow.SpeakerLabel, StringComparison.OrdinalIgnoreCase))
                            .Select(s => (s.Start.TotalSeconds, s.End.TotalSeconds))
                            .ToList()
                        : new List<(double, double)> { (segRow.Model.Start.TotalSeconds, segRow.Model.End.TotalSeconds) };

                    embedding = await _diarizationService.ExtractEmbeddingForSegmentsAsync(
                        _currentDocument.SourceFilePath, matchingRanges, _settings);
                }

                var profile = _profileStore.AddOrAppendSample(
                    trimmedName,
                    embedding,
                    _currentDocument.SourceFilePath,
                    segRow.Model.Start.TotalSeconds,
                    segRow.Model.End.TotalSeconds);
                profileId = profile.Id;
                StatusMessage = $"Saved voice profile '{profile.Name}' ({profile.SampleCount} sample(s)).";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Assigned speaker, but could not save voice profile: {ex.Message}";
            }
        }
        else
        {
            _profileStore.MarkAssigned(trimmedName);
        }

        var count = applyToAllMatching
            ? SpeakerAlignmentEngine.RenameSpeaker(
                _currentDocument,
                segRow.SpeakerClusterId,
                segRow.SpeakerLabel,
                trimmedName,
                profileId)
            : SpeakerAlignmentEngine.RenameSingleSegment(
                _currentDocument,
                segRow.Model,
                trimmedName,
                profileId);

        foreach (var r in SegmentRows) r.Refresh();
        RefreshDisplayedText();

        // Update already-saved transcript files only when there are no pending inline edits
        if (!HasUnsavedChanges && _lastSavedPaths.Count > 0)
        {
            foreach (var saved in _lastSavedPaths.ToList())
            {
                var ext = Path.GetExtension(saved).ToLowerInvariant();
                var fmt = ext switch
                {
                    ".srt" => OutputFormatFlags.Srt,
                    ".vtt" => OutputFormatFlags.Vtt,
                    ".md" => OutputFormatFlags.Md,
                    _ => OutputFormatFlags.Txt
                };
                var text = TranscriptFormatter.Format(_currentDocument, fmt, _settings.IncludeTimestampsInTxt, _settings.IncludeSpeakersInTxt);
                AtomicFileHelper.WriteTextAtomic(saved, text);
            }
            StatusMessage = $"Assigned {count} segment(s) to '{trimmedName}' and updated saved file(s).";
        }
        else if (_lastSavedPaths.Count > 0)
        {
            HasUnsavedChanges = true;
            StatusMessage = $"Assigned {count} segment(s) to '{trimmedName}' (click Save to write pending edits).";
        }
        else if (!saveAsVoiceProfile)
        {
            StatusMessage = $"Assigned {count} segment(s) to '{trimmedName}'.";
        }
    }

    private void OnSegmentTextEdited(TranscriptSegmentRow row)
    {
        HasUnsavedChanges = true;
        RefreshDisplayedText();
    }

    public TranscriptSegmentRow? SplitSegmentAt(TranscriptSegmentRow row, int caretIndex)
    {
        if (_currentDocument is null) return null;

        var newSeg = TranscriptEditor.SplitSegment(_currentDocument, row.Model, caretIndex);
        if (newSeg is null) return null;

        row.Refresh();
        var idx = SegmentRows.IndexOf(row);
        var newRow = new TranscriptSegmentRow(newSeg, OnSegmentTextEdited, ResolveSpeakerColor);
        if (idx >= 0 && idx < SegmentRows.Count)
        {
            SegmentRows.Insert(idx + 1, newRow);
        }
        else
        {
            SegmentRows.Add(newRow);
        }

        HasUnsavedChanges = true;
        RefreshDisplayedText();
        StatusMessage = $"Split entry at {newSeg.StartTimestampShort} (unsaved changes).";
        return newRow;
    }

    public void RefreshSegmentColors()
    {
        foreach (var r in SegmentRows)
        {
            r.Refresh();
        }
    }

    private string ResolveSpeakerColor(string? speakerLabel)
    {
        if (string.IsNullOrWhiteSpace(speakerLabel))
        {
            return SpeakerColorPalette.Palette[0];
        }

        var profileColor = _profileStore.GetColorForSpeaker(speakerLabel);
        if (profileColor is not null)
        {
            return profileColor;
        }

        if (Regex.IsMatch(speakerLabel.Trim(), @"^Speaker\s+\d+$", RegexOptions.IgnoreCase))
        {
            return SpeakerColorPalette.GetFallbackColorForLabel(speakerLabel);
        }

        if (_sessionSpeakerColors.TryGetValue(speakerLabel.Trim(), out var cached))
        {
            return cached;
        }

        var existingColors = _profileStore.GetAllOrderedByRecent()
            .Select(p => p.ColorHex)
            .Concat(_sessionSpeakerColors.Values)
            .ToList();
        var picked = SpeakerColorPalette.PickContrastingColor(existingColors);
        _sessionSpeakerColors[speakerLabel.Trim()] = picked;
        return picked;
    }

    public void PreviewSelected()
    {
        if (SelectedQueueItem is null) return;
        try
        {
            _previewPlayer.LoadAndPlay(SelectedQueueItem.FilePath);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Audio preview error: {ex.Message}";
        }
    }

    public void SeekPreview(double seconds)
    {
        _previewPlayer.Seek(TimeSpan.FromSeconds(seconds));
    }

    public void SeekToSegment(TranscriptSegmentRow? row)
    {
        if (row is null || _currentDocument is null) return;
        try
        {
            _previewPlayer.LoadAndPlay(_currentDocument.SourceFilePath, row.Model.Start);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not seek audio: {ex.Message}";
        }
    }

    private void RemoveSelected()
    {
        if (SelectedQueueItem is null) return;
        if (SelectedQueueItem.Status is QueueItemStatus.Running or QueueItemStatus.Diarizing)
        {
            StatusMessage = "Cannot remove the active job. Cancel it first.";
            return;
        }
        _previewPlayer.StopIfMatching(SelectedQueueItem.FilePath);
        QueueItems.Remove(SelectedQueueItem);
        SelectedQueueItem = QueueItems.FirstOrDefault();
        OnPropertyChanged(nameof(QueueCountHeader));
        PersistQueue();
    }

    private void DeleteSelectedToRecycle()
    {
        if (SelectedQueueItem is null) return;
        if (SelectedQueueItem.Status is QueueItemStatus.Running or QueueItemStatus.Diarizing)
        {
            StatusMessage = "Cannot delete the active job's audio file. Cancel it first.";
            return;
        }

        var path = SelectedQueueItem.FilePath;
        var name = SelectedQueueItem.FileName;
        _previewPlayer.StopIfMatching(path);

        // Recycle Bin silently without confirmation dialog per user requirement
        var recycled = RecycleBinHelper.SendToRecycleBin(path);
        if (recycled || !File.Exists(path))
        {
            _watcher.ClearKnownSignature(path);
            QueueItems.Remove(SelectedQueueItem);
            SelectedQueueItem = QueueItems.FirstOrDefault();
            OnPropertyChanged(nameof(QueueCountHeader));
            PersistQueue();
            StatusMessage = $"Moved '{name}' to Recycle Bin.";
        }
        else
        {
            StatusMessage = $"Could not move '{name}' to Recycle Bin (file may be in use).";
        }
    }

    private void ClearCompleted()
    {
        var toRemove = QueueItems.Where(r => r.Status is QueueItemStatus.Completed or QueueItemStatus.Canceled or QueueItemStatus.Skipped).ToList();
        foreach (var r in toRemove) QueueItems.Remove(r);
        OnPropertyChanged(nameof(QueueCountHeader));
        PersistQueue();
    }

    private void CopyResults()
    {
        if (string.IsNullOrEmpty(PlainTextResult)) return;
        CopyTextToClipboard(PlainTextResult);
        StatusMessage = "Transcript copied to clipboard.";
    }

    private async Task SaveCurrentDocumentAsync(bool forceSaveAs)
    {
        if (_currentDocument is null) return;
        try
        {
            string? explicitPath = null;
            if (forceSaveAs || _settings.EffectiveSaveMode == SaveDestinationMode.PromptSaveAs)
            {
                var firstExt = OutputPathResolver.GetSelectedExtensions(_settings.OutputFormats)[0];
                explicitPath = await PromptSavePathOnUiAsync(new QueueItem
                {
                    FilePath = _currentDocument.SourceFilePath,
                    FileName = _currentDocument.SourceFileName
                }, _currentDocument, firstExt);
                if (string.IsNullOrWhiteSpace(explicitPath)) return;
            }

            var saved = await _orchestrator.SaveOutputsAsync(_currentDocument, _settings, CancellationToken.None, explicitPath);
            if (saved.Count > 0)
            {
                _lastSavedPaths = saved;
                HasUnsavedChanges = false;
                if (SelectedQueueItem is not null && string.Equals(SelectedQueueItem.FilePath, _currentDocument.SourceFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedQueueItem.Model.OutputPaths = saved;
                    SelectedQueueItem.Model.HasExistingTranscript = true;
                    SelectedQueueItem.Refresh();
                    PersistQueue();
                }
                _dopusBridge.NotifyTranscriptionComplete(_settings, _currentDocument.SourceFilePath);
                StatusMessage = $"Saved: {string.Join(", ", saved.Select(Path.GetFileName))}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Save failed: {ex.Message}";
        }
    }

    private void OpenFirstSavedFile()
    {
        var path = _lastSavedPaths.FirstOrDefault(File.Exists);
        if (path is null)
        {
            StatusMessage = "No saved transcript file yet.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open file: {ex.Message}";
        }
    }

    private void ClearResults()
    {
        _currentDocument = null;
        _lastSavedPaths = [];
        HasUnsavedChanges = false;
        SegmentRows.Clear();
        PlainTextResult = string.Empty;
        ResultsTitle = "RESULTS";
        OnPropertyChanged(nameof(HasActiveResult));
    }

    private void BrowseAndAddFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Audio Files to Transcribe",
            Multiselect = true,
            Filter = MediaFormatSupport.DetectFfmpeg(_settings.FfmpegPath) is not null
                ? "Supported Audio/Video|*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.mp4;*.mkv;*.webm;*.opus;*.aac;*.wma|All Files|*.*"
                : "Native Whisper Audio|*.wav;*.mp3;*.flac;*.ogg|All Files|*.*"
        };

        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
        {
            AddFiles(dlg.FileNames, QueueItemSource.Manual, startImmediately: false);
        }
    }

    private void DisplayDocument(TranscriptDocument doc, List<string> savedPaths)
    {
        _currentDocument = doc;
        _lastSavedPaths = savedPaths.ToList();
        HasUnsavedChanges = false;
        ResultsTitle = "RESULTS";
        SegmentRows.Clear();
        foreach (var seg in doc.Segments)
        {
            SegmentRows.Add(new TranscriptSegmentRow(seg, OnSegmentTextEdited, ResolveSpeakerColor));
        }
        RefreshDisplayedText();
        OnPropertyChanged(nameof(HasActiveResult));
    }

    private void RefreshDisplayedText()
    {
        if (_currentDocument is null)
        {
            PlainTextResult = string.Empty;
            return;
        }
        PlainTextResult = TranscriptFormatter.FormatTxt(_currentDocument, _settings.IncludeTimestampsInTxt, _settings.IncludeSpeakersInTxt);
    }

    private void OnWatchedFileReady(object? sender, FileReadyEventArgs e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var existingRow = QueueItems.FirstOrDefault(r =>
                string.Equals(r.FilePath, e.FilePath, StringComparison.OrdinalIgnoreCase));
            if (existingRow is not null) return;

            var meta = AudioMetadataService.ReadMetadata(e.FilePath);
            var existingTranscripts = OutputPathResolver.FindExistingTranscripts(
                e.FilePath,
                _settings.AutoSaveDefaultFolder ? _settings.DefaultOutputFolder : null);

            var autoRun = e.Folder.ArrivalMode == WatchedArrivalMode.AutoTranscribe;
            var item = new QueueItem
            {
                FilePath = e.FilePath,
                FileName = Path.GetFileName(e.FilePath),
                FileCreatedAt = meta.CreatedAt,
                FileSizeBytes = meta.FileSizeBytes,
                Duration = meta.Duration,
                Source = QueueItemSource.WatchedFolder,
                WatchedFolderId = e.Folder.Id,
                Status = autoRun ? QueueItemStatus.Pending : QueueItemStatus.Inbox,
                HasExistingTranscript = existingTranscripts.Count > 0,
                ExistingTranscriptPaths = existingTranscripts
            };

            QueueItems.Add(new QueueItemRow(item));
            OnPropertyChanged(nameof(QueueCountHeader));
            PersistQueue();
            StatusMessage = autoRun
                ? $"Auto-queued from watched folder: {item.FileName}"
                : $"New inbox file (triage): {item.FileName}";

            if (autoRun && !IsBusy)
            {
                _ = RunAllPendingAsync();
            }
        });
    }

    private void OnPreviewStateChanged(object? sender, EventArgs e)
    {
        IsPlaying = _previewPlayer.IsPlaying;
        OnPropertyChanged(nameof(PlayPauseIcon));
        var dur = _previewPlayer.Duration;
        var pos = _previewPlayer.Position;
        PreviewDurationSeconds = Math.Max(1, dur.TotalSeconds);
        if (!_isUserSeeking)
        {
            PreviewPositionSeconds = Math.Clamp(pos.TotalSeconds, 0, PreviewDurationSeconds);
        }
        PreviewTimeText = $"{FormatMmSs(pos)} / {FormatMmSs(dur)}";

        var isCurrentDocPlaying = _currentDocument is not null &&
            string.Equals(_previewPlayer.CurrentFilePath, _currentDocument.SourceFilePath, StringComparison.OrdinalIgnoreCase) &&
            (_previewPlayer.IsPlaying || _previewPlayer.IsPaused);

        for (var i = 0; i < SegmentRows.Count; i++)
        {
            var seg = SegmentRows[i].Model;
            var isLast = i == SegmentRows.Count - 1;
            SegmentRows[i].IsActivePlayback = isCurrentDocPlaying &&
                pos >= seg.Start &&
                (isLast ? pos <= seg.End : pos < seg.End);
        }
    }

    private Task<string?> PromptSavePathOnUiAsync(QueueItem item, TranscriptDocument doc, string defaultExtension)
    {
        var tcs = new TaskCompletionSource<string?>();
        Application.Current.Dispatcher.Invoke(() =>
        {
            var dlg = new SaveFileDialog
            {
                Title = $"Save Transcript — {item.FileName}",
                FileName = Path.GetFileNameWithoutExtension(item.FilePath) + defaultExtension,
                InitialDirectory = Path.GetDirectoryName(item.FilePath),
                DefaultExt = defaultExtension,
                Filter = "Text (*.txt)|*.txt|SubRip (*.srt)|*.srt|WebVTT (*.vtt)|*.vtt|Markdown (*.md)|*.md|All Files|*.*"
            };
            tcs.SetResult(dlg.ShowDialog() == true ? dlg.FileName : null);
        });
        return tcs.Task;
    }

    private void ToggleFormat(OutputFormatFlags flag, bool enabled)
    {
        var next = enabled ? (_settings.OutputFormats | flag) : (_settings.OutputFormats & ~flag);
        if (next == OutputFormatFlags.None) next = OutputFormatFlags.Txt;
        _settings.OutputFormats = next;
        PersistSettings();
        OnPropertyChanged(nameof(FormatTxt));
        OnPropertyChanged(nameof(FormatSrt));
        OnPropertyChanged(nameof(FormatVtt));
        OnPropertyChanged(nameof(FormatMd));
    }

    private void NotifySaveToggles()
    {
        OnPropertyChanged(nameof(AutoSaveSameFolder));
        OnPropertyChanged(nameof(AutoSaveDefaultFolder));
        OnPropertyChanged(nameof(SaveModeIndicator));
    }

    private void UpdateModelBadge()
    {
        var modelShort = string.IsNullOrWhiteSpace(_settings.SelectedModelPath)
            ? "no model"
            : Path.GetFileNameWithoutExtension(_settings.SelectedModelPath).Replace("ggml-", "");
        ComputeBadge = _settings.UseWarmServer && WhisperServerClient.IsAvailable(_settings)
            ? $"Warm · {modelShort}"
            : $"CUDA/CLI · {modelShort}";
    }

    private void ReloadWatchers()
    {
        _watcher.UpdateWatches(_settings.WatchedFolders, _settings.FfmpegPath);
        OnPropertyChanged(nameof(WatchingSummary));
    }

    private void LoadPersistedQueue()
    {
        foreach (var item in _queueStore.Load())
        {
            QueueItems.Add(new QueueItemRow(item));
        }
        SelectedQueueItem = QueueItems.FirstOrDefault();
        OnPropertyChanged(nameof(QueueCountHeader));
    }

    private void PersistQueue() => _queueStore.Save(QueueItems.Select(r => r.Model));
    private void PersistSettings() => _settingsStore.Save(_settings);

    private static void CopyTextToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch
        {
            // Clipboard may momentarily be locked by another Windows process
        }
    }

    private static string FormatMmSs(TimeSpan ts) =>
        ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");

    public void Dispose()
    {
        _watcher.Dispose();
        _previewPlayer.Dispose();
        _orchestrator.Dispose();
    }
}

public sealed class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Predicate<T?>? _canExecute;

    public RelayCommand(Action<T?> execute, Predicate<T?>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke((T?)parameter) ?? true;
    public void Execute(object? parameter) => _execute((T?)parameter);

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}
