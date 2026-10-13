using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class MarkdownTests
{
    [Fact]
    public void Paragraphs_are_separated_by_blank_lines()
    {
        var blocks = MarkdownParser.Parse("First line\nsame paragraph\n\nSecond paragraph");

        Assert.Equal(2, blocks.Count);
        Assert.All(blocks, b => Assert.Equal(MdBlockKind.Paragraph, b.Kind));
        Assert.Equal("First line\nsame paragraph", Text(blocks[0]));
        Assert.Equal("Second paragraph", Text(blocks[1]));
    }

    [Fact]
    public void Bold_italic_and_code_are_recognised()
    {
        var inlines = MarkdownParser.ParseInlines("a **bold** b *italic* c `code` d ***both*** e __strong__ f _em_");

        Assert.Contains(inlines, i => i is { Text: "bold", Bold: true, Italic: false });
        Assert.Contains(inlines, i => i is { Text: "italic", Bold: false, Italic: true });
        Assert.Contains(inlines, i => i is { Text: "code", Code: true });
        Assert.Contains(inlines, i => i is { Text: "both", Bold: true, Italic: true });
        Assert.Contains(inlines, i => i is { Text: "strong", Bold: true });
        Assert.Contains(inlines, i => i is { Text: "em", Italic: true });
        Assert.Equal("a bold b italic c code d both e strong f em", string.Concat(inlines.Select(i => i.Text)));
    }

    [Fact]
    public void Styles_nest()
    {
        var inlines = MarkdownParser.ParseInlines("**bold with *italic* and `code` inside**");

        Assert.All(inlines, i => Assert.True(i.Bold));
        Assert.Contains(inlines, i => i is { Text: "italic", Italic: true });
        Assert.Contains(inlines, i => i is { Text: "code", Code: true });
    }

    [Theory]
    [InlineData("2 * 3 * 4 = 24")]              // spaced asterisks are arithmetic
    [InlineData("snake_case_name and my_var")]   // underscores inside words
    [InlineData("an unclosed **bold")]           // still streaming
    [InlineData("an unclosed `code")]
    [InlineData("a lone * star")]
    public void Things_that_only_look_like_markup_stay_literal(string text)
    {
        var inlines = MarkdownParser.ParseInlines(text);

        Assert.Equal(text, string.Concat(inlines.Select(i => i.Text)));
        Assert.All(inlines, i => Assert.False(i.Bold || i.Italic || i.Code));
    }

    [Fact]
    public void Markers_inside_inline_code_are_not_interpreted()
    {
        var inlines = MarkdownParser.ParseInlines("use `a * b` and `**x**` here");

        Assert.Contains(inlines, i => i is { Text: "a * b", Code: true });
        Assert.Contains(inlines, i => i is { Text: "**x**", Code: true });
        Assert.DoesNotContain(inlines, i => i.Bold || i.Italic);
    }

    [Fact]
    public void Escaped_markers_are_literal()
    {
        Assert.Equal("*not italic*", string.Concat(MarkdownParser.ParseInlines(@"\*not italic\*").Select(i => i.Text)));
    }

    [Fact]
    public void Links_and_bare_urls_become_links()
    {
        var inlines = MarkdownParser.ParseInlines("See [the docs](https://ai.google.dev/gemini-api/docs \"title\") or https://example.com/a?b=1.");

        Assert.Contains(inlines, i => i is { Text: "the docs", Url: "https://ai.google.dev/gemini-api/docs" });
        Assert.Contains(inlines, i => i is { Text: "https://example.com/a?b=1", Url: "https://example.com/a?b=1" });
        Assert.Equal(".", inlines[^1].Text); // the full stop is not part of the link
    }

    [Theory]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("[open](file:///C:/Windows/System32/calc.exe)")]
    [InlineData("[x](ms-settings:privacy)")]
    public void Only_web_links_are_clickable(string text)
    {
        Assert.All(MarkdownParser.ParseInlines(text), i => Assert.Null(i.Url));
    }

    [Fact]
    public void Headings_lists_quotes_and_rules()
    {
        var blocks = MarkdownParser.Parse("""
            # Title
            ### Smaller **bold**

            - one
            - two
              continued
              - nested
            * star bullet

            1. first
            2) second
            10. tenth

            > quoted

            ---
            """);

        Assert.Equal(
            [MdBlockKind.Heading, MdBlockKind.Heading, MdBlockKind.Bullet, MdBlockKind.Bullet, MdBlockKind.Bullet, MdBlockKind.Bullet,
             MdBlockKind.Numbered, MdBlockKind.Numbered, MdBlockKind.Numbered, MdBlockKind.Quote, MdBlockKind.Rule],
            blocks.Select(b => b.Kind));
        Assert.Equal(1, blocks[0].Level);
        Assert.Equal(3, blocks[1].Level);
        Assert.Contains(blocks[1].Inlines, i => i is { Text: "bold", Bold: true });
        Assert.Equal("two continued", Text(blocks[3]));
        Assert.Equal(1, blocks[4].Level);       // nested
        Assert.Equal("nested", Text(blocks[4]));
        Assert.Equal("star bullet", Text(blocks[5]));
        Assert.Equal([1, 2, 10], blocks.Where(b => b.Kind == MdBlockKind.Numbered).Select(b => b.Number));
        Assert.Equal("quoted", Text(blocks[9]));
    }

    [Fact]
    public void Code_blocks_keep_their_text_verbatim()
    {
        var blocks = MarkdownParser.Parse("Before\n```csharp\nvar x = a * b; // **not bold**\n\n    indented\n```\nAfter");

        Assert.Equal([MdBlockKind.Paragraph, MdBlockKind.CodeBlock, MdBlockKind.Paragraph], blocks.Select(b => b.Kind));
        Assert.Equal("csharp", blocks[1].Language);
        Assert.Equal("var x = a * b; // **not bold**\n\n    indented", blocks[1].Code);
        Assert.Empty(blocks[1].Inlines);
    }

    [Fact]
    public void An_unfinished_code_block_runs_to_the_end()
    {
        var blocks = MarkdownParser.Parse("Here:\n```python\nprint('hi')\nprint(");

        Assert.Equal(MdBlockKind.CodeBlock, blocks[^1].Kind);
        Assert.Equal("print('hi')\nprint(", blocks[^1].Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\n\n  \n")]
    public void Nothing_in_nothing_out(string? markdown)
    {
        Assert.Empty(MarkdownParser.Parse(markdown));
    }

    [Fact]
    public void Windows_line_endings_are_handled()
    {
        var blocks = MarkdownParser.Parse("# A\r\n\r\n- b\r\n- c\r\n");

        Assert.Equal([MdBlockKind.Heading, MdBlockKind.Bullet, MdBlockKind.Bullet], blocks.Select(b => b.Kind));
        Assert.Equal("c", Text(blocks[2]));
    }

    private static string Text(MdBlock block) => string.Concat(block.Inlines.Select(i => i.Text));
}
