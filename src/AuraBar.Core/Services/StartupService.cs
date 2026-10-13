using Microsoft.Win32;

namespace AuraBar.Core.Services;

/// <summary>
/// "Start with Windows" for the unpackaged app: a per-user value under the <c>Run</c> registry key
/// that launches AuraBar with <c>--background</c> (tray + pill only).
/// </summary>
public sealed class StartupService
{
    /// <summary>Argument passed on auto-start so the panel stays closed.</summary>
    public const string BackgroundArgument = "--background";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AuraBar";

    private readonly string _executablePath;

    /// <summary>Creates the service for <paramref name="executablePath"/> (default: this process).</summary>
    public StartupService(string? executablePath = null)
    {
        _executablePath = executablePath ?? Environment.ProcessPath ?? "";
    }

    private string Command => $"\"{_executablePath}\" {BackgroundArgument}";

    /// <summary>Whether Windows will start this executable at sign-in.</summary>
    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value
                && value.Equals(Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Re-points the auto-start entry at this executable when the one it names no longer exists —
    /// the app was moved, or a portable copy was replaced by an installed one. An entry that points
    /// at another copy that is still there is left alone. Returns <c>true</c> when it was repaired.
    /// </summary>
    public bool RepairIfStale()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ValueName) is not string command || TargetOf(command) is not { } target)
            return false;
        if (target.Equals(_executablePath, StringComparison.OrdinalIgnoreCase) || File.Exists(target))
            return false;

        SetEnabled(true);
        return true;
    }

    /// <summary>The executable a Run command starts: <c>"C:\Apps\AuraBar.exe" --background</c> → <c>C:\Apps\AuraBar.exe</c>.</summary>
    public static string? TargetOf(string command)
    {
        command = command.Trim();
        if (command.Length == 0)
            return null;
        if (command[0] == '"')
        {
            var close = command.IndexOf('"', 1);
            return close > 1 ? command[1..close] : null;
        }

        var space = command.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? command : command[..space];
    }

    /// <summary>Adds or removes the auto-start entry.</summary>
    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
