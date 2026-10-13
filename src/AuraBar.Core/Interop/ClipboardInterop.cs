using System.Diagnostics;

namespace AuraBar.Core.Interop;

/// <summary>The Win32 side of the clipboard history: being told about copies, and pasting.</summary>
public static unsafe class ClipboardInterop
{
    /// <summary>
    /// Clipboard formats that mean "do not record this": password managers and Windows itself put
    /// them beside sensitive content. See Microsoft's "Clipboard formats → cloud clipboard and
    /// clipboard history formats".
    /// </summary>
    public static IReadOnlyList<string> PrivacyFormats { get; } =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
    ];

    /// <summary>The format whose value 0 means "keep this out of clipboard history".</summary>
    public const string CanIncludeInHistoryFormat = "CanIncludeInClipboardHistory";

    /// <summary>
    /// Has Windows call <paramref name="copied"/> (on the window's thread) every time the clipboard
    /// changes — an event, not polling. Dispose the result to stop listening.
    /// </summary>
    public static IDisposable Listen(nint hwnd, Action copied)
    {
        var subclass = new WindowSubclass(hwnd, (message, _, _) =>
        {
            if (message == NativeMethods.WM_CLIPBOARDUPDATE)
                copied();
            return false;
        });
        NativeMethods.AddClipboardFormatListener(hwnd);
        return new Listener(hwnd, subclass);
    }

    /// <summary>
    /// Process name ("chrome") of the app that put the current content on the clipboard, or an empty
    /// string when Windows does not know (many apps do not register as owner).
    /// </summary>
    public static string OwnerProcessName()
    {
        try
        {
            var owner = NativeMethods.GetClipboardOwner();
            if (owner == 0 || NativeMethods.GetWindowThreadProcessId(owner, out var processId) == 0 || processId == 0)
                return "";
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    /// <summary>Whether the clipboard currently carries one of the "do not record" formats.</summary>
    public static bool HasPrivacyFormat()
    {
        foreach (var name in PrivacyFormats)
        {
            var format = NativeMethods.RegisterClipboardFormat(name);
            if (format != 0 && NativeMethods.IsClipboardFormatAvailable(format))
                return true;
        }

        return false;
    }

    /// <summary>Types Ctrl+V into whichever window has the keyboard.</summary>
    public static void SendPaste()
    {
        const ushort Control = 0x11;
        const ushort V = 0x56;
        var inputs = stackalloc NativeMethods.INPUT[4];
        inputs[0] = Key(Control, up: false);
        inputs[1] = Key(V, up: false);
        inputs[2] = Key(V, up: true);
        inputs[3] = Key(Control, up: true);
        NativeMethods.SendInput(4, inputs, sizeof(NativeMethods.INPUT));

        static NativeMethods.INPUT Key(ushort key, bool up) => new()
        {
            type = NativeMethods.INPUT_KEYBOARD,
            wVk = key,
            dwFlags = up ? NativeMethods.KEYEVENTF_KEYUP : 0,
        };
    }

    private sealed class Listener(nint hwnd, WindowSubclass subclass) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            NativeMethods.RemoveClipboardFormatListener(hwnd);
            subclass.Dispose();
        }
    }
}
