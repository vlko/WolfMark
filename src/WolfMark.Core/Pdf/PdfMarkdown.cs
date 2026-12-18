using System.Globalization;
using System.Text;
using WolfMark.Core.Markdown;

namespace WolfMark.Core.Pdf;

/// <summary>The fonts a document is set in.</summary>
public sealed record PdfFontSet(PdfFont Regular, PdfFont Italic, PdfFont Bold, PdfFont Mono);

/// <summary>Sizes (points) and colours of the text of an exported note: the light theme, for paper.</summary>
public sealed record PdfMarkdownStyle
{
    public double FontSize { get; init; } = 10.5;

    /// <summary>The height of a row of text, in font sizes.</summary>
    public double Leading { get; init; } = 1.42;

    public PdfColor Ink { get; init; } = new(0x22, 0x22, 0x22);

    public PdfColor Muted { get; init; } = new(0x77, 0x77, 0x77);

    public PdfColor Quote { get; init; } = new(0x4A, 0x4A, 0x4A);

    public PdfColor Link { get; init; } = new(0x1F, 0x5F, 0xBF);

    public PdfColor Rule { get; init; } = new(0xC9, 0xC9, 0xC6);

    public PdfColor CodeBack { get; init; } = new(0xF2, 0xF2, 0xEF);

    public PdfColor Hashtag { get; init; } = new(0x8A, 0x4B, 0x9E);
}

/// <summary>A row the layout placed: where it is and which line of the text it shows.</summary>
public readonly record struct PdfRow(PdfPage Page, double Top, double Bottom, int Line);

/// <summary>
/// Where the next row goes: a column on the current page, a new page when it does not fit. The column's left edge
/// can be moved (the day page keeps its timeline left of the text).
/// </summary>
public sealed class PdfFlow
{
    public PdfFlow(PdfDocument document, double left, double top, double right, double bottom)
    {
        Document = document;
        Left = left;
        Top = top;
        Right = document.PageWidth - right;
        Bottom = document.PageHeight - bottom;
        Page = document.AddPage();
        Y = top;
    }

    public PdfDocument Document { get; }

    public PdfPage Page { get; private set; }

    /// <summary>The left edge of the column.</summary>
    public double Left { get; set; }

    public double Right { get; }

    public double Width => Right - Left;

    /// <summary>The top of the column on every page.</summary>
    public double Top { get; }

    public double Bottom { get; }

    /// <summary>The top of the next row.</summary>
    public double Y { get; set; }

    /// <summary>Makes room for a row: a new page when it does not fit under what is there. True when it broke the page.</summary>
    public bool Need(double height)
    {
        if (Y + height <= Bottom + 0.01 || Y <= Top + 0.01)
        {
            return false;
        }

        Page = Document.AddPage();
        Y = Top;
        return true;
    }
}

/// <summary>
/// Sets Markdown in a column of a PDF (M9-06, ADR 0025), with the rules the editor shows it by: the lexer's
/// tokens (<see cref="MarkdownLineLexer"/>), the delimiters hidden (<see cref="LinePresentation"/>), a line of the
/// text is a line on paper (wrapped when long). Headings, bold, italic, struck and code text, links (clickable
/// when they lead to the web), lists and tasks, quotes, code blocks, rules, tables and pictures on their own line.
/// Front matter is left out. Every row placed is reported – the day page draws its timeline beside them.
/// </summary>
public sealed class PdfMarkdown(PdfFlow flow, PdfFontSet fonts, PdfMarkdownStyle style)
{
    private const double QuoteStep = 10;
    private const double CellPad = 4;

    private readonly double _lineHeight = style.FontSize * style.Leading;

    /// <summary>The picture behind an image link's address, null when there is none to draw.</summary>
    public Func<string, PdfImageRef?>? ImageOf { get; set; }

    public Action<PdfRow>? RowPlaced { get; set; }

    /// <summary>The row that stands for the hidden lines of a fold; {0} is their number.</summary>
    public string FoldText { get; set; } = "… +{0}";

    public double LineHeight => _lineHeight;

