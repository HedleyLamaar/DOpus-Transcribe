using System.Windows.Threading;
using NAudio.Wave;

namespace DOpusWhisper.App.Services;

public sealed class AudioPreviewPlayer : IDisposable
{
    private readonly DispatcherTimer _timer;
    private WaveOutEvent? _output;
    private WaveStream? _reader;
    private bool _isPaused;

    public string? CurrentFilePath { get; private set; }
    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;
    public bool IsPaused => _isPaused;
    public TimeSpan Position => _reader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

    public event EventHandler? StateChanged;

    public AudioPreviewPlayer()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void LoadAndPlay(string filePath, TimeSpan? startAt = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        if (string.Equals(CurrentFilePath, filePath, StringComparison.OrdinalIgnoreCase) && _reader is not null && _output is not null)
        {
            if (startAt.HasValue)
            {
                Seek(startAt.Value);
            }
            _output.Play();
            _isPaused = false;
            _timer.Start();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        Stop();
        try
        {
            _reader = WindowsAudioDecoder.OpenReader(filePath);
            if (startAt.HasValue && startAt.Value > TimeSpan.Zero && startAt.Value < _reader.TotalTime)
            {
                _reader.CurrentTime = startAt.Value;
            }

            _output = new WaveOutEvent();
            _output.Init(_reader);
            _output.PlaybackStopped += (_, _) =>
            {
                if (_output?.PlaybackState == PlaybackState.Stopped && !_isPaused)
                {
                    _timer.Stop();
                    StateChanged?.Invoke(this, EventArgs.Empty);
                }
            };

            CurrentFilePath = filePath;
            _isPaused = false;
            _output.Play();
            _timer.Start();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            Stop();
            throw;
        }
    }

    public void TogglePlayPause()
    {
        if (_output is null || _reader is null) return;
        if (_output.PlaybackState == PlaybackState.Playing)
        {
            _output.Pause();
            _isPaused = true;
            _timer.Stop();
        }
        else
        {
            if (_reader.CurrentTime >= _reader.TotalTime - TimeSpan.FromMilliseconds(200))
            {
                _reader.CurrentTime = TimeSpan.Zero;
            }
            _output.Play();
            _isPaused = false;
            _timer.Start();
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Seek(TimeSpan position)
    {
        if (_reader is null) return;
        var clamped = position < TimeSpan.Zero
            ? TimeSpan.Zero
            : position > _reader.TotalTime
                ? _reader.TotalTime
                : position;
        _reader.CurrentTime = clamped;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StopIfMatching(string filePath)
    {
        if (string.Equals(CurrentFilePath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            Stop();
        }
    }

    public void Stop()
    {
        _timer.Stop();
        _isPaused = false;
        CurrentFilePath = null;

        try { _output?.Stop(); } catch { }
        try { _output?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }

        _output = null;
        _reader = null;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => Stop();
}
