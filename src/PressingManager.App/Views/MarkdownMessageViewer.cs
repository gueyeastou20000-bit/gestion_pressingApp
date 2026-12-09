using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PressingManager.App.Views;

/// <summary>Affiche le sous-ensemble Markdown couramment produit par l'assistant.</summary>
public sealed class MarkdownMessageViewer : UserControl
{
    private static readonly Regex HeadingPattern = new(@"^(?<marks>#{1,4})\s+(?<text>.*)$", RegexOptions.Compiled);
    private static readonly Regex ListPattern = new(@"^(?<indent>\s*)(?<marker>[-*+]|\d+[.)])\s+(?<text>.*)$", RegexOptions.Compiled);
    private static readonly Regex InlinePattern = new(@"(\*\*.+?\*\*|__.+?__|(?<!\*)\*[^*\r\n]+\*|(?<!_)_[^_\r\n]+_|`[^`\r\n]+`|~~.+?~~)", RegexOptions.Compiled);
    private static readonly FontFamily SegoeUi = new("Segoe UI");
    private static readonly FontFamily SegoeUiEmoji = new("Segoe UI Emoji");
    private static readonly FontFamily Consolas = new("Consolas");

    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(MarkdownMessageViewer),
        new FrameworkPropertyMetadata(string.Empty, OnMarkdownChanged));

    private readonly StackPanel _content = new();

    public MarkdownMessageViewer()
    {
        Content = _content;
        _content.SetResourceReference(TextElement.ForegroundProperty, "TexteFonce");
        RenderMarkdown(Markdown);
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    private static void OnMarkdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((MarkdownMessageViewer)d).RenderMarkdown(e.NewValue as string ?? string.Empty);
    }

    private void RenderMarkdown(string markdown)
    {
        _content.Children.Clear();
        TextBlock? previous = null;
        var inCodeBlock = false;

        foreach (var sourceLine in (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = sourceLine.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCodeBlock = !inCodeBlock;
                continue;
            }

            if (inCodeBlock)
            {
                var codeLine = CreateTextBlock(13);
                codeLine.FontFamily = Consolas;
                codeLine.Background = (Brush)Application.Current.FindResource("TableStripe");
                codeLine.Padding = new Thickness(7, 2, 7, 2);
                codeLine.Margin = new Thickness(0, 1, 0, 1);
                AddTextWithEmoji(codeLine.Inlines, string.IsNullOrEmpty(line) ? " " : line);
                _content.Children.Add(codeLine);
                previous = codeLine;
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (previous is not null)
                    previous.Margin = new Thickness(previous.Margin.Left, previous.Margin.Top, previous.Margin.Right, 9);
                previous = null;
                continue;
            }

            if (Regex.IsMatch(line.Trim(), @"^(---+|\*\*\*+|___+)$"))
            {
                var rule = CreateTextBlock(12);
                rule.Foreground = (Brush)Application.Current.FindResource("TexteSecondaire");
                rule.Margin = new Thickness(0, 5, 0, 8);
                AddTextWithEmoji(rule.Inlines, "────────────────────");
                _content.Children.Add(rule);
                previous = rule;
                continue;
            }

            var heading = HeadingPattern.Match(line.TrimStart());
            if (heading.Success)
            {
                var level = heading.Groups["marks"].Length;
                var headingBlock = CreateTextBlock(level switch { 1 => 20, 2 => 18, 3 => 16, _ => 14.5 });
                headingBlock.FontWeight = FontWeights.SemiBold;
                headingBlock.Margin = new Thickness(0, previous is null ? 0 : 7, 0, 5);
                AddInlineMarkdown(headingBlock.Inlines, heading.Groups["text"].Value.TrimEnd('#').Trim());
                _content.Children.Add(headingBlock);
                previous = headingBlock;
                continue;
            }

            var listItem = ListPattern.Match(line);
            var text = line;
            var paragraph = CreateTextBlock();
            paragraph.Margin = new Thickness(0, 0, 0, 3);
            if (listItem.Success)
            {
                paragraph.Margin = new Thickness(17 + Math.Min(listItem.Groups["indent"].Length, 4) * 12, 0, 0, 3);
                var marker = listItem.Groups["marker"].Value.TrimEnd();
                var prefix = Regex.IsMatch(marker, @"^\d") ? marker + " " : "• ";
                AddTextWithEmoji(paragraph.Inlines, prefix, FontWeights.SemiBold);
                text = listItem.Groups["text"].Value;
            }
            else if (line.TrimStart().StartsWith(">", StringComparison.Ordinal))
            {
                paragraph.Margin = new Thickness(14, 0, 0, 5);
                paragraph.FontStyle = FontStyles.Italic;
                text = line.TrimStart()[1..].TrimStart();
            }

            AddInlineMarkdown(paragraph.Inlines, text);
            _content.Children.Add(paragraph);
            previous = paragraph;
        }

        if (_content.Children.Count == 0)
            _content.Children.Add(CreateTextBlock());
    }

    private static TextBlock CreateTextBlock(double fontSize = 13.5) => new()
    {
        FontFamily = SegoeUi,
        FontSize = fontSize,
        TextWrapping = TextWrapping.Wrap
    };

    private static void AddInlineMarkdown(InlineCollection target, string text)
    {
        var position = 0;
        foreach (Match match in InlinePattern.Matches(text))
        {
            if (match.Index > position)
                AddTextWithEmoji(target, text[position..match.Index]);

            var token = match.Value;
            if (token.StartsWith("**", StringComparison.Ordinal) || token.StartsWith("__", StringComparison.Ordinal))
            {
                var bold = new Bold();
                AddTextWithEmoji(bold.Inlines, token[2..^2]);
                target.Add(bold);
            }
            else if (token.StartsWith("~~", StringComparison.Ordinal))
            {
                var strike = new Run(token[2..^2]) { TextDecorations = TextDecorations.Strikethrough };
                target.Add(strike);
            }
            else if (token.StartsWith("`", StringComparison.Ordinal))
            {
                var code = new Run(token[1..^1]) { FontFamily = Consolas };
                code.SetResourceReference(TextElement.BackgroundProperty, "TableStripe");
                target.Add(code);
            }
            else
            {
                var italic = new Italic();
                AddTextWithEmoji(italic.Inlines, token[1..^1]);
                target.Add(italic);
            }

            position = match.Index + match.Length;
        }

        if (position < text.Length)
            AddTextWithEmoji(target, text[position..]);
    }

    private static void AddTextWithEmoji(InlineCollection target, string text, FontWeight? weight = null)
    {
        if (string.IsNullOrEmpty(text)) return;

        var starts = StringInfo.ParseCombiningCharacters(text);
        for (var i = 0; i < starts.Length; i++)
        {
            var start = starts[i];
            var end = i + 1 < starts.Length ? starts[i + 1] : text.Length;
            var element = text[start..end];
            var isEmoji = element.EnumerateRunes().Any(IsEmojiRune);
            AddRun(target, element, isEmoji, weight);
        }
    }

    private static bool IsEmojiRune(Rune rune) =>
        rune.Value is >= 0x1F000 and <= 0x1FAFF or
        >= 0x2300 and <= 0x23FF or
        >= 0x2600 and <= 0x27FF or
        >= 0x2B00 and <= 0x2BFF or
        0x200D or 0x20E3 or 0xFE0F or
        (>= 0x1F3FB and <= 0x1F3FF);

    private static void AddRun(InlineCollection target, string text, bool isEmoji, FontWeight? weight)
    {
        var run = new Run(text) { FontFamily = isEmoji ? SegoeUiEmoji : SegoeUi };
        if (isEmoji) run.FontSize = 18;
        if (weight.HasValue) run.FontWeight = weight.Value;
        target.Add(run);
    }
}