    /// <summary>
    /// Sets <paramref name="count"/> lines from <paramref name="first"/>. <paramref name="state"/>: the lexer's
    /// state before the first of them (<see cref="LineState.DocumentStart"/> for a whole note).
    /// <paramref name="closed"/>: folds whose hidden lines are left out, one row standing for them.
    /// </summary>
    public void Render(IReadOnlyList<string> lines, int first, int count, LineState state, IReadOnlyList<QuoteFold>? closed = null)
    {
        var end = Math.Min(lines.Count, first + count);
        if (first < 0 || first >= end)
        {
            return;
        }

        var tokens = new List<MarkdownToken>[end - first];
        var code = new bool[end - first];
        var fenced = new bool[end - first];
        for (var i = first; i < end; i++)
        {
            var list = new List<MarkdownToken>();
            var stateIn = state;
            state = MarkdownLineLexer.Tokenize(lines[i], stateIn, list);
            tokens[i - first] = list;
            fenced[i - first] = stateIn.Kind == LineStateKind.FencedCode;
            code[i - first] = stateIn.Kind is LineStateKind.FencedCode or LineStateKind.FrontMatter
                || list.Exists(static t => t.Kind is MarkdownTokenKind.CodeFence or MarkdownTokenKind.CodeBlock or MarkdownTokenKind.FrontMatter);
        }

        var tables = MarkdownTable.Find(end - first, i => lines[first + i], i => code[i]);
        var nextTable = 0;
        for (var i = first; i < end; i++)
        {
            var line = lines[i];
            var lineTokens = tokens[i - first];
            var kind = lineTokens.Count > 0 ? lineTokens[0].Kind : (MarkdownTokenKind?)null;
            var isQuote = kind == MarkdownTokenKind.Quote;
            var depth = 0;
            var prefix = isQuote ? MarkdownTable.QuotePrefix(line, out depth) : 0;

            if (closed is not null && QuoteFold.At(closed, i) is { } fold && fold.Hides(i))
            {
                if (i == fold.FirstHidden)
                {
                    var label = Inline(string.Format(CultureInfo.InvariantCulture, FoldText, fold.HiddenCount), [], 0, int.MaxValue, fonts.Regular, style.FontSize, style.Muted);
                    Paragraph(label, depth, depth * QuoteStep, 0, i, _lineHeight, style.FontSize);
                }

                while (nextTable < tables.Count && tables[nextTable].FirstLine + first <= fold.LastLine)
                {
                    nextTable++;
                }

                i = Math.Min(fold.LastLine, end - 1);
                continue;
            }

            if (nextTable < tables.Count && tables[nextTable].FirstLine + first == i)
            {
                var table = tables[nextTable++];
                Table(lines, first, table, depth);
                i = first + table.LastLine;
                continue;
            }

            if (kind == MarkdownTokenKind.FrontMatter)
            {
                continue;
            }

            if (kind == MarkdownTokenKind.CodeFence)
            {
                var top = Place(4, i);
                flow.Page.FillRect(flow.Left, top, flow.Width, 4, style.CodeBack);
                continue;
            }

            if (kind == MarkdownTokenKind.CodeBlock || fenced[i - first])
            {
                CodeLine(line, i);
                continue;
            }

            if (line.AsSpan(prefix).Trim().IsEmpty)
            {
                var top = Place(_lineHeight * 0.55, i);
                QuoteBars(depth, top, _lineHeight * 0.55);
                continue;
            }

            var indent = depth * QuoteStep;
            var ink = isQuote ? style.Quote : style.Ink;
            var heading = lineTokens.Find(static t => t.Kind is >= MarkdownTokenKind.Heading1 and <= MarkdownTokenKind.Heading6);
            if (heading.Length > 0)
            {
                var level = heading.Kind - MarkdownTokenKind.Heading1 + 1;
                var size = style.FontSize * level switch { 1 => 1.6, 2 => 1.36, 3 => 1.18, 4 => 1.08, _ => 1 };
                var glyphs = Inline(line, lineTokens, prefix, line.Length, fonts.Bold, size, ink, bold: true);
                Paragraph(glyphs, depth, indent, level <= 3 ? size * 0.35 : 0, i, size * 1.32, size);
                continue;
            }

            if (kind == MarkdownTokenKind.HorizontalRule)
            {
                var top = Place(_lineHeight, i);
                flow.Page.Line(flow.Left + indent, top + (_lineHeight / 2), flow.Right, top + (_lineHeight / 2), 0.7, style.Rule);
                continue;
            }

            if (MarkdownImageBlock.IsImageLine(line.AsSpan(prefix)) && MarkdownImageLink.TryParse(line.AsSpan(prefix).Trim(), out _, out var url)
                && ImageOf?.Invoke(url) is { } image)
            {
                Picture(image, depth, indent, i);
                continue;
            }

            var marker = lineTokens.Find(static t => t.Kind == MarkdownTokenKind.ListMarker);
            if (marker.Length > 0 && marker.Start >= prefix && marker.End <= line.Length)
            {
                ListItem(line, lineTokens, marker, prefix, depth, i, ink);
                continue;
            }

            Paragraph(Inline(line, lineTokens, prefix, line.Length, fonts.Regular, style.FontSize, ink), depth, indent, 0, i, _lineHeight, style.FontSize);
        }
    }

