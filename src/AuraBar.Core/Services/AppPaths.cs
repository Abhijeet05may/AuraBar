namespace AuraBar.Core.Services;

/// <summary>Well-known per-user locations under <c>%LOCALAPPDATA%\AuraBar</c>.</summary>
public static class AppPaths
{
    /// <summary>Root data directory.</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AuraBar");

    /// <summary>Directory holding <c>aurabar.log</c>.</summary>
    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    /// <summary>Directory holding saved chats.</summary>
    public static string ChatsDirectory { get; } = Path.Combine(DataDirectory, "chats");
}
