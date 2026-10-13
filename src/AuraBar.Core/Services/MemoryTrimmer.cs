using AuraBar.Core.Interop;

namespace AuraBar.Core.Services;

/// <summary>
/// Hands memory back to Windows after the panel has been hidden for a while
/// (docs/04-PERFORMANCE-BUDGET.md §2.3). Call once per hide — never in a loop.
/// </summary>
public static class MemoryTrimmer
{
    /// <summary>Runs one non-blocking gen-2 collection and empties the process working set.</summary>
    public static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
    }
}