    /// <summary>A row of plain text in the column (not Markdown): what the caller says itself.</summary>
    public void PlainRow(string text, PdfFont font, double size, PdfColor color, int line, double indent = 0) =>
        Paragraph(Inline(text, [], 0, int.MaxValue, font, size, color), 0, indent, 0, line, size * style.Leading, size);

    /// <summary>Places a row of a height: on a new page when it does not fit. Returns its top.</summary>
    public double Place(double height, int line)
    {
        flow.Need(height);
        var top = flow.Y;
        flow.Y += height;
        RowPlaced?.Invoke(new PdfRow(flow.Page, top, top + height, line));
        return top;
    }

    private void QuoteBars(int depth, double top, double height)
    {
        for (var d = 0; d < depth; d++)
        {
            flow.Page.FillRect(flow.Left + (d * QuoteStep) + 1, top, 2, height, style.Rule);
        }
    }

    private void ListItem(string line, List<MarkdownToken> lineTokens, MarkdownToken marker, int prefix, int depth, int index, PdfColor ink)
    {
        var size = style.FontSize;
        var space = fonts.Regular.Font.WidthOf(' ', size);
        var leading = 0;
        for (var c = prefix; c < marker.Start; c++)
        {
            leading += line[c] == '\t' ? 4 : 1;
        }

        var indent = (depth * QuoteStep) + (leading * space * 1.6);
        var task = lineTokens.Find(static t => t.Kind is MarkdownTokenKind.TaskOpen or MarkdownTokenKind.TaskDone);
        var markerText = line.AsSpan(marker.Start, marker.Length).Trim().ToString();
        var numbered = markerText.Length > 0 && char.IsAsciiDigit(markerText[0]);
        var box = size * 0.78;
        double markerWidth;
        int from;
        if (task.Length > 0)
        {
            markerWidth = box + 5;
            from = task.End;
        }
        else
        {
            markerWidth = numbered ? fonts.Regular.Font.Measure(markerText, size) + space + 1 : size * 0.95;
            from = marker.End;
        }

        var done = task.Length > 0 && task.Kind == MarkdownTokenKind.TaskDone;
        var glyphs = Inline(line, lineTokens, from, line.Length, fonts.Regular, size, done ? style.Muted : ink);
        var x = flow.Left + indent;
        Paragraph(glyphs, depth, indent + markerWidth, 0, index, _lineHeight, size, firstRow: (page, top) =>
        {
            var baseline = top + Baseline(fonts.Regular, size, _lineHeight);
            if (task.Length > 0)
            {
                var boxTop = baseline - box + 0.5;
                page.StrokeRect(x + 0.5, boxTop, box, box, 0.8, done ? style.Muted : ink);
                if (done)
                {
                    page.Line(x + 0.5 + (box * 0.2), boxTop + (box * 0.52), x + 0.5 + (box * 0.42), boxTop + (box * 0.76), 1.1, style.Muted, round: true);
                    page.Line(x + 0.5 + (box * 0.42), boxTop + (box * 0.76), x + 0.5 + (box * 0.82), boxTop + (box * 0.24), 1.1, style.Muted, round: true);
                }
            }
            else if (numbered)
            {
                page.Text(fonts.Regular, size, x, baseline, markerText, style.Muted);
            }
            else
            {
                page.Circle(x + (size * 0.28), baseline - (size * 0.3), size * 0.14, ink);
            }
        });
    }

