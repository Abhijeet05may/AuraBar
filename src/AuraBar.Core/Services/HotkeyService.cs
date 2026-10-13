using AuraBar.Core.Interop;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// Registers one system-wide hotkey on a host window and raises <see cref="Pressed"/> when it is
/// hit. Event-driven (<c>WM_HOTKEY</c>) — costs nothing while idle. Use from the window's thread.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0xA0BA;

    private nint _hwnd;
    private WindowSubclass? _subclass;
    private bool _registered;

    /// <summary>Raised on the window's thread when the hotkey is pressed.</summary>
    public event EventHandler? Pressed;

    /// <summary>The gesture currently registered, if any.</summary>
    public HotkeyGesture? Current { get; private set; }

    /// <summary>Binds the service to the window that will receive <c>WM_HOTKEY</c>.</summary>
    public void Attach(nint hwnd)
    {
        if (_subclass is not null)
            throw new InvalidOperationException("HotkeyService is already attached.");
        _hwnd = hwnd;
        _subclass = new WindowSubclass(hwnd, OnMessage);
    }

    /// <summary>
    /// Replaces the registered hotkey. Returns <c>false</c> — leaving the previous hotkey in place —
    /// when another application already owns <paramref name="gesture"/>.
    /// </summary>
    public bool TryRegister(HotkeyGesture gesture)
    {
        if (_subclass is null)
            throw new InvalidOperationException("Call Attach before registering a hotkey.");
        if (_registered && Current == gesture)
            return true;

        var previous = Current;
        Unregister();
        if (Register(gesture))
            return true;

        if (previous is { } old)
            Register(old);
        return false;
    }

    /// <summary>Removes the hotkey.</summary>
    public void Unregister()
    {
        if (_registered)
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        _registered = false;
        Current = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Unregister();
        _subclass?.Dispose();
        _subclass = null;
    }

    private bool Register(HotkeyGesture gesture)
    {
        _registered = NativeMethods.RegisterHotKey(
            _hwnd, HotkeyId, (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey);
        Current = _registered ? gesture : null;
        return _registered;
    }

    private bool OnMessage(uint message, nint wParam, nint lParam)
    {
        if (message != NativeMethods.WM_HOTKEY || wParam != HotkeyId)
            return false;
        Pressed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
