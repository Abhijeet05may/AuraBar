using System.Text;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class ClipboardTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 13, 20, 47, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 13, 20, 47, 0)));

    private static ClipItem Text(string text, int minutesAgo = 0, bool pinned = false) =>
        new() { Kind = ClipKind.Text, Text = text, CopiedAt = Now.AddMinutes(-minutesAgo), Pinned = pinned };

    [Theory]
    [InlineData("https://www.amazon.in/s?k=mechanical+keyboard", ClipKind.Link)]
    [InlineData("www.example.com/page", ClipKind.Link)]
    [InlineData("Read https://example.com first", ClipKind.Text)]            // a sentence, not a link
    [InlineData("npm run dev -- --port 3000", ClipKind.Code)]
    [InlineData("git commit -m \"fix\"", ClipKind.Code)]
    [InlineData("public static void Main()\n{\n    Console.WriteLine(1);\n}", ClipKind.Code)]
    [InlineData("Hey Rahul, what about coffee at 10 tomorrow and then the park?", ClipKind.Text)]
    [InlineData("abhijeet@example.com", ClipKind.Text)]
    [InlineData("Meeting notes: budget; hiring; roadmap", ClipKind.Text)]
    public void Copied_text_is_sorted_into_link_code_or_text(string text, ClipKind expected) =>
        Assert.Equal(expected, ClipMath.Classify(text));

    [Fact]
    public void Text_from_an_editor_or_terminal_leans_towards_code()
    {
        const string snippet = "const port = 3000";
        Assert.Equal(ClipKind.Code, ClipMath.Classify(snippet, "Code"));
        Assert.Equal(ClipKind.Text, ClipMath.Classify("see you at five", "Code"));
    }

    [Fact]
    public void Titles_ages_and_sizes_read_like_the_design()
    {
        var note = Text("  Hey Rahul,   what about coffee?\nSecond line", minutesAgo: 4);
        Assert.Equal("Hey Rahul, what about coffee?", ClipMath.Title(note));
        Assert.Equal("4m", ClipMath.Age(note.CopiedAt, Now));
        Assert.Equal("now", ClipMath.Age(Now.AddSeconds(-20), Now));
        Assert.Equal("1h", ClipMath.Age(Now.AddMinutes(-80), Now));
        Assert.Equal("2d", ClipMath.Age(Now.AddHours(-50), Now));

        var words = Text("Hey Rahul, what about coffee at 10 tomorrow and then the park?");
        Assert.Equal("62 characters · 12 words", ClipMath.SizeText(words));

        var image = new ClipItem { Kind = ClipKind.Image, Width = 1920, Height = 1080, CopiedAt = Now };
        Assert.Equal("Image · 1920 × 1080", ClipMath.Title(image));
        Assert.Equal("1920 × 1080", ClipMath.SizeText(image));

        var files = new ClipItem { Kind = ClipKind.Files, Text = "D:\\Study\\notes.pdf\nD:\\Study\\Sem 6\\", CopiedAt = Now };
        Assert.Equal("notes.pdf + 1 more", ClipMath.Title(files));
        Assert.Equal("2 files", ClipMath.SizeText(files));

        var fromApp = Text("x", minutesAgo: 1) with { Source = "WhatsApp" };
        Assert.Equal("Today, 20:46 · from WhatsApp", ClipMath.CopiedText(fromApp, Now, use24Hour: true));
        Assert.Equal("Today, 8:46 PM", ClipMath.CopiedText(Text("x", minutesAgo: 1), Now, use24Hour: false));
    }

    [Fact]
    public void Items_are_grouped_pinned_today_yesterday_older()
    {
        Assert.Equal(ClipGroup.Today, ClipMath.GroupOf(Text("a", minutesAgo: 60), Now));
        Assert.Equal(ClipGroup.Yesterday, ClipMath.GroupOf(Text("a", minutesAgo: 60 * 24), Now));
        Assert.Equal(ClipGroup.Older, ClipMath.GroupOf(Text("a", minutesAgo: 60 * 24 * 5), Now));
        Assert.Equal(ClipGroup.Pinned, ClipMath.GroupOf(Text("a", minutesAgo: 60 * 24 * 5, pinned: true), Now));
    }

    [Fact]
    public void Search_and_type_filter_narrow_the_list()
    {
        var link = new ClipItem { Kind = ClipKind.Link, Text = "https://example.com/keyboard", Source = "chrome" };
        var image = new ClipItem { Kind = ClipKind.Image, Width = 10, Height = 10 };
        var files = new ClipItem { Kind = ClipKind.Files, Text = "D:\\a.txt" };

        Assert.True(ClipMath.Matches(link, null, "KEYBOARD"));
        Assert.True(ClipMath.Matches(link, null, "chrome"));      // by source app too
        Assert.False(ClipMath.Matches(link, ClipKind.Text, ""));
        Assert.True(ClipMath.Matches(link, ClipKind.Link, "  "));
        Assert.True(ClipMath.Matches(image, ClipKind.Image, "screenshot"));
        Assert.False(ClipMath.Matches(image, null, "keyboard"));
        Assert.True(ClipMath.Matches(files, ClipKind.Text, "a.txt")); // files show under Text
    }

    [Fact]
    public void Copying_the_same_thing_again_moves_it_up_instead_of_duplicating()
    {
        var items = new List<ClipItem> { Text("newer", 1), Text("email", 30, pinned: true), Text("older", 60) };

        var dropped = ClipMath.Add(items, Text("email"), maxItems: 200);

        Assert.Empty(dropped);
        Assert.Equal(["email", "newer", "older"], items.Select(i => i.Text));
        Assert.True(items[0].Pinned);            // it keeps its pin
        Assert.Equal(Now, items[0].CopiedAt);    // and gets the new time
    }

    [Fact]
    public void The_list_is_capped_but_pinned_items_are_never_dropped()
    {
        var items = new List<ClipItem> { Text("one", 1), Text("pinned", 2, pinned: true), Text("two", 3), Text("three", 4) };

        var dropped = ClipMath.Add(items, Text("new"), maxItems: 3);

        Assert.Equal(["three"], dropped.Select(i => i.Text));
        Assert.Equal(["new", "one", "pinned", "two"], items.Select(i => i.Text));
    }

    [Fact]
    public void Old_unpinned_items_expire()
    {
        var items = new List<ClipItem>
        {
            Text("fresh", 60),
            Text("stale", 60 * 24 * 8),
            Text("stale but pinned", 60 * 24 * 30, pinned: true),
        };

        Assert.Equal(["stale"], ClipMath.Expire(items, Now, keepDays: 7).Select(i => i.Text));
        Assert.Equal(["fresh", "stale but pinned"], items.Select(i => i.Text));
        Assert.Empty(ClipMath.Expire(items, Now.AddDays(400), keepDays: 0)); // 0 = keep until the list is full
    }

    [Fact]
    public void History_is_stored_encrypted_and_survives_a_restart()
    {
        using var temp = new TempDirectory();
        const string secret = "my-very-private-note-4711";
        var png = Encoding.UTF8.GetBytes("pretend this is a PNG with " + secret);

        var history = new ClipboardHistory(new ClipboardStore(directory: temp.Path));
        var changes = 0;
        history.Changed += (_, _) => changes++;
        history.Add(Text(secret), null, maxItems: 200, keepDays: 7);
        var image = new ClipItem { Kind = ClipKind.Image, Width = 4, Height = 2, CopiedAt = DateTimeOffset.Now };
        history.Add(image, png, maxItems: 200, keepDays: 7);
        history.TogglePin(image.Id);
        Assert.Equal(3, changes);

        // Nothing readable on disk — neither in the index nor in the image file.
        foreach (var file in Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories))
        {
            var raw = Encoding.UTF8.GetString(File.ReadAllBytes(file)) + Encoding.Unicode.GetString(File.ReadAllBytes(file));
            Assert.DoesNotContain(secret, raw);
        }

        var again = new ClipboardHistory(new ClipboardStore(directory: temp.Path));
        Assert.Equal(2, again.Items.Count);
        Assert.Equal(ClipKind.Image, again.Items[0].Kind);
        Assert.True(again.Items[0].Pinned);
        Assert.Equal(secret, again.Items[1].Text);
        Assert.Equal(png, again.LoadImage(image.Id));

        again.Remove(image.Id);
        Assert.Null(again.LoadImage(image.Id));
        again.Clear();
        Assert.Empty(again.Items);
        Assert.Empty(new ClipboardStore(directory: temp.Path).Load());
    }

    [Fact]
    public void A_damaged_or_foreign_index_starts_empty_instead_of_failing()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "clips.dat"), [1, 2, 3, 4, 5]);

        Assert.Empty(new ClipboardStore(directory: temp.Path).Load());
    }

    [Fact]
    public void An_image_without_its_bytes_is_not_recorded()
    {
        using var temp = new TempDirectory();
        var history = new ClipboardHistory(new ClipboardStore(directory: temp.Path));

        history.Add(new ClipItem { Kind = ClipKind.Image, Width = 1, Height = 1 }, png: null, maxItems: 200, keepDays: 7);

        Assert.Empty(history.Items);
    }
}
