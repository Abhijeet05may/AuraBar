using AuraBar.Core.Interop;
using Microsoft.Win32;

namespace AuraBar.Core.Services;

/// <summary>
/// Windows' own light / dark mode (Settings → Personalisation → Colours), for the current user.
/// Changing it takes effect at once in Explorer, the taskbar and apps that follow the system.
/// </summary>
public sealed class WindowsThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsValue = "AppsUseLightTheme";
    private const string SystemValue = "SystemUsesLightTheme";

    /// <summary>Whether apps are in light mode. Windows' default is light.</summary>
    public bool IsLight
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(AppsValue) is not int value || value != 0;
        }
    }

    /// <summary>Switches both apps and the Windows shell (taskbar, Start) to light or dark.</summary>
    public void SetLight(bool light)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey, writable: true))
        {
            var value = light ? 1 : 0;
            key.SetValue(AppsValue, value, RegistryValueKind.DWord);
            key.SetValue(SystemValue, value, RegistryValueKind.DWord);
        }

        // Tell running programs to re-read the colour settings; do not wait on ones that hang.
        NativeMethods.SendMessageTimeout(
            NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, 0, "ImmersiveColorSet",
            NativeMethods.SMTO_ABORTIFHUNG, 100, out _);
    }
}
