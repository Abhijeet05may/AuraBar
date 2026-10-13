namespace AuraBar.Core.Interop;

/// <summary>
/// Screen brightness of the primary display: the built-in panel of a laptop (the system's
/// <c>\\.\LCD</c> device) or, for an external monitor, DDC/CI. Every call talks to hardware and can
/// take tens of milliseconds — call from a worker thread, and only when the user asks.
/// </summary>
public sealed unsafe class BrightnessInterop : IDisposable
{
    private nint _panel = NativeMethods.INVALID_HANDLE_VALUE; // built-in panel
    private nint _monitor;                                    // external monitor (DDC/CI)
    private uint _minimum;
    private uint _maximum = 100;

    private BrightnessInterop()
    {
    }

    /// <summary>Opens the primary display's brightness control, or returns <c>null</c> when it has none.</summary>
    public static BrightnessInterop? Open()
    {
        var control = new BrightnessInterop();

        control._panel = NativeMethods.CreateFile(
            @"\\.\LCD", NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ_WRITE, 0, NativeMethods.OPEN_EXISTING, 0, 0);
        if (control._panel != NativeMethods.INVALID_HANDLE_VALUE && control.Get() is not null)
            return control;
        control.ClosePanel();

        var screen = NativeMethods.MonitorFromPoint(default, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        if (NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(screen, out var count) && count > 0)
        {
            var monitors = stackalloc NativeMethods.PHYSICAL_MONITOR[(int)count];
            if (NativeMethods.GetPhysicalMonitorsFromHMONITOR(screen, count, monitors))
            {
                // Keep the first one; give the others back.
                control._monitor = monitors[0].hPhysicalMonitor;
                for (var i = 1; i < count; i++)
                    NativeMethods.DestroyPhysicalMonitor(monitors[i].hPhysicalMonitor);
                if (control.Get() is not null)
                    return control;
            }
        }

        control.Dispose();
        return null;
    }

    /// <summary>Current brightness from 0 to 1, or <c>null</c> if the display did not answer.</summary>
    public double? Get()
    {
        if (_panel != NativeMethods.INVALID_HANDLE_VALUE)
        {
            NativeMethods.DISPLAY_BRIGHTNESS state;
            return NativeMethods.DeviceIoControl(
                    _panel, NativeMethods.IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, null, 0,
                    &state, (uint)sizeof(NativeMethods.DISPLAY_BRIGHTNESS), out _, 0)
                ? Math.Clamp(state.ucACBrightness / 100.0, 0, 1)
                : null;
        }

        if (_monitor != 0 && NativeMethods.GetMonitorBrightness(_monitor, out var minimum, out var current, out var maximum) && maximum > minimum)
        {
            (_minimum, _maximum) = (minimum, maximum);
            return Math.Clamp((current - (double)minimum) / (maximum - minimum), 0, 1);
        }

        return null;
    }

    /// <summary>Sets the brightness (0 to 1). Returns <c>false</c> if the display refused.</summary>
    public bool Set(double level)
    {
        level = Math.Clamp(level, 0, 1);
        if (_panel != NativeMethods.INVALID_HANDLE_VALUE)
        {
            var percent = (byte)Math.Round(level * 100);
            var state = new NativeMethods.DISPLAY_BRIGHTNESS { ucDisplayPolicy = 3, ucACBrightness = percent, ucDCBrightness = percent };
            return NativeMethods.DeviceIoControl(
                _panel, NativeMethods.IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS,
                &state, (uint)sizeof(NativeMethods.DISPLAY_BRIGHTNESS), null, 0, out _, 0);
        }

        return _monitor != 0
            && NativeMethods.SetMonitorBrightness(_monitor, _minimum + (uint)Math.Round(level * (_maximum - _minimum)));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ClosePanel();
        if (_monitor != 0)
        {
            NativeMethods.DestroyPhysicalMonitor(_monitor);
            _monitor = 0;
        }
    }

    private void ClosePanel()
    {
        if (_panel == NativeMethods.INVALID_HANDLE_VALUE)
            return;
        NativeMethods.CloseHandle(_panel);
        _panel = NativeMethods.INVALID_HANDLE_VALUE;
    }
}
