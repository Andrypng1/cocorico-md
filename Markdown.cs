using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cocorico
{
    static class Markdown
    {
        static readonly Brush Ink = App.ThemeBrush("Ink");
        static readonly Brush Soft = App.ThemeBrush("ControlSurface");

        static Brush ColorBrush(string value)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }

        static void Write(InlineCollection target, string text)
        {
            var pattern = new Regex(@"`([^`]+)`|\*\*(.+?)\*\*|__(.+?)__|(?<!\*)\*([^*]+)\*|(?<!\w)_([^_]+)_(?!\w)|!?\[([^\]]+)\]\(([^)]+)\)");
            int start = 0;
            foreach (Match match in pattern.Matches(text))
            {
                if (match.Index > start) target.Add(new Run(text.Substring(start, match.Index - start)));
                if (match.Groups[1].Success)
                    target.Add(new Run(match.Groups[1].Value) { FontFamily = App.CodeFont, Background = Soft });
                else if (match.Groups[2].Success || match.Groups[3].Success)
                    target.Add(new Bold(new Run(match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value)));
                else if (match.Groups[4].Success || match.Groups[5].Success)
                    target.Add(new Italic(new Run(match.Groups[4].Success ? match.Groups[4].Value : match.Groups[5].Value)));
                else
                {
                    Uri uri;
                    if (Uri.TryCreate(match.Groups[7].Value, UriKind.Absolute, out uri) &&
                        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    {
                        var link = new Hyperlink(new Run(match.Groups[6].Value)) { Foreground = ColorBrush("#CBAAFF"),
                            NavigateUri = uri, ToolTip = uri.AbsoluteUri };
                        link.RequestNavigate += (sender, args) =>
                        {
                            try { System.Diagnostics.Process.Start(args.Uri.AbsoluteUri); }
                            catch (System.ComponentModel.Win32Exception error)
                            { MessageBox.Show(error.Message, "Cocorico MD"); }
                            args.Handled = true;
                        };
                        target.Add(link);
                    }
                    else
                        target.Add(new Run(match.Groups[6].Value) { Foreground = ColorBrush("#CBAAFF"), ToolTip = match.Groups[7].Value });
                }
                start = match.Index + match.Length;
            }
            if (start < text.Length) target.Add(new Run(text.Substring(start)));
        }

        static string[] Cells(string row)
        {
            return Regex.Split(row.Trim().Trim('|'), @"(?<!\\)\|")
                .Select(cell => cell.Trim().Replace("\\|", "|")).ToArray();
        }

        static void AddTableRow(TableRowGroup rows, string[] values, int width, bool header)
        {
            var row = new TableRow { Background = header ? Soft : Brushes.Transparent };
            rows.Rows.Add(row);
            for (int column = 0; column < width; column++)
            {
                var content = new Paragraph { Margin = new Thickness(0), FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal };
                if (column < values.Length) Write(content.Inlines, values[column]);
                row.Cells.Add(new TableCell(content) { Padding = new Thickness(8, 4, 8, 4),
                    BorderBrush = ColorBrush("#3F3D48"), BorderThickness = new Thickness(0, 0, 0, 1) });
            }
        }

        public static FlowDocument Render(string body)
        {
            var document = new FlowDocument { FontFamily = App.InterfaceFont, FontSize = 15,
                Foreground = Ink, PagePadding = new Thickness(26, 18, 26, 24), LineHeight = 23 };
            string[] lines = body.Replace("\r\n", "\n").Split('\n');
            List list = null;
            Paragraph paragraph = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                Match bullet = Regex.Match(line, @"^\s*(?:([-+*])|(\d+)[.)])\s+(.+)$");
                if (bullet.Success)
                {
                    paragraph = null;
                    TextMarkerStyle marker = bullet.Groups[1].Success ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal;
                    if (list == null || list.MarkerStyle != marker)
                    {
                        list = new List { MarkerStyle = marker, Margin = new Thickness(0, 4, 0, 11) };
                        int first;
                        if (marker == TextMarkerStyle.Decimal && Int32.TryParse(bullet.Groups[2].Value, out first))
                            list.StartIndex = Math.Max(1, first);
                        document.Blocks.Add(list);
                    }
                    var item = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                    Write(item.Inlines, bullet.Groups[3].Value);
                    list.ListItems.Add(new ListItem(item));
                    continue;
                }
                list = null;

                if (trimmed.Length == 0) { paragraph = null; continue; }
                if (line.Contains("|") && i + 1 < lines.Length && lines[i + 1].Contains("|"))
                {
                    string[] headings = Cells(line), delimiter = Cells(lines[i + 1]);
                    if (headings.Length == delimiter.Length && delimiter.All(cell => Regex.IsMatch(cell, @"^:?-{3,}:?$")))
                    {
                        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 6, 0, 12) };
                        var rows = new TableRowGroup();
                        table.RowGroups.Add(rows);
                        for (int column = 0; column < headings.Length; column++) table.Columns.Add(new TableColumn());
                        AddTableRow(rows, headings, headings.Length, true);
                        i++;
                        while (i + 1 < lines.Length && lines[i + 1].Contains("|"))
                            AddTableRow(rows, Cells(lines[++i]), headings.Length, false);
                        document.Blocks.Add(table);
                        paragraph = null;
                        continue;
                    }
                }
                Match fence = Regex.Match(trimmed, @"^(`{3,}|~{3,})");
                Match heading = Regex.Match(line, @"^(#{1,6})\s+(.+?)\s*#*\s*$");
                if (fence.Success)
                {
                    var code = new System.Text.StringBuilder();
                    string delimiter = fence.Value;
                    while (i + 1 < lines.Length)
                    {
                        string next = lines[++i];
                        if (next.Trim().StartsWith(delimiter) && next.Trim().All(c => c == delimiter[0])) break;
                        if (code.Length > 0) code.AppendLine();
                        code.Append(next);
                    }
                    document.Blocks.Add(new Paragraph(new Run(code.ToString())) { Background = Soft,
                        FontFamily = App.CodeFont, FontSize = 13.5, Padding = new Thickness(12),
                        Margin = new Thickness(0, 5, 0, 12) });
                    paragraph = null;
                }
                else if (heading.Success)
                {
                    int level = heading.Groups[1].Length;
                    var title = new Paragraph { FontSize = level == 1 ? 28 : level == 2 ? 21 : 17,
                        FontWeight = FontWeights.SemiBold, LineHeight = Double.NaN, Margin = new Thickness(0, 10, 0, 6) };
                    Write(title.Inlines, heading.Groups[2].Value);
                    document.Blocks.Add(title);
                    paragraph = null;
                }
                else if (Regex.IsMatch(trimmed, @"^(?:-{3,}|\*{3,}|_{3,})$"))
                {
                    document.Blocks.Add(new Paragraph { BorderThickness = new Thickness(0, 0, 0, 1),
                        BorderBrush = ColorBrush("#504E59"), FontSize = 1, LineHeight = 1, Margin = new Thickness(0, 9, 0, 9) });
                    paragraph = null;
                }
                else if (trimmed.StartsWith(">"))
                {
                    var quote = new Paragraph { Background = Soft, Padding = new Thickness(10, 5, 10, 5),
                        Margin = new Thickness(0, 5, 0, 8) };
                    Write(quote.Inlines, trimmed.Substring(1).TrimStart());
                    document.Blocks.Add(quote);
                    paragraph = null;
                }
                else
                {
                    if (paragraph == null)
                    {
                        paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 9) };
                        document.Blocks.Add(paragraph);
                    }
                    if (paragraph.Inlines.Count > 0) paragraph.Inlines.Add(new Run(" "));
                    Write(paragraph.Inlines, trimmed);
                    if (line.EndsWith("  ")) paragraph.Inlines.Add(new LineBreak());
                }
            }
            return document;
        }
    }
}