    private void CodeLine(string line, int index)
    {
        var size = style.FontSize * 0.86;
        var height = size * 1.4;
        var glyphs = new List<Glyph>();
        foreach (var rune in line.Replace("\t", "    ", StringComparison.Ordinal).EnumerateRunes())
        {
            if (rune.Value >= 0x20)
            {
                glyphs.Add(MakeGlyph(rune, fonts.Mono, size, style.Ink, false, false, null));
            }
        }

        var rows = Wrap(glyphs, flow.Width - 12);
        foreach (var (start, end) in rows)
        {
            var top = Place(height, index);
            flow.Page.FillRect(flow.Left, top, flow.Width, height, style.CodeBack);
            DrawRow(glyphs, start, end, flow.Left + 6, top, height, size);
        }
    }

    private void Picture(PdfImageRef image, int depth, double indent, int index)
    {
        var available = flow.Width - indent;
        var maxHeight = (flow.Bottom - flow.Top) * 0.62;
        // A pixel of the screen is 0.75 pt; a picture wider than the column is scaled into it.
        double width = image.Image.ShownWidth * 0.75, height = image.Image.ShownHeight * 0.75;
        var scale = Math.Min(1, Math.Min(available / width, maxHeight / height));
        (width, height) = (width * scale, height * scale);
        var top = Place(height + 6, index);
        QuoteBars(depth, top, height + 6);
        flow.Page.Image(image, flow.Left + indent, top + 3, width, height);
    }

    private void Table(IReadOnlyList<string> lines, int first, MarkdownTable table, int depth)
    {
        var size = style.FontSize * 0.94;
        var rowHeight = size * style.Leading;
        var indent = depth * QuoteStep;
        var columns = table.ColumnCount;
        var cells = new List<Glyph>[table.RowCount][];
        var natural = new double[columns];
        var tokens = new List<MarkdownToken>();
        for (var r = 0; r < table.RowCount; r++)
        {
            var line = lines[first + table.LineOfRow(r)];
            tokens.Clear();
            MarkdownLineLexer.Tokenize(line, LineState.Normal, tokens);
            var ranges = MarkdownTable.Cells(line);
            cells[r] = new List<Glyph>[columns];
            for (var c = 0; c < columns; c++)
            {
                var (start, length) = c < ranges.Length ? ranges[c] : (line.Length, 0);
                var glyphs = Inline(line, tokens, start, start + length, r == 0 ? fonts.Bold : fonts.Regular, size, style.Ink, bold: r == 0, table: true);
                cells[r][c] = glyphs;
                natural[c] = Math.Max(natural[c], Width(glyphs, 0, glyphs.Count) + (2 * CellPad) + 1);
            }
        }

        var available = flow.Width - indent;
        var widths = MarkdownTable.FitColumns(natural, available, 34);
        var total = widths.Sum();
        if (total > available)
        {
            for (var c = 0; c < columns; c++)
            {
                widths[c] *= available / total; // more columns than the page has room for at the least width
            }
        }

        for (var r = 0; r < table.RowCount; r++)
        {
            var wrapped = new List<(int Start, int End)>[columns];
            var rows = 1;
            for (var c = 0; c < columns; c++)
            {
                wrapped[c] = Wrap(cells[r][c], Math.Max(4, widths[c] - (2 * CellPad)));
                rows = Math.Max(rows, wrapped[c].Count);
            }

            var height = (rows * rowHeight) + 4;
            var line = first + table.LineOfRow(r);
            var top = Place(height, line);
            QuoteBars(depth, top, height);
            var x = flow.Left + indent;
            for (var c = 0; c < columns; c++)
            {
                if (r == 0)
                {
                    flow.Page.FillRect(x, top, widths[c], height, style.CodeBack);
                }

                flow.Page.StrokeRect(x, top, widths[c], height, 0.5, style.Rule);
                for (var k = 0; k < wrapped[c].Count; k++)
                {
                    var (start, end) = wrapped[c][k];
                    var free = widths[c] - (2 * CellPad) - Width(cells[r][c], start, TrimEnd(cells[r][c], start, end));
                    var offset = table.Aligns[c] switch { TableAlign.Right => Math.Max(0, free), TableAlign.Center => Math.Max(0, free / 2), _ => 0 };
                    DrawRow(cells[r][c], start, end, x + CellPad + offset, top + 2 + (k * rowHeight), rowHeight, size);
                }

                x += widths[c];
            }
        }
    }

