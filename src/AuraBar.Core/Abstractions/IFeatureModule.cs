namespace AuraBar.Core.Abstractions;

/// <summary>
/// Contract every tab implements. The panel activates exactly one module at a time and
/// deactivates it whenever the tab or the whole panel is hidden — this is what keeps the
/// app idle while it is not visible (see docs/04-PERFORMANCE-BUDGET.md).
/// </summary>
public interface IFeatureModule
{
    /// <summary>Stable identifier persisted in settings, e.g. "folders" or "chat".</summary>
    string Id { get; }

    /// <summary>Title shown in the panel header.</summary>
    string Title { get; }

    /// <summary>Name of the tab's icon in the app's icon set, e.g. "folder".</summary>
    string Glyph { get; }

    /// <summary>Page type, created lazily the first time the tab is opened.</summary>
    Type PageType { get; }

    /// <summary>The tab became visible: start timers and subscriptions.</summary>
    void OnActivated();

    /// <summary>The tab or the panel was hidden: stop everything.</summary>
    void OnDeactivated();
}
