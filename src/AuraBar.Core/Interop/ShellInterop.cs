using System.Runtime.InteropServices;

namespace AuraBar.Core.Interop;

/// <summary>Shell helpers that have no managed equivalent.</summary>
public static class ShellInterop
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The user's Downloads folder, or <c>null</c> if Windows cannot resolve it.</summary>
    public static string? GetDownloadsPath()
    {
        if (NativeMethods.SHGetKnownFolderPath(in DownloadsFolderId, 0, 0, out var buffer) != 0)
            return null;
        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }
    }
}
