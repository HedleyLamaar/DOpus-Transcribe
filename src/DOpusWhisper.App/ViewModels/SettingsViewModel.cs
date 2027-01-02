using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;
using Microsoft.Win32;

namespace DOpusWhisper.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _working;
    private readonly VoiceProfileStore _profileStore;
    private readonly SherpaDiarizationService _diarizationService;
    private readonly SherpaModelManager _modelManager = new();
    private readonly GitHubUpdateService _updateService = new();
    private readonly Action<AppSettings> _onSave;

    private string _newProfileName = string.Empty;
    private string _modelDownloadStatus = string.Empty;
    private string _diagnosticsStatus = string.Empty;
    private double _modelDownloadProgress;
    private bool _isDownloadingModels;
    private bool _isCheckingUpdates;
    private bool _isInstallingUpdate;
    private bool _isUpdateAvailable;
    private string _updateStatusText = "Click 'Check for Updates' to check GitHub for a newer release.";
    private string _latestVersionTag = string.Empty;
    private string _updateReleaseNotes = string.Empty;
    private double _updateDownloadProgress;
    private UpdateCheckResult? _latestUpdate;
    private WatchedFolderConfig? _selectedWatchedFolder;
    private VoiceProfile? _selectedProfile;
    private EnvironmentReport? _lastReport;

    public AppSettings Draft => _working;
    public ObservableCollection<string> DiscoveredModels { get; } = [];
    public ObservableCollection<WatchedFolderConfig> WatchedFolders { get; } = [];
    public ObservableCollection<VoiceProfile> VoiceProfiles { get; } = [];
    public ObservableCollection<DiagnosticCheckItem> DiagnosticChecks { get; } = [];

    public string[] AvailableLanguages { get; } = ["en", "auto", "es", "fr", "de", "it", "pt", "nl", "ja", "zh", "ko", "ru"];
    public WatchedArrivalMode[] ArrivalModes { get; } = [WatchedArrivalMode.ManualTriage, WatchedArrivalMode.AutoTranscribe];
    public PostProcessAction[] PostProcessActions { get; } = [PostProcessAction.Keep, PostProcessAction.MoveToProcessed, PostProcessAction.Recycle];

    public string AppTitle => "DOpus Transcribe";
    public string CurrentVersion => GitHubUpdateService.GetCurrentVersionString(typeof(SettingsViewModel).Assembly);
    public string AuthorName => GitHubUpdateService.AuthorName;
    public string GitHubProfileUrl => GitHubUpdateService.GitHubProfileUrl;
    public string GitHubRepoUrl => GitHubUpdateService.GitHubRepoUrl;
    public string LicenseText => GitHubUpdateService.LicenseSummary;

    public string NewProfileName { get => _newProfileName; set => SetProperty(ref _newProfileName, value); }
    public string ModelDownloadStatus { get => _modelDownloadStatus; set => SetProperty(ref _modelDownloadStatus, value); }
    public string DiagnosticsStatus { get => _diagnosticsStatus; set => SetProperty(ref _diagnosticsStatus, value); }
    public double ModelDownloadProgress { get => _modelDownloadProgress; set => SetProperty(ref _modelDownloadProgress, value); }
    public bool IsDownloadingModels { get => _isDownloadingModels; set => SetProperty(ref _isDownloadingModels, value); }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        set
        {
            if (SetProperty(ref _isCheckingUpdates, value))
            {
                OnPropertyChanged(nameof(CanCheckForUpdates));
            }
        }
    }

    public bool IsInstallingUpdate
    {
        get => _isInstallingUpdate;
        set
        {
            if (SetProperty(ref _isInstallingUpdate, value))
            {
                OnPropertyChanged(nameof(CanCheckForUpdates));
                OnPropertyChanged(nameof(CanInstallUpdate));
            }
        }
    }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        set
        {
            if (SetProperty(ref _isUpdateAvailable, value))
            {
                OnPropertyChanged(nameof(CanInstallUpdate));
            }
        }
    }

    public bool CanCheckForUpdates => !IsCheckingUpdates && !IsInstallingUpdate;
    public bool CanInstallUpdate => IsUpdateAvailable && !IsInstallingUpdate;

    public string UpdateStatusText { get => _updateStatusText; set => SetProperty(ref _updateStatusText, value); }
    public string LatestVersionTag { get => _latestVersionTag; set => SetProperty(ref _latestVersionTag, value); }
    public string UpdateReleaseNotes { get => _updateReleaseNotes; set => SetProperty(ref _updateReleaseNotes, value); }
    public double UpdateDownloadProgress { get => _updateDownloadProgress; set => SetProperty(ref _updateDownloadProgress, value); }

    public double UiScale
    {
        get => _working.UiScale;
        set
        {
            var clamped = Math.Clamp(value, 0.85, 1.60);
            if (Math.Abs(_working.UiScale - clamped) < 0.001) return;
            _working.UiScale = clamped;
            OnPropertyChanged();
        }
    }

    public bool AutoSaveSameFolder
    {
        get => _working.AutoSaveSameFolder;
        set
        {
            if (_working.AutoSaveSameFolder == value) return;
            _working.AutoSaveSameFolder = value;
            if (value) _working.AutoSaveDefaultFolder = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoSaveDefaultFolder));
        }
    }

    public bool AutoSaveDefaultFolder
    {
        get => _working.AutoSaveDefaultFolder;
        set
        {
            if (_working.AutoSaveDefaultFolder == value) return;
            _working.AutoSaveDefaultFolder = value;
            if (value) _working.AutoSaveSameFolder = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoSaveSameFolder));
        }
    }

    public WatchedFolderConfig? SelectedWatchedFolder
    {
        get => _selectedWatchedFolder;
        set => SetProperty(ref _selectedWatchedFolder, value);
    }

    public VoiceProfile? SelectedProfile
    {
        get => _selectedProfile;
        set => SetProperty(ref _selectedProfile, value);
    }

    public RelayCommand RescanModelsCommand { get; }
    public RelayCommand BrowseWhisperCliCommand { get; }
    public RelayCommand BrowseModelsDirCommand { get; }
    public RelayCommand BrowseDefaultOutputCommand { get; }
    public RelayCommand BrowseVadModelCommand { get; }
    public RelayCommand BrowseFfmpegCommand { get; }
    public RelayCommand AddWatchedFolderCommand { get; }
    public RelayCommand RemoveWatchedFolderCommand { get; }
    public RelayCommand DownloadSherpaModelsCommand { get; }
    public RelayCommand EnrollProfileFromClipCommand { get; }
    public RelayCommand AddSampleToProfileCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }
    public RelayCommand PickProfileColorCommand { get; }
    public RelayCommand RunDiagnosticsCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }
    public RelayCommand OpenUrlCommand { get; }
    public RelayCommand CheckForUpdatesCommand { get; }
    public RelayCommand InstallUpdateCommand { get; }
    public RelayCommand OpenUpdateDownloadUrlCommand { get; }
    public RelayCommand OpenUpdateReleaseUrlCommand { get; }
    public RelayCommand SaveCommand { get; }

    public event EventHandler<VoiceProfile>? PickProfileColorRequested;
    public event EventHandler? RequestClose;

    public SettingsViewModel(
        AppSettings initial,
        VoiceProfileStore profileStore,
        SherpaDiarizationService diarizationService,
        Action<AppSettings> onSave)
    {
        _working = initial;
        _profileStore = profileStore;
        _diarizationService = diarizationService;
        _onSave = onSave;

        foreach (var wf in _working.WatchedFolders) WatchedFolders.Add(wf);
        RefreshProfiles();
        RescanModels();
        RunDiagnostics();

        RescanModelsCommand = new RelayCommand(RescanModels);
        BrowseWhisperCliCommand = new RelayCommand(() => BrowseFile("whisper-cli.exe|whisper-cli.exe|Executables|*.exe", p => { _working.WhisperCliPath = p; OnPropertyChanged(nameof(Draft)); RunDiagnostics(); }));
        BrowseModelsDirCommand = new RelayCommand(() => BrowseFolder("Select Whisper Models Folder", p => { _working.ModelsDirectory = p; OnPropertyChanged(nameof(Draft)); RescanModels(); }));
        BrowseDefaultOutputCommand = new RelayCommand(() => BrowseFolder("Select Default Transcript Output Folder", p => { _working.DefaultOutputFolder = p; OnPropertyChanged(nameof(Draft)); }));
        BrowseVadModelCommand = new RelayCommand(() => BrowseFile("VAD Model|*.bin|All Files|*.*", p => { _working.VadModelPath = p; OnPropertyChanged(nameof(Draft)); RunDiagnostics(); }));
        BrowseFfmpegCommand = new RelayCommand(() => BrowseFile("ffmpeg.exe|ffmpeg.exe|Executables|*.exe", p => { _working.FfmpegPath = p; OnPropertyChanged(nameof(Draft)); RunDiagnostics(); }));
        AddWatchedFolderCommand = new RelayCommand(AddWatchedFolder);
        RemoveWatchedFolderCommand = new RelayCommand(RemoveWatchedFolder);
        DownloadSherpaModelsCommand = new RelayCommand(() => _ = DownloadSherpaModelsAsync());
        EnrollProfileFromClipCommand = new RelayCommand(() => _ = EnrollProfileFromClipAsync(appendToSelected: false));
        AddSampleToProfileCommand = new RelayCommand(() => _ = EnrollProfileFromClipAsync(appendToSelected: true));
        DeleteProfileCommand = new RelayCommand(DeleteSelectedProfile);
        PickProfileColorCommand = new RelayCommand(param =>
        {
            if (param is VoiceProfile profile)
            {
                PickProfileColorRequested?.Invoke(this, profile);
            }
        });
        RunDiagnosticsCommand = new RelayCommand(RunDiagnostics);
        CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);
        OpenUrlCommand = new RelayCommand(param =>
        {
            if (param is string url && !string.IsNullOrWhiteSpace(url)) OpenUrl(url);
        });
        CheckForUpdatesCommand = new RelayCommand(() => _ = CheckForUpdatesAsync());
        InstallUpdateCommand = new RelayCommand(() => _ = InstallUpdateAsync());
        OpenUpdateDownloadUrlCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrWhiteSpace(_latestUpdate?.DownloadUrl)) OpenUrl(_latestUpdate.DownloadUrl);
        });
        OpenUpdateReleaseUrlCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrWhiteSpace(_latestUpdate?.ReleaseUrl)) OpenUrl(_latestUpdate.ReleaseUrl);
        });
        SaveCommand = new RelayCommand(SaveAndClose);
    }

    private void RescanModels()
    {
        DiscoveredModels.Clear();
        foreach (var m in EnvironmentChecker.DiscoverWhisperModels(_working.ModelsDirectory))
        {
            DiscoveredModels.Add(m);
        }
        if (!string.IsNullOrWhiteSpace(_working.SelectedModelPath) &&
            !DiscoveredModels.Contains(_working.SelectedModelPath, StringComparer.OrdinalIgnoreCase))
        {
            DiscoveredModels.Insert(0, _working.SelectedModelPath);
        }
    }

    private void RefreshProfiles()
    {
        VoiceProfiles.Clear();
        foreach (var p in _profileStore.GetAll()) VoiceProfiles.Add(p);
    }

    private void RunDiagnostics()
    {
        DiagnosticChecks.Clear();
        _lastReport = EnvironmentChecker.Check(_working);
        foreach (var c in _lastReport.Checks) DiagnosticChecks.Add(c);
        DiagnosticsStatus = string.Empty;
    }

    private void CopyDiagnostics()
    {
        _lastReport ??= EnvironmentChecker.Check(_working);
        var reportText = EnvironmentChecker.FormatReport(_lastReport, _working);
        Clipboard.SetText(reportText);
        DiagnosticsStatus = "Copied diagnostics to clipboard.";
    }

    private void AddWatchedFolder()
    {
        BrowseFolder("Select Folder to Monitor for New Audio", folder =>
        {
            var wf = new WatchedFolderConfig
            {
                Path = folder,
                Enabled = true,
                Recursive = false,
                ArrivalMode = WatchedArrivalMode.ManualTriage,
                SettleDelayMs = 1500,
                PostProcessAction = PostProcessAction.Keep
            };
            WatchedFolders.Add(wf);
            SelectedWatchedFolder = wf;
        });
    }

    private void RemoveWatchedFolder()
    {
        if (SelectedWatchedFolder is null) return;
        WatchedFolders.Remove(SelectedWatchedFolder);
        SelectedWatchedFolder = WatchedFolders.FirstOrDefault();
    }

    private async Task DownloadSherpaModelsAsync()
    {
        if (IsDownloadingModels) return;
        IsDownloadingModels = true;
        ModelDownloadProgress = 0;
        ModelDownloadStatus = "Starting download…";

        var progress = new Progress<(double Percent, string Status)>(p =>
        {
            ModelDownloadProgress = p.Percent;
            ModelDownloadStatus = p.Status;
        });

        try
        {
            await _modelManager.DownloadModelsAsync(_working, progress);
            RunDiagnostics();
        }
        catch (Exception ex)
        {
            ModelDownloadStatus = $"Download failed: {ex.Message}";
        }
        finally
        {
            IsDownloadingModels = false;
        }
    }

    private async Task EnrollProfileFromClipAsync(bool appendToSelected)
    {
        var name = appendToSelected ? SelectedProfile?.Name : NewProfileName;
        if (string.IsNullOrWhiteSpace(name))
        {
            ModelDownloadStatus = appendToSelected
                ? "Select a voice profile first."
                : "Enter a speaker name before selecting a voice sample clip.";
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = $"Select 5–15s Reference Audio for '{name}'",
            Filter = "Audio Files|*.wav;*.mp3;*.flac;*.ogg|All Files|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ModelDownloadStatus = $"Enrolling '{name}'…";
            var embedding = await _diarizationService.ExtractEmbeddingFromFileAsync(dlg.FileName, _working);
            var profile = _profileStore.AddOrAppendSample(name, embedding, dlg.FileName);
            RefreshProfiles();
            SelectedProfile = VoiceProfiles.FirstOrDefault(p => p.Id == profile.Id);
            if (!appendToSelected) NewProfileName = string.Empty;
            ModelDownloadStatus = $"Enrolled '{profile.Name}' ({profile.SampleCount} sample(s)).";
        }
        catch (Exception ex)
        {
            ModelDownloadStatus = $"Enrollment failed: {ex.Message}";
        }
    }

    private void DeleteSelectedProfile()
    {
        if (SelectedProfile is null) return;
        _profileStore.Delete(SelectedProfile.Id);
        RefreshProfiles();
        SelectedProfile = VoiceProfiles.FirstOrDefault();
    }

    public void ApplyProfileColor(VoiceProfile profile, string colorHex)
    {
        _profileStore.SetColor(profile.Id, colorHex);
        RefreshProfiles();
        SelectedProfile = VoiceProfiles.FirstOrDefault(p => p.Id == profile.Id);
        ModelDownloadStatus = $"Updated color for '{profile.Name}' to {colorHex}.";
    }

    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates || IsInstallingUpdate) return;
        IsCheckingUpdates = true;
        IsUpdateAvailable = false;
        LatestVersionTag = string.Empty;
        UpdateReleaseNotes = string.Empty;
        UpdateStatusText = "Checking GitHub for updates...";

        try
        {
            _latestUpdate = await _updateService.CheckForUpdatesAsync(CurrentVersion);
            if (_latestUpdate.IsUpdateAvailable)
            {
                IsUpdateAvailable = true;
                LatestVersionTag = _latestUpdate.TagName;
                UpdateReleaseNotes = string.IsNullOrWhiteSpace(_latestUpdate.ReleaseNotes)
                    ? string.Empty
                    : _latestUpdate.ReleaseNotes.Trim();
                UpdateStatusText = $"Update available: {_latestUpdate.TagName} (installed: v{CurrentVersion}).";
            }
            else
            {
                IsUpdateAvailable = false;
                UpdateStatusText = $"DOpus Transcribe is up to date (v{CurrentVersion}).";
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Update check failed: {ex.Message}";
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (IsInstallingUpdate || _latestUpdate is null || !_latestUpdate.IsUpdateAvailable) return;
        IsInstallingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateStatusText = "Downloading update package...";

        try
        {
            var installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            if (string.IsNullOrWhiteSpace(installDir))
            {
                installDir = AppSettings.AppDataDirectory;
            }

            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                UpdateDownloadProgress = p.Percent;
                UpdateStatusText = p.Status;
            });

            var launcherScript = await _updateService.DownloadAndStageUpdateAsync(
                _latestUpdate.DownloadUrl,
                installDir,
                Environment.ProcessId,
                progress);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{launcherScript}\"",
                UseShellExecute = true,
                WorkingDirectory = Path.GetTempPath()
            });

            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Update failed: {ex.Message}";
            IsInstallingUpdate = false;
        }
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Could not open link: {ex.Message}";
        }
    }

    private void SaveAndClose()
    {
        _working.WatchedFolders = WatchedFolders.ToList();
        _working.NormalizeSaveToggles();
        _onSave(_working);
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private static void BrowseFile(string filter, Action<string> onPick)
    {
        var dlg = new OpenFileDialog { Filter = filter };
        if (dlg.ShowDialog() == true) onPick(dlg.FileName);
    }

    private static void BrowseFolder(string title, Action<string> onPick)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (dlg.ShowDialog() == true) onPick(dlg.FolderName);
    }
}
