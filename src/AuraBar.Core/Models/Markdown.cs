using System.Text;

namespace AuraBar.Core.Models;

/// <summary>A run of text with one style.</summary>
/// <param name="Text">The characters to show.</param>
/// <param name="Bold">Strong emphasis.</param>
/// <param name="Italic">Emphasis.</param>
/// <param name="Code">Inline code (monospace).</param>
/// <param name="Url">Target when the run is a link; otherwise <c>null</c>.</param>
public sealed record MdInline(string Text, bool Bold = false, bool Italic = false, bool Code = false, string? Url = null);

/// <summary>What kind of block a <see cref="MdBlock"/> is.</summary>
public enum MdBlockKind
{
    /// <summary>Plain paragraph.</summary>
    Paragraph,

    /// <summary>Heading; see <see cref="MdBlock.Level"/> (1–6).</summary>
    Heading,

    /// <summary>"- item"; <see cref="MdBlock.Level"/> is the nesting depth.</summary>
    Bullet,

    /// <summary>"1. item"; <see cref="MdBlock.Number"/> is its number.</summary>
    Numbered,

    /// <summary>Fenced code; the text is in <see cref="MdBlock.Code"/>.</summary>
    CodeBlock,

    /// <summary>"> quoted" text.</summary>
    Quote,

    /// <summary>A horizontal rule.</summary>
    Rule,
}

/// <summary>One block of a parsed Markdown document.</summary>
/// <param name="Kind">Block type.</param>
/// <param name="Inlines">Styled text (empty for code blocks and rules).</param>
/// <param name="Level">Heading level, or list nesting depth (0 = top level).</param>
/// <param name="Number">The number of a numbered item.</param>
/// <param name="Code">Raw text of a code block.</param>
/// <param name="Language">Language named after the opening fence, if any.</param>
public sealed record MdBlock(
    MdBlockKind Kind,
    IReadOnlyList<MdInline> Inlines,
    int Level = 0,
    int Number = 0,
    string Code = "",
    string Language = "");