    /// <summary>Wrapped rows of inline text, each placed and drawn; <paramref name="firstRow"/> draws beside the first one (a list's marker).</summary>
    private void Paragraph(List<Glyph> glyphs, int depth, double indent, double spaceAbove, int line, double lineHeight, double size, Action<PdfPage, double>? firstRow = null)
    {
        var rows = Wrap(glyphs, Math.Max(20, flow.Width - indent));
        for (var r = 0; r < rows.Count; r++)
        {
            var above = r == 0 ? spaceAbove : 0;
            var top = Place(lineHeight + above, line);
            QuoteBars(depth, top, lineHeight + above);
            if (r == 0)
            {
                firstRow?.Invoke(flow.Page, top + above);
            }

            DrawRow(glyphs, rows[r].Start, rows[r].End, flow.Left + indent, top + above, lineHeight, size);
        }
    }

    private static double Baseline(PdfFont font, double size, double lineHeight)
    {
        var f = font.Font;
        double ascent = f.Ascent * size / f.UnitsPerEm, descent = -f.Descent * size / f.UnitsPerEm;
        return ((lineHeight - (ascent + descent)) / 2) + ascent;
    }

    private void DrawRow(List<Glyph> glyphs, int start, int end, double x, double top, double lineHeight, double size)
    {
        end = TrimEnd(glyphs, start, end);
        var baseline = top + Baseline(fonts.Regular, size, lineHeight);
        var page = flow.Page;
        var text = new StringBuilder();
        for (var i = start; i < end;)
        {
            var g = glyphs[i];
            var run = i;
            double width = 0;
            text.Clear();
            while (run < end && glyphs[run] is var next && ReferenceEquals(next.Font, g.Font) && next.Size == g.Size && next.Color == g.Color
                && next.Strike == g.Strike && next.Code == g.Code && next.Link == g.Link)
            {
                text.Append(next.Text);
                width += next.Width;
                run++;
            }

            if (g.Code)
            {
                page.FillRect(x - 1, top + (lineHeight * 0.12), width + 2, lineHeight * 0.78, style.CodeBack);
            }

            page.Text(g.Font, g.Size, x, baseline, text.ToString(), g.Color);
            if (g.Strike)
            {
                page.Line(x, baseline - (g.Size * 0.27), x + width, baseline - (g.Size * 0.27), 0.6, g.Color);
            }

            if (g.Link is not null)
            {
                page.Link(x, top, width, lineHeight, g.Link);
            }

            x += width;
            i = run;
        }
    }

    private static int TrimEnd(List<Glyph> glyphs, int start, int end)
    {
        while (end > start && glyphs[end - 1].IsSpace)
        {
            end--;
        }

        return end;
    }

    private static double Width(List<Glyph> glyphs, int start, int end)
    {
        double width = 0;
        for (var i = start; i < end; i++)
        {
            width += glyphs[i].Width;
        }

        return width;
    }

    /// <summary>Greedy rows: broken after a space, a word longer than the row inside it. Always at least one row.</summary>
    private static List<(int Start, int End)> Wrap(List<Glyph> glyphs, double width)
    {
        var rows = new List<(int Start, int End)>();
        int start = 0, lastBreak = -1;
        double x = 0, atBreak = 0;
        for (var i = 0; i < glyphs.Count; i++)
        {
            var g = glyphs[i];
            if (x + g.Width > width && i > start && !g.IsSpace)
            {
                var cut = lastBreak > start ? lastBreak : i;
                rows.Add((start, cut));
                x -= lastBreak > start ? atBreak : x;
                start = cut;
                lastBreak = -1;
            }

            x += g.Width;
            if (g.IsSpace)
            {
                lastBreak = i + 1;
                atBreak = x;
            }
        }

        rows.Add((start, glyphs.Count));
        return rows;
    }

