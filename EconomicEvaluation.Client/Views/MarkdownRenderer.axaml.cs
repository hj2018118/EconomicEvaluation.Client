using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace EconomicEvaluation.Client.Views;

public partial class MarkdownRenderer : UserControl
{
    private StackPanel? _contentPanel;

    public static readonly StyledProperty<string> MarkdownTextProperty =
        AvaloniaProperty.Register<MarkdownRenderer, string>(nameof(MarkdownText), string.Empty);

    public string MarkdownText
    {
        get => GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public MarkdownRenderer()
    {
        InitializeComponent();
        PropertyChanged += MarkdownRenderer_PropertyChanged;
    }

    private void MarkdownRenderer_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == MarkdownTextProperty)
        {
            UpdateContent();
        }
    }

    private void InitializeComponent()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        _contentPanel = this.FindControl<StackPanel>("ContentPanel");
    }

    private void UpdateContent()
    {
        if (_contentPanel == null || string.IsNullOrEmpty(MarkdownText))
            return;

        _contentPanel.Children.Clear();
        RenderMarkdown(MarkdownText);
    }

    private void RenderMarkdown(string markdown)
    {
        if (_contentPanel == null)
            return;

        var lines = markdown.Split('\n');
        bool inCodeBlock = false;

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrEmpty(line))
            {
                _contentPanel.Children.Add(new TextBlock { Height = 8 });
                continue;
            }

            var trimmedLine = line.TrimStart();

            if (trimmedLine.StartsWith("# "))
            {
                RenderHeading1(trimmedLine.Substring(2));
            }
            else if (trimmedLine.StartsWith("## "))
            {
                RenderHeading2(trimmedLine.Substring(3));
            }
            else if (trimmedLine.StartsWith("### "))
            {
                RenderHeading3(trimmedLine.Substring(4));
            }
            else if (trimmedLine.StartsWith("#### "))
            {
                RenderHeading4(trimmedLine.Substring(5));
            }
            else if (!inCodeBlock && TryRenderPipeTable(lines, ref i))
            {
            }
            else if (!inCodeBlock && IsHorizontalRule(trimmedLine))
            {
                RenderHorizontalRule();
            }
            else if (!inCodeBlock && trimmedLine.StartsWith("> "))
            {
                RenderBlockQuote(trimmedLine.Substring(2));
            }
            else if (trimmedLine.StartsWith("- "))
            {
                var level = GetIndentLevel(line);
                RenderBulletPoint(trimmedLine.Substring(2), level);
            }
            else if (trimmedLine.StartsWith("1. ") || IsOrderedList(trimmedLine))
            {
                var match = System.Text.RegularExpressions.Regex.Match(trimmedLine, @"^(\d+)\.\s");
                if (match.Success)
                {
                    int num = int.Parse(match.Groups[1].Value);
                    string text = trimmedLine.Substring(match.Length);
                    var level = GetIndentLevel(line);
                    RenderOrderedList(text, num, level);
                }
                else
                {
                    RenderParagraph(line);
                }
            }
            else if (trimmedLine.StartsWith("**") && trimmedLine.EndsWith("**"))
            {
                var innerLength = trimmedLine.Length - 4;
                if (innerLength >= 0)
                    RenderBoldParagraph(trimmedLine.Substring(2, innerLength));
                else
                    RenderParagraph(line);
            }
            else if (trimmedLine.StartsWith("*") && trimmedLine.EndsWith("*"))
            {
                var innerLength = trimmedLine.Length - 2;
                if (innerLength >= 0)
                    RenderItalicParagraph(trimmedLine.Substring(1, innerLength));
                else
                    RenderParagraph(line);
            }
            else if (trimmedLine.StartsWith("```"))
            {
                inCodeBlock = !inCodeBlock;
            }
            else if (inCodeBlock)
            {
                RenderCodeBlock(line);
            }
            else
            {
                RenderParagraph(line);
            }
        }
    }

    private static int GetIndentLevel(string line)
    {
        if (string.IsNullOrEmpty(line))
            return 0;

        int spaces = 0;
        foreach (var ch in line)
        {
            if (ch == ' ')
                spaces++;
            else if (ch == '\t')
                spaces += 4;
            else
                break;
        }

        return Math.Max(0, spaces / 4);
    }

    private bool IsOrderedList(string line)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(line, @"^\d+\.\s");
    }

    private static bool IsHorizontalRule(string trimmedLine)
    {
        var t = trimmedLine.Trim();
        return t is "---" or "***" or "___";
    }

    private void RenderHorizontalRule()
    {
        if (_contentPanel == null) return;

        _contentPanel.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.Parse("#E5E7EB")),
            Margin = new Thickness(0, 10, 0, 10)
        });
    }

    private void RenderBlockQuote(string text)
    {
        if (_contentPanel == null) return;

        var border = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#F9FAFB")),
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 6, 0, 6),
            Padding = new Thickness(10, 8)
        };

        var textBlock = new TextBlock
        {
            FontSize = 12,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };

        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);

        border.Child = textBlock;
        _contentPanel.Children.Add(border);
    }

    private bool TryRenderPipeTable(string[] lines, ref int index)
    {
        if (_contentPanel == null)
            return false;

        var startLine = (lines[index] ?? string.Empty).Trim();
        if (!LooksLikeTableRow(startLine))
            return false;

        if (index + 1 >= lines.Length)
            return false;

        var separatorLine = (lines[index + 1] ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(separatorLine))
            return false;

        var header = ParsePipeRow(startLine);
        var separator = ParsePipeRow(separatorLine);
        if (!IsPipeTableSeparatorRow(separator))
            return false;

        var alignments = separator.Select(ParseAlignment).ToList();

        var dataRows = new List<List<string>> { header };
        string? spillover = null;

        int i = index + 2;
        for (; i < lines.Length; i++)
        {
            var t = (lines[i] ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(t))
                break;
            if (!LooksLikeTableRow(t))
                break;

            var (rowPart, rest) = SplitHeadingSpillover(t);
            if (!LooksLikeTableRow(rowPart))
                break;

            dataRows.Add(ParsePipeRow(rowPart));
            if (!string.IsNullOrWhiteSpace(rest))
            {
                spillover = rest;
                break;
            }
        }

        int columnCount = dataRows.Count == 0 ? 0 : dataRows.Max(r => r.Count);
        if (columnCount <= 0)
            return false;

        if (alignments.Count < columnCount)
        {
            for (int k = alignments.Count; k < columnCount; k++)
                alignments.Add(TextAlignment.Left);
        }

        var columnMaxLens = new int[columnCount];
        for (int r = 0; r < dataRows.Count; r++)
        {
            var row = dataRows[r];
            for (int c = 0; c < columnCount; c++)
            {
                var text = c < row.Count ? row[c] : string.Empty;
                columnMaxLens[c] = Math.Max(columnMaxLens[c], GetVisualLength(text));
            }
        }

        var columnTextMaxWidths = new double[columnCount];
        for (int c = 0; c < columnCount; c++)
            columnTextMaxWidths[c] = EstimateColumnTextMaxWidth(columnMaxLens[c], c == 0);

        var outerBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 8, 0, 8)
        };

        var grid = new Grid();
        for (int c = 0; c < columnCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = c == 0 ? 140 : 80 });

        for (int r = 0; r < dataRows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int r = 0; r < dataRows.Count; r++)
        {
            var row = dataRows[r];
            bool isHeader = r == 0;
            for (int c = 0; c < columnCount; c++)
            {
                var text = c < row.Count ? row[c] : string.Empty;
                var cellBorder = new Border
                {
                    BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
                    BorderThickness = new Thickness(0.5),
                    Background = isHeader ? new SolidColorBrush(Color.Parse("#F3F4F6")) : Brushes.Transparent,
                    Padding = new Thickness(8, 6)
                };

                var cellText = new TextBlock
                {
                    FontSize = 12,
                    FontWeight = isHeader ? (OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold) : FontWeight.Normal,
                    Foreground = Brushes.Black,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = alignments[c],
                    LineHeight = 18,
                    MaxWidth = columnTextMaxWidths[c]
                };
                foreach (var inline in ParseMarkdownInlines(text))
                    cellText.Inlines.Add(inline);

                cellBorder.Child = cellText;
                Grid.SetRow(cellBorder, r);
                Grid.SetColumn(cellBorder, c);
                grid.Children.Add(cellBorder);
            }
        }

        outerBorder.Child = grid;
        _contentPanel.Children.Add(outerBorder);

        if (!string.IsNullOrWhiteSpace(spillover))
            RenderMarkdown(spillover);

        index = string.IsNullOrWhiteSpace(spillover) ? i - 1 : i;
        return true;
    }

    private static bool LooksLikeTableRow(string trimmedLine)
    {
        if (string.IsNullOrWhiteSpace(trimmedLine))
            return false;
        if (!trimmedLine.Contains('|', StringComparison.Ordinal))
            return false;

        var cells = ParsePipeRow(trimmedLine);
        return cells.Count >= 2;
    }

    private static List<string> ParsePipeRow(string line)
    {
        var core = line.Trim();
        if (core.StartsWith("|", StringComparison.Ordinal))
            core = core.Substring(1);
        if (core.EndsWith("|", StringComparison.Ordinal))
            core = core.Substring(0, core.Length - 1);

        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        bool escaped = false;

        foreach (var ch in core)
        {
            if (!escaped && ch == '\\')
            {
                escaped = true;
                continue;
            }

            if (!escaped && ch == '|')
            {
                cells.Add(NormalizeCellText(current.ToString()));
                current.Clear();
                continue;
            }

            current.Append(ch);
            escaped = false;
        }

        cells.Add(NormalizeCellText(current.ToString()));
        return cells;
    }

    private static bool IsPipeTableSeparatorRow(List<string> cells)
    {
        if (cells.Count == 0)
            return false;

        foreach (var cell in cells)
        {
            var t = cell.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(t, @"^:?-{3,}:?$"))
                return false;
        }
        return true;
    }

    private static (string RowPart, string? Spillover) SplitHeadingSpillover(string line)
    {
        var m = System.Text.RegularExpressions.Regex.Match(line, @"(?<!\\)#{1,6}\s");
        if (!m.Success || m.Index <= 0)
            return (line, null);

        if (line.IndexOf('|', m.Index) >= 0)
            return (line, null);

        var rowPart = line.Substring(0, m.Index).TrimEnd();
        var spillover = line.Substring(m.Index).TrimStart();
        if (string.IsNullOrWhiteSpace(rowPart))
            return (line, null);

        return (rowPart, spillover);
    }

    private static TextAlignment ParseAlignment(string separatorCell)
    {
        var t = separatorCell.Trim();
        bool starts = t.StartsWith(":", StringComparison.Ordinal);
        bool ends = t.EndsWith(":", StringComparison.Ordinal);

        if (starts && ends)
            return TextAlignment.Center;
        if (ends)
            return TextAlignment.Right;
        return TextAlignment.Left;
    }

    private static string NormalizeCellText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var t = text.Replace("\r", string.Empty);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<br\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"</p\s*>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<p\s*>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = t.Replace("&nbsp;", " ", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("\\n", "\n", StringComparison.Ordinal);
        return t.Trim();
    }

    private static int GetVisualLength(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        var normalized = NormalizeCellText(text);
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, "<[^>]+>", string.Empty);
        normalized = normalized.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal);

        int len = 0;
        foreach (var ch in normalized)
        {
            if (ch <= 0x007F)
                len += 1;
            else
                len += 2;
        }
        return len;
    }

    private static double EstimateColumnTextMaxWidth(int visualLen, bool isFirstColumn)
    {
        double min = isFirstColumn ? 160 : 96;
        double max = isFirstColumn ? 420 : 260;
        double estimated = visualLen * 10.0;
        return Math.Clamp(estimated, min, max);
    }

    private void RenderHeading1(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 24,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 20, 0, 8),
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderHeading2(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 20,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 16, 0, 6),
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderHeading3(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 16,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
            Foreground = Brushes.DarkSlateGray,
            Margin = new Thickness(12, 12, 0, 4),
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderHeading4(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 14,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            Foreground = Brushes.Gray,
            Margin = new Thickness(24, 8, 0, 4),
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderParagraph(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.Normal,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 4, 0, 4),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderBoldParagraph(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 4, 0, 4),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderItalicParagraph(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            FontStyle = FontStyle.Italic,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 4, 0, 4),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);
        _contentPanel.Children.Add(textBlock);
    }

    private void RenderBulletPoint(string text, int level)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            Foreground = Brushes.Black,
            Margin = new Thickness(level * 24, 2, 0, 2),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };

        var bullet = new Run("● ");
        bullet.Foreground = Brushes.Black;
        bullet.FontSize = 12;

        textBlock.Inlines.Add(bullet);
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);

        _contentPanel.Children.Add(textBlock);
    }

    private void RenderOrderedList(string text, int number, int level)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            FontSize = 12,
            Foreground = Brushes.Black,
            Margin = new Thickness(12 + level * 24, 2, 0, 2),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };

        var numberRun = new Run($"{number}. ");
        numberRun.Foreground = Brushes.Black;
        numberRun.FontSize = 12;
        numberRun.FontWeight = FontWeight.Normal;

        textBlock.Inlines.Add(numberRun);
        foreach (var inline in ParseMarkdownInlines(text))
            textBlock.Inlines.Add(inline);

        _contentPanel.Children.Add(textBlock);
    }

    private void RenderCodeBlock(string text)
    {
        if (_contentPanel == null) return;

        var textBlock = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontFamily = new FontFamily("Consolas, Monaco, fonts:EconomicEvaluation#Alibaba PuHuiTi 3.0 55 Regular, fonts:EconomicEvaluation#Noto Color Emoji, monospace"),
            Foreground = Brushes.DarkGreen,
            Background = Brushes.LightGray,
            Margin = new Thickness(24, 2, 0, 2),
            Padding = new Thickness(8, 4),
            TextWrapping = TextWrapping.Wrap
        };
        _contentPanel.Children.Add(textBlock);
    }

    private static IEnumerable<Inline> ParseMarkdownInlines(string text)
    {
        if (string.IsNullOrEmpty(text))
            yield break;

        text = NormalizeCellText(text);

        int pos = 0;
        while (pos < text.Length)
        {
            if (pos + 1 < text.Length && text[pos] == '*' && text[pos + 1] == '*')
            {
                int end = text.IndexOf("**", pos + 2, StringComparison.Ordinal);
                if (end > pos + 2)
                {
                    var run = new Run(text.Substring(pos + 2, end - pos - 2))
                    {
                        FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold
                    };
                    yield return run;
                    pos = end + 2;
                    continue;
                }
            }

            if (text[pos] == '*')
            {
                int end = text.IndexOf('*', pos + 1);
                if (end > pos + 1)
                {
                    var run = new Run(text.Substring(pos + 1, end - pos - 1)) { FontStyle = FontStyle.Italic };
                    yield return run;
                    pos = end + 1;
                    continue;
                }
            }

            if (text[pos] == '`')
            {
                int end = text.IndexOf('`', pos + 1);
                if (end > pos + 1)
                {
                    var run = new Run(text.Substring(pos + 1, end - pos - 1))
                    {
                        FontFamily = new FontFamily("Consolas, Monaco, fonts:EconomicEvaluation#Alibaba PuHuiTi 3.0 55 Regular, fonts:EconomicEvaluation#Noto Color Emoji, monospace"),
                        Foreground = Brushes.DarkGreen
                    };
                    yield return run;
                    pos = end + 1;
                    continue;
                }
            }

            int next = text.Length;
            int nextBold = text.IndexOf("**", pos, StringComparison.Ordinal);
            if (nextBold >= 0) next = Math.Min(next, nextBold);
            int nextItalic = text.IndexOf('*', pos);
            if (nextItalic >= 0) next = Math.Min(next, nextItalic);
            int nextCode = text.IndexOf('`', pos);
            if (nextCode >= 0) next = Math.Min(next, nextCode);

            if (next == pos)
            {
                yield return new Run(text[pos].ToString());
                pos++;
            }
            else
            {
                yield return new Run(text.Substring(pos, next - pos));
                pos = next;
            }
        }
    }

    public string GetSelectedText()
    {
        return string.Empty;
    }
}
