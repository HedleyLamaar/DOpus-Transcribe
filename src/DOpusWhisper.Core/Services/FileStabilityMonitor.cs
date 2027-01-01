using DOpusWhisper.Core.Models;

namespace DOpusWhisper.Core.Services;

public sealed record FileReadyEventArgs(string FilePath, WatchedFolderConfig Folder);

public sealed class FileStabilityMonitor : IDisposable
{
    private readonly object _lock = new();
    private readonly List<(FileSystemWatcher Watcher, WatchedFolderConfig Config)> _watchers = [];
    private readonly Dictionary<string, CandidateState> _candidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _emittedSignatures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _pollTimer;
    private string? _ffmpegPath;
    private bool _disposed;

    public event EventHandler<FileReadyEventArgs>? FileReady;

    private sealed class CandidateState
    {
        public required string FilePath { get; init; }
        public required WatchedFolderConfig Folder { get; init; }
        public long LastLength { get; set; } = -1;
        public DateTime LastWriteUtc { get; set; }
        public DateTime StableSinceUtc { get; set; }
    }

    public FileStabilityMonitor(int pollIntervalMs = 350)
    {
        _pollTimer = new Timer(_ => PollCandidates(), null, pollIntervalMs, pollIntervalMs);
    }

    public void UpdateWatches(IEnumerable<WatchedFolderConfig> folders, string? ffmpegPath = null)
    {
        lock (_lock)
        {
            _ffmpegPath = ffmpegPath;
            DisposeWatchersUnlocked();

            foreach (var cfg in folders.Where(f => f.Enabled && !string.IsNullOrWhiteSpace(f.Path)))
            {
                if (!Directory.Exists(cfg.Path)) continue;

                try
                {
                    var watcher = new FileSystemWatcher(cfg.Path)
                    {
                        IncludeSubdirectories = cfg.Recursive,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                        EnableRaisingEvents = true
                    };

                    var captured = cfg;
                    watcher.Created += (_, e) => EnqueueCandidate(e.FullPath, captured);
                    watcher.Changed += (_, e) => EnqueueCandidate(e.FullPath, captured);
                    watcher.Renamed += (_, e) => EnqueueCandidate(e.FullPath, captured);
                    watcher.Error += (_, _) => { /* ignore transient buffer errors */ };

                    _watchers.Add((watcher, captured));
                }
                catch
                {
                    // Skip unreadable/invalid folder gracefully
                }
            }
        }
    }

    public void EnqueueCandidate(string filePath, WatchedFolderConfig folder)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        if (MediaFormatSupport.IsIgnoredTempFile(filePath)) return;

        string? ffmpeg;
        lock (_lock)
        {
            ffmpeg = _ffmpegPath;
        }

        if (!MediaFormatSupport.IsSupported(filePath, ffmpeg)) return;

        lock (_lock)
        {
            if (!_candidates.TryGetValue(filePath, out var existing))
            {
                _candidates[filePath] = new CandidateState
                {
                    FilePath = filePath,
                    Folder = folder,
                    LastLength = -1,
                    StableSinceUtc = DateTime.UtcNow
                };
            }
            else
            {
                existing.StableSinceUtc = DateTime.UtcNow;
                existing.LastLength = -1;
            }
        }
    }

    public void ClearKnownSignature(string filePath)
    {
        lock (_lock)
        {
            _emittedSignatures.RemoveWhere(sig => sig.StartsWith(filePath + "|", StringComparison.OrdinalIgnoreCase));
        }
    }

    private void PollCandidates()
    {
        if (_disposed) return;

        List<FileReadyEventArgs> ready = [];
        var now = DateTime.UtcNow;

        lock (_lock)
        {
            if (_candidates.Count == 0) return;

            var keys = _candidates.Keys.ToList();
            foreach (var key in keys)
            {
                var state = _candidates[key];
                if (!File.Exists(state.FilePath))
                {
                    _candidates.Remove(key);
                    continue;
                }

                FileInfo fi;
                try
                {
                    fi = new FileInfo(state.FilePath);
                }
                catch
                {
                    continue;
                }

                if (fi.Length <= 0)
                {
                    state.LastLength = 0;
                    state.StableSinceUtc = now;
                    continue;
                }

                if (fi.Length != state.LastLength || fi.LastWriteTimeUtc != state.LastWriteUtc)
                {
                    state.LastLength = fi.Length;
                    state.LastWriteUtc = fi.LastWriteTimeUtc;
                    state.StableSinceUtc = now;
                    continue;
                }

                var settleMs = Math.Max(200, state.Folder.SettleDelayMs);
                if ((now - state.StableSinceUtc).TotalMilliseconds < settleMs)
                {
                    continue;
                }

                if (!CanOpenForRead(state.FilePath))
                {
                    state.StableSinceUtc = now;
                    continue;
                }

                _candidates.Remove(key);
                var sig = $"{state.FilePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}";
                if (_emittedSignatures.Add(sig))
                {
                    ready.Add(new FileReadyEventArgs(state.FilePath, state.Folder));
                }
            }
        }

        foreach (var ev in ready)
        {
            try
            {
                FileReady?.Invoke(this, ev);
            }
            catch
            {
                // Keep monitor alive if subscriber throws
            }
        }
    }

    private static bool CanOpenForRead(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DisposeWatchersUnlocked()
    {
        foreach (var (watcher, _) in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch { }
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Dispose();
        lock (_lock)
        {
            DisposeWatchersUnlocked();
            _candidates.Clear();
        }
    }
}
