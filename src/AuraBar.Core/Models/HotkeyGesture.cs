using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace AuraBar.Core.Models;

/// <summary>Modifier keys of a global hotkey. Values match the Win32 <c>MOD_*</c> flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Alt.</summary>
    Alt = 1,

    /// <summary>Ctrl.</summary>
    Ctrl = 2,

    /// <summary>Shift.</summary>
    Shift = 4,

    /// <summary>Windows key.</summary>
    Win = 8,
}

/// <summary>A global hotkey such as "Ctrl+Alt+Space": at least one modifier plus one key.</summary>
/// <param name="Modifiers">The modifier keys.</param>
/// <param name="VirtualKey">The Win32 virtual-key code of the main key.</param>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey)
{
    private static readonly (string Name, uint Key)[] NamedKeys =
    [
        ("Space", 0x20), ("Enter", 0x0D), ("Tab", 0x09), ("Esc", 0x1B), ("Backspace", 0x08),
        ("Insert", 0x2D), ("Delete", 0x2E), ("Home", 0x24), ("End", 0x23),
        ("PageUp", 0x21), ("PageDown", 0x22),
        ("Left", 0x25), ("Up", 0x26), ("Right", 0x27), ("Down", 0x28),
        ("`", 0xC0), ("-", 0xBD), ("=", 0xBB), ("[", 0xDB), ("]", 0xDD), ("\\", 0xDC),
        (";", 0xBA), ("'", 0xDE), (",", 0xBC), (".", 0xBE), ("/", 0xBF),
    ];

    /// <summary>Parses text like "Ctrl+Alt+Space" (case-insensitive, spaces allowed).</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var modifiers = HotkeyModifiers.None;
        uint key = 0;
        foreach (var raw in text.Split('+'))
        {
            var token = raw.Trim();
            var modifier = token.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Ctrl,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" or "WINDOWS" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };

            if (modifier != HotkeyModifiers.None)
            {
                if ((modifiers & modifier) != 0)
                    return false; // listed twice
                modifiers |= modifier;
            }
            else if (key != 0 || !TryParseKey(token, out key))
            {
                return false; // second main key, or not a key at all
            }
        }

        if (modifiers == HotkeyModifiers.None || key == 0)
            return false;

        gesture = new HotkeyGesture(modifiers, key);
        return true;
    }

    /// <summary>Formats the gesture canonically: Ctrl, Alt, Shift, Win, then the key.</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(FormatKey(VirtualKey));
        return string.Join('+', parts);
    }

    private static bool TryParseKey(string token, out uint key)
    {
        key = 0;
        if (token.Length == 1 && char.IsAsciiLetterOrDigit(token[0]))
        {
            key = char.ToUpperInvariant(token[0]); // VK codes of A–Z and 0–9 equal their ASCII codes
            return true;
        }

        if (token.Length is 2 or 3 && token[0] is 'F' or 'f'
            && int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n is >= 1 and <= 24)
        {
            key = (uint)(0x70 + n - 1);
            return true;
        }

        foreach (var (name, value) in NamedKeys)
        {
            if (name.Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                key = value;
                return true;
            }
        }

        return token.Equals("Escape", StringComparison.OrdinalIgnoreCase) && (key = 0x1B) != 0;
    }

    private static string FormatKey(uint key)
    {
        if (key is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            return ((char)key).ToString();
        if (key is >= 0x70 and <= 0x87)
            return string.Create(CultureInfo.InvariantCulture, $"F{key - 0x70 + 1}");
        foreach (var (name, value) in NamedKeys)
        {
            if (value == key)
                return name;
        }

        return string.Create(CultureInfo.InvariantCulture, $"0x{key:X2}");
    }
}
