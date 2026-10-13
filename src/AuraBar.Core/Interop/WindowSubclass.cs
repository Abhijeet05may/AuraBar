using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AuraBar.Core.Interop;

/// <summary>Handles one window message; returns <c>true</c> to swallow it.</summary>
public delegate bool WindowMessageHandler(uint message, nint wParam, nint lParam);

/// <summary>
/// Listens to the messages of an existing window (<c>SetWindowSubclass</c>) without owning its
/// window procedure. Attach and dispose on the thread that owns the window.
/// </summary>
public sealed unsafe class WindowSubclass : IDisposable
{
    private static nuint s_nextId = 1;

    private readonly nint _hwnd;
    private readonly nuint _id;
    private readonly WindowMessageHandler _handler;
    private GCHandle _self;

    /// <summary>Starts forwarding the messages of <paramref name="hwnd"/> to <paramref name="handler"/>.</summary>
    public WindowSubclass(nint hwnd, WindowMessageHandler handler)
    {
        _hwnd = hwnd;
        _handler = handler;
        _id = s_nextId++;
        _self = GCHandle.Alloc(this);
        if (!NativeMethods.SetWindowSubclass(hwnd, &SubclassProc, _id, (nuint)(nint)GCHandle.ToIntPtr(_self)))
        {
            _self.Free();
            throw new InvalidOperationException("SetWindowSubclass failed.");
        }
    }

    /// <summary>Stops listening.</summary>
    public void Dispose()
    {
        if (!_self.IsAllocated)
            return;
        NativeMethods.RemoveWindowSubclass(_hwnd, &SubclassProc, _id);
        _self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint refData)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)refData).Target is WindowSubclass self
                && self._handler(message, wParam, lParam))
            {
                return 0;
            }
        }
        catch
        {
            // An exception must never unwind into the native window procedure.
        }

        return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
    }
}
