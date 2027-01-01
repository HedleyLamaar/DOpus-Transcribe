using System.Text;
using System.Windows;
using System.Windows.Controls;
using DOpusWhisper.App.Services;
using DOpusWhisper.App.ViewModels;
using DOpusWhisper.App.Views;
using DOpusWhisper.Core.Models;
using DOpusWhisper.Core.Services;

namespace DOpusWhisper.App;

public partial class App : Application
{
    private NamedPipeIpcServer? _ipcServer;
    private MainWindow? _mainWindow;
    private MainViewModel? _mainViewModel;
    private DOpusBridgeService? _dopusBridge;
    private SettingsStore? _settingsStore;
    private ListerBounds? _initialListerBounds;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ToolTipService.InitialShowDelayProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(250));
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            ToolTipService.ToolTipOpeningEvent,
            new ToolTipEventHandler((_, args) =>
            {
                if (!AppSettings.GlobalShowToolTips)
                {
                    args.Handled = true;
                }
            }));

        DispatcherUnhandledException += (_, exArgs) =>
        {
            try
            {
                var logDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DOpusWhisper");
                System.IO.Directory.CreateDirectory(logDir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(logDir, "crash.log"),
                    $"[{DateTimeOffset.Now:O}] {exArgs.Exception}\n\n");
            }
            catch { }

            MessageBox.Show(
                $"DOpus Transcribe encountered an error:\n\n{exArgs.Exception.Message}",
                "DOpus Transcribe Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            exArgs.Handled = true;
        };

        var ipcMsg = ParseStartupArgs(e.Args, out var tempFileListToDelete);

        // Try forwarding to an already-running instance first (single-instance right sidebar)
        var forwarded = await NamedPipeIpcServer.TrySendAsync(ipcMsg, timeoutMs: 400);
        if (forwarded)
        {
            CleanupTempFileList(tempFileListToDelete);
            Shutdown(0);
            return;
        }

        _settingsStore = new SettingsStore();
        var queueStore = new QueueStore();
        var profileStore = new VoiceProfileStore();
        _dopusBridge = new DOpusBridgeService();

        _mainViewModel = new MainViewModel(_settingsStore, queueStore, profileStore, _dopusBridge);
        _mainWindow = new MainWindow(_mainViewModel, _dopusBridge);
        MainWindow = _mainWindow;

        _ipcServer = new NamedPipeIpcServer();
        _ipcServer.MessageReceived += (_, msg) => Dispatcher.InvokeAsync(() => HandleIpcMessage(msg));
        _ipcServer.Start();

        _mainWindow.Show();
        HandleIpcMessage(ipcMsg);
        CleanupTempFileList(tempFileListToDelete);
    }

    private void HandleIpcMessage(IpcMessage msg)
    {
        if (_mainWindow is null || _mainViewModel is null) return;

        if (msg.Lister is not null)
        {
            _initialListerBounds = msg.Lister;
            _mainWindow.UpdateListerTarget(msg.Lister);
        }

        switch (msg.Command)
        {
            case IpcCommandType.TogglePanel:
                if (msg.Files.Count == 0 && _mainWindow.IsVisible)
                {
                    _mainWindow.Close();
                    return;
                }
                _mainWindow.ShowAndActivate();
                if (msg.Files.Count > 0)
                {
                    _mainViewModel.AddFiles(msg.Files, QueueItemSource.DOpusSelection, msg.StartImmediately);
                }
                break;

            case IpcCommandType.AddFiles:
                _mainWindow.ShowAndActivate();
                if (msg.PopOut) _mainViewModel.IsPoppedOut = true;
                if (msg.Files.Count > 0)
                {
                    _mainViewModel.AddFiles(msg.Files, QueueItemSource.DOpusSelection, msg.StartImmediately);
                }
                break;

            case IpcCommandType.PopOut:
                _mainWindow.ShowAndActivate();
                _mainViewModel.IsPoppedOut = true;
                break;

            case IpcCommandType.Dock:
                _mainWindow.ShowAndActivate();
                _mainViewModel.IsPoppedOut = false;
                break;

            case IpcCommandType.OpenSettings:
                _mainWindow.ShowAndActivate();
                _mainWindow.OpenSettings();
                break;

            case IpcCommandType.ClosePanel:
                _mainWindow.Close();
                break;

            case IpcCommandType.ShowPanel:
            default:
                _mainWindow.ShowAndActivate();
                if (msg.PopOut) _mainViewModel.IsPoppedOut = true;
                if (msg.Files.Count > 0)
                {
                    _mainViewModel.AddFiles(msg.Files, QueueItemSource.DOpusSelection, msg.StartImmediately);
                }
                break;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_dopusBridge is not null && _settingsStore is not null && _initialListerBounds is not null)
        {
            _dopusBridge.RestorePreviousPanes(
                _settingsStore.Load(),
                _initialListerBounds.PreviousViewPane,
                _initialListerBounds.PreviousMetaPane);
        }

        _ipcServer?.Dispose();
        _mainViewModel?.Dispose();
        base.OnExit(e);
    }

    private static IpcMessage ParseStartupArgs(string[] args, out string? tempFileListPath)
    {
        tempFileListPath = null;
        var msg = new IpcMessage
        {
            Command = IpcCommandType.ShowPanel,
            StartImmediately = true
        };
        var lister = new ListerBounds();
        var hasListerInfo = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--queue":
                    msg.StartImmediately = false;
                    msg.Command = IpcCommandType.AddFiles;
                    break;
                case "--toggle":
                    msg.Command = IpcCommandType.TogglePanel;
                    break;
                case "--popout":
                    msg.PopOut = true;
                    break;
                case "--settings":
                    msg.Command = IpcCommandType.OpenSettings;
                    break;
                case "--close":
                    msg.Command = IpcCommandType.ClosePanel;
                    break;
                case "--file-list" when i + 1 < args.Length:
                    tempFileListPath = args[++i];
                    if (File.Exists(tempFileListPath))
                    {
                        foreach (var line in File.ReadAllLines(tempFileListPath, Encoding.UTF8))
                        {
                            var trimmed = line.Trim();
                            if (!string.IsNullOrEmpty(trimmed)) msg.Files.Add(trimmed);
                        }
                    }
                    break;
                case "--file" when i + 1 < args.Length:
                    msg.Files.Add(args[++i]);
                    break;
                case "--lister-title" when i + 1 < args.Length:
                    lister.Title = args[++i];
                    hasListerInfo = true;
                    break;
                case "--lister-hwnd" when i + 1 < args.Length:
                    if (long.TryParse(args[++i], out var hwnd))
                    {
                        lister.Hwnd = hwnd;
                        hasListerInfo = true;
                    }
                    break;
                case "--lister-rect" when i + 1 < args.Length:
                    var parts = args[++i].Split(',');
                    if (parts.Length == 4 &&
                        int.TryParse(parts[0], out var l) &&
                        int.TryParse(parts[1], out var t) &&
                        int.TryParse(parts[2], out var r) &&
                        int.TryParse(parts[3], out var b))
                    {
                        lister.Left = l;
                        lister.Top = t;
                        lister.Right = r;
                        lister.Bottom = b;
                        hasListerInfo = true;
                    }
                    break;
                case "--prev-viewpane" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var vp)) lister.PreviousViewPane = vp;
                    break;
                case "--prev-metapane" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var mp)) lister.PreviousMetaPane = mp;
                    break;
                default:
                    if (!arg.StartsWith("--") && File.Exists(arg))
                    {
                        msg.Files.Add(arg);
                    }
                    break;
            }
        }

        if (hasListerInfo) msg.Lister = lister;
        return msg;
    }

    private static void CleanupTempFileList(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path) && path.StartsWith(AppSettings.TempRootDirectory, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort
        }
    }
}
