using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DOpusWhisper.Core.Models;

namespace DOpusWhisper.App.Services;

public sealed class ListerDockingService : IDisposable
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private readonly Window _window;
    private readonly DispatcherTimer _timer;
    private IntPtr _targetListerHwnd = IntPtr.Zero;
    private ListerBounds? _initialBounds;
    private bool _isDocked = true;
    private double _dockedWidthDip = 440;
    private bool _dockInsideWhenRoom;
    private bool _wasHiddenByMinimize;

    public bool IsDocked => _isDocked;
    public ListerBounds? LastKnownListerBounds => _initialBounds;

    public ListerDockingService(Window window)
    {
        _window = window;
        _timer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _timer.Tick += (_, _) => TrackListerTick();
    }

    public void Configure(double dockedWidthDip, bool dockInsideWhenRoom, ListerBounds? hintBounds = null)
    {
        _dockedWidthDip = Math.Clamp(dockedWidthDip, 320, 900);
        _dockInsideWhenRoom = dockInsideWhenRoom;

        if (hintBounds is not null)
        {
            _initialBounds = hintBounds;
            var resolved = ResolveTargetLister(hintBounds);
            if (resolved != IntPtr.Zero)
            {
                _targetListerHwnd = resolved;
            }
        }
        else if (_targetListerHwnd == IntPtr.Zero || !IsWindow(_targetListerHwnd))
        {
            _targetListerHwnd = FindBestListerWindow();
        }
    }

    public void SetDockedMode(bool docked)
    {
        _isDocked = docked;
        if (docked)
        {
            if (_targetListerHwnd == IntPtr.Zero || !IsWindow(_targetListerHwnd))
            {
                _targetListerHwnd = ResolveTargetLister(_initialBounds);
            }
            _timer.Start();
            TrackListerTick();
        }
        else
        {
            _timer.Stop();
            var hwnd = new WindowInteropHelper(_window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | 0x0001 | 0x0002); // SWP_NOSIZE|SWP_NOMOVE
            }
            if (_wasHiddenByMinimize)
            {
                _wasHiddenByMinimize = false;
                _window.Show();
            }
        }
    }

    public void Start()
    {
        if (_isDocked)
        {
            _timer.Start();
            TrackListerTick();
        }
    }

    public void Stop() => _timer.Stop();

    private void TrackListerTick()
    {
        if (!_isDocked) return;

        var selfHwnd = new WindowInteropHelper(_window).Handle;
        if (selfHwnd == IntPtr.Zero) return;

        if (_targetListerHwnd == IntPtr.Zero || !IsWindow(_targetListerHwnd))
        {
            _targetListerHwnd = FindBestListerWindow();
            if (_targetListerHwnd == IntPtr.Zero)
            {
                return;
            }
        }

        // Mirror minimize/hide state of the target DOpus Lister
        if (IsIconic(_targetListerHwnd) || !IsWindowVisible(_targetListerHwnd))
        {
            if (_window.IsVisible)
            {
                _wasHiddenByMinimize = true;
                _window.Hide();
            }
            return;
        }
        else if (_wasHiddenByMinimize)
        {
            _wasHiddenByMinimize = false;
            _window.Show();
        }

        if (!TryGetVisibleWindowRect(_targetListerHwnd, out var listerRect))
        {
            return;
        }

        var dpi = GetDpiForWindow(selfHwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var desiredPxWidth = (int)Math.Round(_dockedWidthDip * scale);

        var monitor = MonitorFromWindow(_targetListerHwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref mi);
        var work = mi.rcWork;

        var isMaximized = IsZoomed(_targetListerHwnd);
        var roomOnRight = work.Right - listerRect.Right;

        int targetX;
        int targetY;
        int targetW = desiredPxWidth;
        int targetH;

        if (!isMaximized && !_dockInsideWhenRoom && roomOnRight >= Math.Min(desiredPxWidth, (int)(320 * scale)))
        {
            // Snap cleanly alongside the right edge of the windowed Lister
            targetX = listerRect.Right;
            targetW = Math.Min(desiredPxWidth, work.Right - listerRect.Right);
            targetY = Math.Max(work.Top, listerRect.Top);
            targetH = Math.Max(300, Math.Min(listerRect.Bottom, work.Bottom) - targetY);
        }
        else
        {
            // Overlay flush inside the right side of a maximized or edge-adjacent Lister (where Viewer/Meta pane sits)
            var topOffsetPx = (int)Math.Round(34 * scale); // leave Lister window title bar unobstructed
            var bottomTrimPx = (int)Math.Round(4 * scale);
            targetX = Math.Max(work.Left, Math.Min(listerRect.Right, work.Right) - targetW);
            targetY = Math.Max(work.Top, listerRect.Top + topOffsetPx);
            targetH = Math.Max(300, Math.Min(listerRect.Bottom, work.Bottom) - targetY - bottomTrimPx);
        }

        var fg = GetForegroundWindow();
        var shouldFloatAboveLister = fg == _targetListerHwnd || fg == selfHwnd;
        var zOrder = shouldFloatAboveLister ? HWND_TOPMOST : HWND_NOTOPMOST;

        // Keep synced cleanly without stealing keyboard focus
        SetWindowPos(selfHwnd, zOrder, targetX, targetY, targetW, targetH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private static IntPtr ResolveTargetLister(ListerBounds? hint)
    {
        if (hint is not null && hint.Hwnd != 0)
        {
            var h = new IntPtr(hint.Hwnd);
            if (IsWindow(h)) return h;
        }

        var candidates = EnumerateListers();
        if (candidates.Count == 0) return IntPtr.Zero;

        if (hint is not null && !string.IsNullOrWhiteSpace(hint.Title))
        {
            var exact = candidates.FirstOrDefault(c =>
                string.Equals(c.Title, hint.Title, StringComparison.OrdinalIgnoreCase));
            if (exact.Hwnd != IntPtr.Zero) return exact.Hwnd;
        }

        if (hint is not null && hint.Right > hint.Left)
        {
            var byRect = candidates.OrderBy(c =>
                Math.Abs(c.Rect.Left - hint.Left) + Math.Abs(c.Rect.Top - hint.Top) +
                Math.Abs(c.Rect.Right - hint.Right) + Math.Abs(c.Rect.Bottom - hint.Bottom)).First();
            return byRect.Hwnd;
        }

        var fg = GetForegroundWindow();
        var fgMatch = candidates.FirstOrDefault(c => c.Hwnd == fg);
        return fgMatch.Hwnd != IntPtr.Zero ? fgMatch.Hwnd : candidates[0].Hwnd;
    }

    private static IntPtr FindBestListerWindow()
    {
        var candidates = EnumerateListers();
        if (candidates.Count == 0) return IntPtr.Zero;
        var fg = GetForegroundWindow();
        var fgMatch = candidates.FirstOrDefault(c => c.Hwnd == fg);
        return fgMatch.Hwnd != IntPtr.Zero ? fgMatch.Hwnd : candidates[0].Hwnd;
    }

    private static List<(IntPtr Hwnd, string Title, RECT Rect)> EnumerateListers()
    {
        var list = new List<(IntPtr, string, RECT)>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var cls = new StringBuilder(64);
            GetClassName(hwnd, cls, cls.Capacity);
            if (string.Equals(cls.ToString(), "dopus.lister", StringComparison.OrdinalIgnoreCase))
            {
                var title = new StringBuilder(512);
                GetWindowText(hwnd, title, title.Capacity);
                TryGetVisibleWindowRect(hwnd, out var rect);
                list.Add((hwnd, title.ToString(), rect));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static bool TryGetVisibleWindowRect(IntPtr hwnd, out RECT rect)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0)
        {
            return true;
        }
        return GetWindowRect(hwnd, out rect);
    }

    public void Dispose() => Stop();
}
