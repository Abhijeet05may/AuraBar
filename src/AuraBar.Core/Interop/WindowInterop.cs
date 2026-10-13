namespace AuraBar.Core.Interop;

/// <summary>Window-level Win32 helpers used by the shell windows.</summary>
public static unsafe class WindowInterop
{
    /// <summary>Message sent when the display resolution or arrangement changes.</summary>
    public const uint WM_DISPLAYCHANGE = NativeMethods.WM_DISPLAYCHANGE;

    /// <summary>Message sent when a system setting (e.g. the work area) changes.</summary>
    public const uint WM_SETTINGCHANGE = NativeMethods.WM_SETTINGCHANGE;

    /// <summary>Message sent when the window's DPI changes.</summary>
    public const uint WM_DPICHANGED = NativeMethods.WM_DPICHANGED;

    /// <summary><c>true</c> on Windows 11, where DWM rounds window corners itself.</summary>
    public static bool SupportsDwmCorners { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>
    /// Keeps the window out of Alt+Tab and the taskbar; with <paramref name="noActivate"/> it also
    /// never takes focus when clicked.
    /// </summary>
    public static void MakeToolWindow(nint hwnd, bool noActivate)
    {
        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        style = (style | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        if (noActivate)
            style |= NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, style);
    }

    /// <summary>
    /// Removes the window's non-client frame so its content covers the whole window. A
    /// "borderless" presenter still keeps a thin dialog frame (visible as a pale edge on
    /// Windows 10); answering <c>WM_NCCALCSIZE</c> ourselves leaves no room for it.
    /// Keep the returned object alive for the lifetime of the window and dispose it on close.
    /// </summary>
    public static IDisposable RemoveFrame(nint hwnd)
    {
        var subclass = new WindowSubclass(hwnd, static (message, wParam, _) =>
            message == NativeMethods.WM_NCCALCSIZE && wParam != 0);

        // Make Windows ask for the frame size again, now that we answer.
        NativeMethods.SetWindowPos(
            hwnd, 0, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER
            | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        return subclass;
    }

    /// <summary>
    /// Rounds the window to <paramref name="radius"/> physical pixels. With
    /// <paramref name="preferDwm"/> on Windows 11 the system does it (anti-aliased, with shadow);
    /// otherwise the window is clipped to a rounded region.
    /// </summary>
    public static void RoundCorners(nint hwnd, int width, int height, int radius, bool preferDwm)
    {
        if (preferDwm && SupportsDwmCorners)
        {
            var preference = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(
                hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, &preference, sizeof(int));
            return;
        }

        // The region's right/bottom edges are exclusive, hence the +1.
        var region = NativeMethods.CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        // On success the system owns the region; only a rejected one is ours to free.
        if (region != 0 && NativeMethods.SetWindowRgn(hwnd, region, bRedraw: true) == 0)
            NativeMethods.DeleteObject(region);
    }

    /// <summary>
    /// Makes the window's background fully see-through (per-pixel alpha), so content with soft,
    /// anti-aliased edges can float over the desktop. The app must also give the window a
    /// transparent system backdrop. Keep the returned object alive and dispose it on close.
    /// </summary>
    public static IDisposable MakeTransparent(nint hwnd)
    {
        // Asking DWM for "blur behind" with an empty region is the long-standing way to get an
        // alpha-composited top-level window without WS_EX_LAYERED.
        NativeMethods.DwmExtendFrameIntoClientArea(hwnd, new NativeMethods.MARGINS());
        var empty = NativeMethods.CreateRectRgn(-2, -2, -1, -1);
        NativeMethods.DwmEnableBlurBehindWindow(hwnd, new NativeMethods.DWM_BLURBEHIND
        {
            dwFlags = NativeMethods.DWM_BB_ENABLE | NativeMethods.DWM_BB_BLURREGION,
            fEnable = 1,
            hRgnBlur = empty,
        });
        NativeMethods.DeleteObject(empty);

        // Erase to black with zero alpha instead of the class brush, or the window flashes opaque.
        return new WindowSubclass(hwnd, (message, wParam, _) =>
        {
            if (message != NativeMethods.WM_ERASEBKGND)
                return false;
            if (NativeMethods.GetClientRect(hwnd, out var client))
                NativeMethods.FillRect(wParam, in client, NativeMethods.GetStockObject(NativeMethods.BLACK_BRUSH));
            return true;
        });
    }

    /// <summary>
    /// Limits the window — what is drawn and what receives clicks — to a polygon given in
    /// physical pixels relative to the window. Everything outside belongs to whatever is behind.
    /// </summary>
    public static void SetShape(nint hwnd, ReadOnlySpan<(int X, int Y)> polygon)
    {
        if (polygon.Length < 3)
            return;

        var points = stackalloc NativeMethods.POINT[polygon.Length];
        for (var i = 0; i < polygon.Length; i++)
            points[i] = new NativeMethods.POINT { X = polygon[i].X, Y = polygon[i].Y };

        var region = NativeMethods.CreatePolygonRgn(points, polygon.Length, NativeMethods.WINDING);
        // On success the system owns the region; only a rejected one is ours to free.
        if (region != 0 && NativeMethods.SetWindowRgn(hwnd, region, bRedraw: true) == 0)
            NativeMethods.DeleteObject(region);
    }

    /// <summary>
    /// Makes sure the calling thread has a system (<c>Windows.System</c>) dispatcher queue, which
    /// system composition objects need. Does nothing when one exists.
    /// </summary>
    public static void EnsureSystemDispatcherQueue()
    {
        if (global::Windows.System.DispatcherQueue.GetForCurrentThread() is not null)
            return;
        var options = new NativeMethods.DispatcherQueueOptions
        {
            dwSize = sizeof(NativeMethods.DispatcherQueueOptions),
            threadType = 2,     // DQTYPE_THREAD_CURRENT
            apartmentType = 2,  // DQTAT_COM_STA
        };
        NativeMethods.CreateDispatcherQueueController(options, out _);
    }

    /// <summary>
    /// Switches whether a click activates the window. The shell is "no activate" while it is only
    /// a notch (it must never steal focus) and a normal window while its panel is open.
    /// </summary>
    public static void SetNoActivate(nint hwnd, bool noActivate)
    {
        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        style = noActivate ? style | NativeMethods.WS_EX_NOACTIVATE : style & ~NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, style);
    }

    /// <summary>The window the user is working in right now (0 when there is none).</summary>
    public static nint GetForeground() => NativeMethods.GetForegroundWindow();

    /// <summary>Brings the window to the foreground. Returns <c>false</c> if Windows refused.</summary>
    public static bool BringToForeground(nint hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    /// <summary>Cursor position in physical screen pixels.</summary>
    public static (int X, int Y) GetCursorPosition() =>
        NativeMethods.GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);

    /// <summary>Scale factor (1.0 = 100%) of the monitor containing the given screen point.</summary>
    public static double GetScaleForPoint(int x, int y)
    {
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0
            ? dpiX / 96.0
            : 1.0;
    }
}
