using System.ComponentModel;
using System.Diagnostics;

namespace AuraBar.Core.Services;

/// <summary>
/// Ends processes for the System tab's "End task". This class only executes — the tab asks the
/// user to confirm first — and it refuses the processes Windows cannot run without.
/// </summary>
public static class ProcessTerminator
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe",
        "dwm.exe", "fontdrvhost.exe", "svchost.exe",
    };

    /// <summary>
    /// Whether "End task" may be offered for the app with image name <paramref name="name"/>.
    /// False for Windows' critical processes and for AuraBar itself.
    /// </summary>
    public static bool CanEnd(string name, IReadOnlyCollection<int> pids)
    {
        if (string.IsNullOrWhiteSpace(name) || Protected.Contains(name))
            return false;
        return !pids.Contains(Environment.ProcessId) && !pids.Any(pid => pid is 0 or 4);
    }

    /// <summary>
    /// Ends each process in <paramref name="pids"/> (not their child processes) if it still has
    /// the image name <paramref name="name"/>. Returns how many were ended; processes that have
    /// already exited or that Windows protects are skipped.
    /// </summary>
    public static int End(string name, IReadOnlyCollection<int> pids)
    {
        if (!CanEnd(name, pids))
            return 0;

        var expected = Path.GetFileNameWithoutExtension(name);
        var ended = 0;
        foreach (var pid in pids)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                // The id may have been reused by an unrelated program since the list was drawn.
                if (!process.ProcessName.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    continue;
                process.Kill(entireProcessTree: false);
                ended++;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // Already gone, or access denied (elevated / protected process).
            }
        }

        return ended;
    }
}
