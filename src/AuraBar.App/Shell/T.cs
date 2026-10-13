using AuraBar.Core.Services;
using Microsoft.UI.Xaml.Markup;

namespace AuraBar.App.Shell;

/// <summary>
/// Markup's way to a translated text: <c>Text="{l:T K=StartWithWindows}"</c>. <see cref="K"/> is
/// the id of a line in <c>Assets/Lang/en.txt</c>. The text is read when the element is created,
/// so a change of language shows on pages created afterwards (the app restarts for it).
/// </summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class T : MarkupExtension
{
    /// <summary>Id of the text.</summary>
    public string K { get; set; } = "";

    protected override object ProvideValue() => Loc.Id(K);
}
