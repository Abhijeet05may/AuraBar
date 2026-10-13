using AuraBar.App.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace AuraBar.App.Controls;

/// <summary>The fixed colours of the launcher's letter squares (<c>AppIcon.*</c> tokens).</summary>
public static class AppIconBrush
{
    /// <summary>The brush for colour slot <paramref name="index"/> (for <c>x:Bind</c>).</summary>
    public static Brush For(int index) =>
        (Brush)Application.Current.Resources[$"AppIcon.{Math.Clamp(index, 0, Tokens.Count("AppIcon.Count") - 1)}Brush"];
}