/// <summary>
/// A small Markdown parser for chat answers: headings, bold, italic, inline code, fenced code
/// blocks, bullet and numbered lists, links, quotes and rules. It is forgiving with half-written
/// input, because answers are rendered while they are still streaming in.
/// </summary>
public static class MarkdownParser
{
    /// <summary>Parses <paramref name="markdown"/> into blocks.</summary>
    public static IReadOnlyList<MdBlock> Parse(string? markdown)
    {
        var blocks = new List<MdBlock>();
        if (string.IsNullOrEmpty(markdown))
            return blocks;

        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var paragraph = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Length == 0)
                return;
            blocks.Add(new MdBlock(MdBlockKind.Paragraph, ParseInlines(paragraph.ToString())));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            // Fenced code: everything up to the closing fence — or to the end while still streaming.
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                var language = trimmed[3..].Trim();
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal); i++)
                {
                    if (code.Length > 0)
                        code.Append('\n');
                    code.Append(lines[i]);
                }

                blocks.Add(new MdBlock(MdBlockKind.CodeBlock, [], Code: code.ToString(), Language: language));
                continue;
            }

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (IsRule(trimmed))
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Rule, []));
                continue;
            }

            var hashes = trimmed.TakeWhile(c => c == '#').Count();
            if (hashes is >= 1 and <= 6 && trimmed.Length > hashes && trimmed[hashes] == ' ')
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Heading, ParseInlines(trimmed[hashes..].Trim().TrimEnd('#').TrimEnd()), Level: hashes));
                continue;
            }

            var depth = (line.Length - trimmed.Length) / 2;
            if (trimmed.Length > 1 && trimmed[0] is '-' or '*' or '+' && trimmed[1] == ' ')
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Bullet, ParseInlines(trimmed[2..].Trim()), Level: depth));
                continue;
            }

            if (TryNumbered(trimmed, out var number, out var rest))
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Numbered, ParseInlines(rest), Level: depth, Number: number));
                continue;
            }

            if (trimmed[0] == '>')
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Quote, ParseInlines(trimmed[1..].Trim())));
                continue;
            }

            // An indented line right after a list item continues that item.
            if (paragraph.Length == 0 && line.Length > trimmed.Length
                && blocks is [.., { Kind: MdBlockKind.Bullet or MdBlockKind.Numbered } item])
            {
                blocks[^1] = item with { Inlines = [.. item.Inlines, .. ParseInlines(" " + trimmed)] };
                continue;
            }

            if (paragraph.Length > 0)
                paragraph.Append('\n');
            paragraph.Append(trimmed.TrimEnd());
        }

        FlushParagraph();
        return blocks;
    }

    /// <summary>Parses inline styles in one piece of text.</summary>
    public static IReadOnlyList<MdInline> ParseInlines(string text)
    {
        var result = new List<MdInline>();
        ParseInlines(text, bold: false, italic: false, result);
        return result;
    }

    private static void ParseInlines(string s, bool bold, bool italic, List<MdInline> output)
    {
        var plain = new StringBuilder();

        void Flush()
        {
            if (plain.Length == 0)
                return;
            output.Add(new MdInline(plain.ToString(), bold, italic));
            plain.Clear();
        }

        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];

            // \* and friends: the next character is literal.
            if (c == '\\' && i + 1 < s.Length && char.IsPunctuation(s[i + 1]))
            {
                plain.Append(s[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`')
            {
                var close = s.IndexOf('`', i + 1);
                if (close > i)
                {
                    Flush();
                    output.Add(new MdInline(s[(i + 1)..close], bold, italic, Code: true));
                    i = close + 1;
                    continue;
                }
            }

            if (c == '[' && TryLink(s, i, out var label, out var url, out var afterLink))
            {
                Flush();
                output.Add(new MdInline(label, bold, italic, Url: url));
                i = afterLink;
                continue;
            }

            if (c is 'h' && TryBareUrl(s, i, out var bare))
            {
                Flush();
                output.Add(new MdInline(bare, bold, italic, Url: bare));
                i += bare.Length;
                continue;
            }

            if (c is '*' or '_' && CanOpen(s, i, c))
            {
                var run = 1;
                while (i + run < s.Length && s[i + run] == c && run < 3)
                    run++;

                var close = FindClosing(s, i + run, c, run);
                if (close > 0)
                {
                    Flush();
                    ParseInlines(s[(i + run)..close], bold || run >= 2, italic || run != 2, output);
                    i = close + run;
                    continue;
                }
            }

            plain.Append(c);
            i++;
        }

        Flush();
    }

    // An opening marker is followed by text, and '_' must not sit inside a word (snake_case).
    private static bool CanOpen(string s, int i, char marker)
    {
        var next = i + 1;
        while (next < s.Length && s[next] == marker)
            next++;
        if (next >= s.Length || char.IsWhiteSpace(s[next]))
            return false;
        return marker != '_' || i == 0 || !char.IsLetterOrDigit(s[i - 1]);
    }

    /// <summary>Index of the closing run of <paramref name="length"/> markers, or -1.</summary>
    private static int FindClosing(string s, int from, char marker, int length)
    {
        for (var i = from; i <= s.Length - length; i++)
        {
            if (s[i] == '`')
            {
                // Markers inside inline code do not count.
                var codeEnd = s.IndexOf('`', i + 1);
                if (codeEnd > i)
                    i = codeEnd;
                continue;
            }

            if (s[i] != marker || i == from || char.IsWhiteSpace(s[i - 1]))
                continue;

            var run = 1;
            while (i + run < s.Length && s[i + run] == marker)
                run++;
            if (run >= length)
            {
                if (marker == '_' && i + length < s.Length && char.IsLetterOrDigit(s[i + length]))
                {
                    i += run - 1;
                    continue;
                }

                return i + run - length; // with "***" closing "**", keep the extra star inside
            }

            i += run - 1;
        }

        return -1;
    }

    private static bool TryLink(string s, int start, out string label, out string url, out int after)
    {
        label = url = "";
        after = start;
        var closeLabel = s.IndexOf(']', start + 1);
        if (closeLabel < 0 || closeLabel + 1 >= s.Length || s[closeLabel + 1] != '(')
            return false;
        var closeUrl = s.IndexOf(')', closeLabel + 2);
        if (closeUrl < 0)
            return false;

        label = s[(start + 1)..closeLabel];
        url = s[(closeLabel + 2)..closeUrl].Trim();
        var space = url.IndexOf(' ', StringComparison.Ordinal); // drop an optional "title"
        if (space > 0)
            url = url[..space];
        after = closeUrl + 1;
        return label.Length > 0 && IsWebUrl(url);
    }

    private static bool TryBareUrl(string s, int start, out string url)
    {
        url = "";
        var rest = s.AsSpan(start);
        if (!rest.StartsWith("http://", StringComparison.Ordinal) && !rest.StartsWith("https://", StringComparison.Ordinal))
            return false;
        if (start > 0 && char.IsLetterOrDigit(s[start - 1]))
            return false;

        var end = start;
        while (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] is not ('<' or '>' or '"' or ')' or ']'))
            end++;
        while (end > start && s[end - 1] is '.' or ',' or ';' or ':' or '!' or '?')
            end--; // sentence punctuation is not part of the link

        url = s[start..end];
        return IsWebUrl(url) && url.Length > "https://".Length;
    }

    /// <summary>Only http and https links are made clickable.</summary>
    private static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsRule(string trimmed)
    {
        var compact = trimmed.Replace(" ", "", StringComparison.Ordinal);
        return compact.Length >= 3 && (compact.All(c => c == '-') || compact.All(c => c == '*') || compact.All(c => c == '_'));
    }

    private static bool TryNumbered(string trimmed, out int number, out string rest)
    {
        number = 0;
        rest = "";
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits]) && digits < 9)
            digits++;
        if (digits == 0 || digits + 1 >= trimmed.Length || trimmed[digits] is not ('.' or ')') || trimmed[digits + 1] != ' ')
            return false;

        number = int.Parse(trimmed.AsSpan(0, digits), System.Globalization.CultureInfo.InvariantCulture);
        rest = trimmed[(digits + 2)..].Trim();
        return true;
    }
}
