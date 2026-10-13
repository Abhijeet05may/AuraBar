using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AuraBar.App.Shell;

/// <summary>
/// What a tab may ask of the panel it lives in: close it, show a short message, or open a system
/// dialog. A dialog takes focus away from the panel, which would normally close it — so the
/// panel's auto-hide is suspended while one is open.
/// </summary>
internal sealed class PanelHost
{
    private ShellWindow? _shell;

    /// <summary>Connects the service to the shell window once it exists.</summary>
    public void Attach(ShellWindow shell) => _shell = shell;

    /// <summary>Closes the panel.</summary>
    public void Hide() => _shell?.HidePanel(byDeactivation: false);

    /// <summary>Switches the panel to another tab by its id ("chat", "folders"…).</summary>
    public void ShowTab(string id) => _shell?.ShowTab(id);

    /// <summary>True while the panel is open (false while only the notch shows).</summary>
    public bool IsPanelOpen => _shell is { IsOpen: true };

    /// <summary>Switches the panel to the Settings page.</summary>
    public void ShowSettings() => _shell?.ShowSettings();

    /// <summary>Shows a short message at the bottom of the panel for a few seconds.</summary>
    public void Toast(string message) => _shell?.ShowToast(message);

    /// <summary>Lets the user choose a folder. Returns <c>null</c> when cancelled.</summary>
    public async Task<string?> PickFolderAsync()
    {
        if (_shell is null)
            return null;

        using (_shell.SuspendAutoHide())
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _shell.Hwnd);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
    }
}
