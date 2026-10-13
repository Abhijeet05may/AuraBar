using System.Security.Cryptography;
using System.Text;

namespace AuraBar.Core.Services;

/// <summary>
/// Encrypts small secrets (the Gemini API key) with Windows DPAPI for the current user: the result
/// can only be decrypted by the same Windows account on the same PC. Never log either form.
/// </summary>
public static class SecretProtector
{
    // Binds the ciphertext to this purpose, so another app's DPAPI blob is not accepted as a key.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AuraBar.Gemini.ApiKey.v1");

    /// <summary>Encrypts <paramref name="secret"/> to base64. An empty secret stays empty.</summary>
    public static string Protect(string secret)
    {
        if (string.IsNullOrEmpty(secret))
            return "";
        var cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(cipher);
    }

    /// <summary>
    /// Decrypts a value produced by <see cref="Protect"/>. Returns <c>null</c> when there is
    /// nothing stored or it cannot be decrypted (copied from another PC or account, or damaged).
    /// </summary>
    public static string? Unprotect(string? protectedSecret)
    {
        if (string.IsNullOrWhiteSpace(protectedSecret))
            return null;
        try
        {
            var plain = ProtectedData.Unprotect(Convert.FromBase64String(protectedSecret), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    /// <summary>What the settings page shows for a saved key: dots plus its last four characters.</summary>
    public static string Mask(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
            return "";
        return "••••••••" + (secret.Length > 8 ? secret[^4..] : "");
    }
}
