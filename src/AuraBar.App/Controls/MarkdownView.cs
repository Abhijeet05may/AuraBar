using AuraBar.App.Shell;
using AuraBar.Core.Models;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Text;
using AuraBar.Core.Services;

namespace AuraBar.App.Controls;

/// <summary>
/// Shows a chat answer's Markdown as native text blocks — no web view. The parsing lives in
/// <see cref="MarkdownParser"/>; this control only turns its blocks into elements. It re-renders
/// whenever the text changes, which happens many times while an answer streams in.
/// </summary>
public sealed partial class MarkdownView : UserControl
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(MarkdownView),
        new PropertyMetadata("", static (d, _) => ((MarkdownView)d).Render()));

    private readonly StackPanel _host = new();

    public MarkdownView()
    {
        _host.Spacing = Tokens.Number("Markdown.BlockGap");
        Content = _host;
    }

    /// <summary>The Markdown source.</summary>
    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    private static FontFamily TextFont => (FontFamily)Application.Current.Resources["Font.Text"];

    private static FontFamily CodeFont => (FontFamily)Application.Current.Resources["Font.Mono"];

    private void Render()
    {
        _host.Children.Clear();
        foreach (var block in MarkdownParser.Parse(Markdown))
        {
            _host.Children.Add(block.Kind switch
            {
                MdBlockKind.Heading => Text(block.Inlines, HeadingSize(block.Level), bold: true),
                MdBlockKind.Bullet => ListItem("•", block),
                MdBlockKind.Numbered => ListItem($"{block.Number}.", block),
                MdBlockKind.CodeBlock => CodeBlock(block.Code),
                MdBlockKind.Quote => Quote(block),
                MdBlockKind.Rule => new Border { Style = Tokens.Style("RuleStyle") },
                _ => Text(block.Inlines, Tokens.Number("Type.BodySize"), bold: false),
            });
        }
    }

    private static double HeadingSize(int level) => level switch
    {
        1 => Tokens.Number("Markdown.H1Size"),
        2 => Tokens.Number("Markdown.H2Size"),
        _ => Tokens.Number("Type.TitleSize"),
    };

    private static RichTextBlock Text(IReadOnlyList<MdInline> inlines, double size, bool bold)
    {
        var paragraph = new Paragraph();
        foreach (var inline in inlines)
        {
            var run = new Run
            {
                Text = inline.Text,
                FontWeight = bold || inline.Bold ? FontWeights.SemiBold : FontWeights.Normal,
                FontStyle = inline.Italic ? FontStyle.Italic : FontStyle.Normal,
            };
            if (inline.Code)
            {
                run.FontFamily = CodeFont;
                run.FontSize = Tokens.Number("Markdown.CodeSize");
            }

            // The parser only hands out http(s) links.
            if (inline.Url is { } url && Uri.TryCreate(url, UriKind.Absolute, out var target))
            {
                var link = new Hyperlink { NavigateUri = target };
                link.Inlines.Add(run);
                paragraph.Inlines.Add(link);
            }
            else
            {
                paragraph.Inlines.Add(run);
            }
        }

        var text = new RichTextBlock
        {
            FontFamily = TextFont,
            FontSize = size,
            LineHeight = Tokens.Number("Markdown.LineHeight"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        text.Blocks.Add(paragraph);
        return text;
    }

    private static Grid ListItem(string marker, MdBlock block)
    {
        var indent = Tokens.Number("Markdown.ListIndent");
        var grid = new Grid { Margin = new Thickness(block.Level * indent, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(indent + (marker.Length > 2 ? 6 : 0)) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new TextBlock
        {
            Text = marker,
            FontFamily = TextFont,
            FontSize = Tokens.Number("Type.BodySize"),
            LineHeight = Tokens.Number("Markdown.LineHeight"),
            Opacity = Tokens.Number("Markdown.QuoteOpacity"),
        });
        var text = Text(block.Inlines, Tokens.Number("Type.BodySize"), bold: false);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private static RichTextBlock Quote(MdBlock block)
    {
        var text = Text(block.Inlines, Tokens.Number("Type.BodySize"), bold: false);
        text.Opacity = Tokens.Number("Markdown.QuoteOpacity");
        text.Margin = new Thickness(Tokens.Number("Markdown.ListIndent"), 0, 0, 0);
        return text;
    }

    private static Border CodeBlock(string code)
    {
        var text = new TextBlock
        {
            Text = code,
            FontFamily = CodeFont,
            FontSize = Tokens.Number("Markdown.CodeSize"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.NoWrap,
        };
        var scroller = new ScrollViewer
        {
            Content = text,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Auto,
        };

        var copy = new Button
        {
            Content = "copy",
            Style = Tokens.Style("MiniIconButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copy, Loc.T("Copy code"));
        ToolTipService.SetToolTip(copy, Loc.T("Copy code"));
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(code);
            Clipboard.SetContent(data);
        };

        var grid = new Grid();
        grid.Children.Add(scroller);
        grid.Children.Add(copy);
        return new Border
        {
            Child = grid,
            Padding = (Thickness)Application.Current.Resources["Markdown.CodePadding"],
            CornerRadius = (CornerRadius)Application.Current.Resources["Radius.Small"],
            Style = Tokens.Style("CodeBlockStyle"),
        };
    }
}
