using System.Runtime.InteropServices;

namespace AuraBar.Core.Interop;

/// <summary>
/// Lists what Windows itself shows under "All apps": the virtual <c>shell:AppsFolder</c>, which
/// holds classic (Win32) and Store apps alike. Each entry has a display name and an id (its
/// AppUserModelID, or a path for a classic app) that <c>explorer.exe shell:AppsFolder\{id}</c> starts.
/// </summary>
public static unsafe class AppsFolderInterop
{
    private const uint SIGDN_NORMALDISPLAY = 0x00000000;
    private const uint SIGDN_PARENTRELATIVEPARSING = 0x80018001;

    // Documented interfaces, called through their vtables: IUnknown takes slots 0–2.
    private const int ShellItemBindToHandler = 3;
    private const int ShellItemGetDisplayName = 5;
    private const int EnumShellItemsNext = 3;

    private static readonly Guid ShellItemInterface = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid EnumItemsHandler = new("94f60519-2850-4924-aa5a-d15e84868039");   // BHID_EnumItems
    private static readonly Guid EnumShellItemsInterface = new("70629033-e363-4a28-a567-0db78006e6d7");

    /// <summary>
    /// Enumerates the apps folder. Takes a moment (hundreds of entries) and uses the shell's COM
    /// objects — call it from a dedicated STA thread, never from the UI thread.
    /// </summary>
    public static IReadOnlyList<(string Name, string Id)> Enumerate()
    {
        var apps = new List<(string, string)>();
        nint folder = 0, enumerator = 0;
        try
        {
            if (NativeMethods.SHCreateItemFromParsingName("shell:AppsFolder", 0, in ShellItemInterface, out folder) < 0 || folder == 0)
                return apps;

            var bindToHandler = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, Guid*, nint*, int>)(*(void***)folder)[ShellItemBindToHandler];
            var handler = EnumItemsHandler;
            var wanted = EnumShellItemsInterface;
            if (bindToHandler(folder, 0, &handler, &wanted, &enumerator) < 0 || enumerator == 0)
                return apps;

            var next = (delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)(*(void***)enumerator)[EnumShellItemsNext];
            while (true)
            {
                nint item = 0;
                uint fetched = 0;
                if (next(enumerator, 1, &item, &fetched) != 0 || fetched == 0 || item == 0)
                    break;

                try
                {
                    var name = DisplayName(item, SIGDN_NORMALDISPLAY);
                    var id = DisplayName(item, SIGDN_PARENTRELATIVEPARSING);
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                        apps.Add((name, id));
                }
                finally
                {
                    Marshal.Release(item);
                }
            }
        }
        finally
        {
            if (enumerator != 0)
                Marshal.Release(enumerator);
            if (folder != 0)
                Marshal.Release(folder);
        }

        return apps;
    }

    private static string? DisplayName(nint item, uint form)
    {
        var getDisplayName = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)item)[ShellItemGetDisplayName];
        nint text = 0;
        if (getDisplayName(item, form, &text) < 0 || text == 0)
            return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }
}
