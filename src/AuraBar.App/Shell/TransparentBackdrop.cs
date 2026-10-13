using AuraBar.Core.Interop;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace AuraBar.App.Shell;

/// <summary>
/// A backdrop that shows nothing at all, so the window is see-through wherever its content is.
/// Used by the notch, which draws only its own drop shape. The window itself must also be made
/// transparent (<see cref="WindowInterop.MakeTransparent"/>).
/// </summary>
internal sealed partial class TransparentBackdrop : SystemBackdrop
{
    // Backdrops are drawn by the system compositor, not by XAML's own.
    private global::Windows.UI.Composition.Compositor? _compositor;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        WindowInterop.EnsureSystemDispatcherQueue();
        _compositor ??= new global::Windows.UI.Composition.Compositor();
        connectedTarget.SystemBackdrop = _compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        disconnectedTarget.SystemBackdrop = null;
    }

    /// <summary>Nothing depends on the theme or on focus; the base implementation throws for a target that never asked for the default configuration.</summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
    }
}