    /// <summary>
    /// The shown characters of a part of a line (source columns), each with its font, colour and what it leads to.
    /// </summary>
    private List<Glyph> Inline(string line, IReadOnlyList<MarkdownToken> lineTokens, int from, int to, PdfFont font, double size, PdfColor ink, bool bold = false, bool table = false)
    {
        var shown = LinePresentation.Create(line, lineTokens, hideSyntax: true);
        var text = shown.Text;
        var first = shown.ToShown(Math.Clamp(from, 0, line.Length));
        var last = shown.ToShown(Math.Clamp(to, 0, line.Length));
        var flags = new Flag[text.Length];
        foreach (var t in shown.Tokens)
        {
            var flag = t.Kind switch
            {
                MarkdownTokenKind.Strong => Flag.Bold,
                MarkdownTokenKind.Emphasis => Flag.Italic,
                MarkdownTokenKind.Strikethrough => Flag.Strike,
                MarkdownTokenKind.InlineCode => Flag.Code,
                MarkdownTokenKind.LinkText or MarkdownTokenKind.AutoLink or MarkdownTokenKind.WikiLink or MarkdownTokenKind.Image => Flag.Link,
                MarkdownTokenKind.Hashtag => Flag.Hashtag,
                _ => Flag.None,
            };
            if (flag == Flag.None)
            {
                continue;
            }

            for (var c = Math.Max(0, t.Start); c < Math.Min(text.Length, t.End); c++)
            {
                flags[c] |= flag;
            }
        }

        // Where a link leads: the address after its text, or the address itself.
        string?[]? links = null;
        for (var k = 0; k < lineTokens.Count; k++)
        {
            var t = lineTokens[k];
            string? uri = null;
            if (t.Kind == MarkdownTokenKind.AutoLink && t.End <= line.Length)
            {
                uri = line.Substring(t.Start, t.Length).Trim('<', '>');
            }
            else if (t.Kind == MarkdownTokenKind.LinkText)
            {
                for (var n = k + 1; n < lineTokens.Count; n++)
                {
                    if (lineTokens[n].Kind == MarkdownTokenKind.LinkUrl && lineTokens[n].Start >= t.End && lineTokens[n].End <= line.Length)
                    {
                        uri = line.Substring(lineTokens[n].Start, lineTokens[n].Length).Trim();
                        var space = uri.IndexOf(' ');
                        uri = space > 0 ? uri[..space] : uri;
                        break;
                    }
                }
            }

            if (uri is null || !(uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            links ??= new string?[text.Length];
            for (var c = shown.ToShown(Math.Clamp(t.Start, 0, line.Length)); c < shown.ToShown(Math.Clamp(t.End, 0, line.Length)); c++)
            {
                links[c] = uri;
            }
        }

        var glyphs = new List<Glyph>(Math.Max(0, last - first));
        for (var c = first; c < last;)
        {
            if (!Rune.TryGetRuneAt(text, c, out var rune))
            {
                c++;
                continue;
            }

            var f = flags[c];
            var link = links?[c];
            c += rune.Utf16SequenceLength;
            if (table && rune.Value == '\\' && c < last && text[c] == '|')
            {
                continue; // \| is a pipe inside a cell
            }

            if (rune.Value == '\t')
            {
                rune = new Rune(' ');
            }
            else if (rune.Value < 0x20)
            {
                continue;
            }

            if (glyphs.Count == 0 && rune.Value == ' ')
            {
                continue; // the space after a marker
            }

            var isCode = (f & Flag.Code) != 0;
            var glyphFont = isCode ? fonts.Mono
                : bold || (f & Flag.Bold) != 0 ? fonts.Bold
                : (f & Flag.Italic) != 0 ? fonts.Italic
                : font;
            var color = (f & Flag.Link) != 0 ? style.Link : (f & Flag.Hashtag) != 0 ? style.Hashtag : ink;
            glyphs.Add(MakeGlyph(rune, glyphFont, isCode ? size * 0.9 : size, color, (f & Flag.Strike) != 0, isCode, link));
        }

        return glyphs;
    }

    /// <summary>A character in a font that has it: the asked one, else the code font, else the text font (their "missing" box at worst).</summary>
    private Glyph MakeGlyph(Rune rune, PdfFont font, double size, PdfColor color, bool strike, bool code, string? link)
    {
        if (!font.Font.Has(rune.Value))
        {
            font = fonts.Mono.Font.Has(rune.Value) ? fonts.Mono : fonts.Regular.Font.Has(rune.Value) ? fonts.Regular : font;
        }

        return new Glyph(rune.ToString(), font, size, font.Font.WidthOf(rune.Value, size), color, strike, code, link, rune.Value == ' ');
    }

    [Flags]
    private enum Flag : byte
    {
        None = 0,
        Bold = 1,
        Italic = 2,
        Strike = 4,
        Code = 8,
        Link = 16,
        Hashtag = 32,
    }

    private sealed record Glyph(string Text, PdfFont Font, double Size, double Width, PdfColor Color, bool Strike, bool Code, string? Link, bool IsSpace);
}
