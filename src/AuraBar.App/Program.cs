using AuraBar.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AuraBar.App;

/// <summary>
/// Custom entry point (the XAML-generated one is disabled) so that a second launch can hand over
/// to the running instance — which opens its panel — and exit before any UI is created.
/// </summary>
public static class Program
{
    /// <summary>Held for the lifetime of the process; <c>null</c> only before <c>Main</c> runs.</summary>
    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    private static int Main()
    {
        Instance = SingleInstance.TryAcquire("AuraBar");
        if (Instance is null)
            return 0; // already running; it has been told to show itself

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(static _ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });

        Instance.Dispose();
        return 0;
    }
}
