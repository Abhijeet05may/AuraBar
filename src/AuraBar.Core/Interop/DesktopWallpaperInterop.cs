using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AuraBar.Core.Interop;

/// <summary>
/// The shell's <c>IDesktopWallpaper</c> (Windows 8+): per-monitor wallpapers and fit mode. Only
/// the members AuraBar calls have real signatures; the rest keep the vtable order.
/// </summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
internal partial interface IDesktopWallpaper
{
    /// <summary>A <c>null</c> monitor id means every monitor.</summary>
    void SetWallpaper(string? monitorId, string wallpaper);

    /// <summary>A <c>null</c> monitor id returns the shared wallpaper, or an empty string when monitors differ.</summary>
    string GetWallpaper(string? monitorId);

    string GetMonitorDevicePathAt(uint monitorIndex);

    uint GetMonitorDevicePathCount();

    void GetMonitorRect(string monitorId, out NativeMethods.RECT displayRect);

    void SetBackgroundColor(uint color);

    uint GetBackgroundColor();

    void SetPosition(int position);

    int GetPosition();

    void SetSlideshow(nint items);

    nint GetSlideshow();

    void SetSlideshowOptions(int options, uint slideshowTick);

    void GetSlideshowOptions(out int options, out uint slideshowTick);

    void AdvanceSlideshow(string? monitorId, int direction);

    int GetStatus();

    void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
}

/// <summary>Creates the desktop wallpaper COM object.</summary>
internal static unsafe class DesktopWallpaperInterop
{
    private const uint CLSCTX_ALL = 0x17;
    private static readonly Guid DesktopWallpaperClass = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");

    /// <summary>Runs <paramref name="use"/> with a fresh <c>IDesktopWallpaper</c> and releases it afterwards.</summary>
    public static T With<T>(Func<IDesktopWallpaper, T> use)
    {
        Marshal.ThrowExceptionForHR(NativeMethods.CoCreateInstance(
            in DesktopWallpaperClass, 0, CLSCTX_ALL, typeof(IDesktopWallpaper).GUID, out var pointer));
        IDesktopWallpaper? wallpaper = null;
        try
        {
            wallpaper = ComInterfaceMarshaller<IDesktopWallpaper>.ConvertToManaged((void*)pointer)!;
            return use(wallpaper);
        }
        finally
        {
            ((object?)wallpaper as ComObject)?.FinalRelease();
            Marshal.Release(pointer);
        }
    }
}
