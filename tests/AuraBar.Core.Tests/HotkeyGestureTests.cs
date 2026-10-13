using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x20u)]
    [InlineData("ctrl + alt + space", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x20u)]
    [InlineData("Alt+Control+SPACE", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x20u)]
    [InlineData("Ctrl+Shift+A", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x41u)]
    [InlineData("Win+Shift+a", HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x41u)]
    [InlineData("Alt+7", HotkeyModifiers.Alt, 0x37u)]
    [InlineData("Ctrl+F1", HotkeyModifiers.Ctrl, 0x70u)]
    [InlineData("Ctrl+F12", HotkeyModifiers.Ctrl, 0x7Bu)]
    [InlineData("Ctrl+F24", HotkeyModifiers.Ctrl, 0x87u)]
    [InlineData("Ctrl+,", HotkeyModifiers.Ctrl, 0xBCu)]
    [InlineData("Ctrl+Escape", HotkeyModifiers.Ctrl, 0x1Bu)]
    [InlineData("Alt+PageDown", HotkeyModifiers.Alt, 0x22u)]
    public void Parses_valid_gestures(string text, HotkeyModifiers modifiers, uint key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(new HotkeyGesture(modifiers, key), gesture);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Space")]          // no modifier
    [InlineData("Ctrl+Alt")]       // no key
    [InlineData("Ctrl+A+B")]       // two keys
    [InlineData("Ctrl+Ctrl+A")]    // modifier twice
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+F0")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl++")]
    public void Rejects_invalid_gestures(string? text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Theory]
    [InlineData("alt+ctrl+space", "Ctrl+Alt+Space")]
    [InlineData("WIN+SHIFT+CONTROL+ALT+f5", "Ctrl+Alt+Shift+Win+F5")]
    [InlineData("shift+escape", "Shift+Esc")]
    [InlineData("ctrl+q", "Ctrl+Q")]
    public void Formats_canonically(string text, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(expected, gesture.ToString());
    }

    [Fact]
    public void Format_then_parse_round_trips()
    {
        var gesture = new HotkeyGesture(HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 0xBE);

        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var parsed));
        Assert.Equal(gesture, parsed);
    }
}
