using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AuraBar.Core.Interop;

namespace AuraBar.Core.Services;

/// <summary>
/// Tells when a fullscreen app, game or presentation takes over the screen, so the pill can get
/// out of the way. Re-evaluated only when the foreground window changes (a WinEvent hook) — no
/// polling. Start and dispose on a thread with a message loop; events arrive on that thread.
/// </summary>
public sealed unsafe class FullscreenWatcher : IDisposable
{
    // WinEvent callbacks carry no user data, so the single live watcher is reachable statically.
    private static FullscreenWatcher? s_active;

    private nint _hook;

    /// <summary>Raised when <see cref="IsFullscreenActive"/> changes.</summary>
    public event EventHandler<bool>? Changed;

    /// <summary>Whether something fullscreen currently owns the screen.</summary>
    public bool IsFullscreenActive { get; private set; }

    /// <summary>Begins watching foreground changes.</summary>
    public void Start()
    {
        if (_hook != 0)
            return;
        s_active = this;
        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            0,
            &OnWinEvent,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        Refresh();
    }

    /// <summary>Queries the current state and raises <see cref="Changed"/> if it differs.</summary>
    public void Refresh()
    {
        var active = NativeMethods.SHQueryUserNotificationState(out var state) == 0
            && state is NativeMethods.QUNS_BUSY
                or NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN
                or NativeMethods.QUNS_PRESENTATION_MODE;
        if (active == IsFullscreenActive)
            return;
        IsFullscreenActive = active;
        Changed?.Invoke(this, active);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_hook == 0)
            return;
        NativeMethods.UnhookWinEvent(_hook);
        _hook = 0;
        if (ReferenceEquals(s_active, this))
            s_active = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWinEvent(nint hook, uint eventId, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            s_active?.Refresh();
        }
        catch
        {
            // An exception must never unwind into the native event dispatcher.
        }
    }
}
