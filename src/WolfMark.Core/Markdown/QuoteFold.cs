namespace WolfMark.Core.Markdown;

/// <summary>
/// A long block quote, folded when shown (M13-08): its first <see cref="ShownLines"/> lines stay, the rest waits
/// behind one row that opens it. Only how the note is shown – the file is plain Markdown and keeps every line. A
/// quote is a run of lines that start with <c>&gt;</c> (as the lexer sees them: not in code or front matter); it
/// folds when at least <see cref="MinHidden"/> lines would be hidden – a row that hides one line saves nothing.
/// A table is never cut: one that would cross the edge is hidden whole, or – when the quote starts with it – shown
/// whole (<see cref="ShownCount"/>). The same rule in Kotlin (<c>QuoteFolds.kt</c>), held together by <c>testdata/quote-folds.json</c>.
/// </summary>
public sealed record QuoteFold(int FirstLine, int LineCount, int ShownCount = QuoteFold.ShownLines)
{
    public const int ShownLines = 3;

    public const int MinHidden = 2;

    public int LastLine => FirstLine + LineCount - 1;

    /// <summary>The first line that is not shown while folded; the row that opens the fold stands in its place.</summary>
    public int FirstHidden => FirstLine + ShownCount;

    public int HiddenCount => LineCount - ShownCount;

    public bool Contains(int line) => line >= FirstLine && line <= LastLine;

    /// <summary>A line that is not shown while folded.</summary>
    public bool Hides(int line) => line >= FirstHidden && line <= LastLine;

    /// <summary>
    /// The folds of a document, in order. <paramref name="isQuote"/>: <see cref="IsQuoteLine"/> of the line's tokens;
    /// <paramref name="lineText"/>: the line's text, to find the tables a fold must not cut.
    /// </summary>
    public static List<QuoteFold> Find(int lineCount, Func<int, bool> isQuote, Func<int, string> lineText)
    {
        var folds = new List<QuoteFold>();
        for (var line = 0; line < lineCount; line++)
        {
            if (!isQuote(line))
            {
                continue;
            }

            var last = line;
            while (last + 1 < lineCount && isQuote(last + 1))
            {
                last++;
            }

            var count = last - line + 1;
            if (count >= ShownLines + MinHidden)
            {
                var shown = Shown(line, last, lineText);
                if (count - shown >= MinHidden)
                {
                    folds.Add(new QuoteFold(line, count, shown));
                }
            }

            line = last;
        }

        return folds;
    }

    /// <summary>How many lines of the quote [first, last] stay shown: <see cref="ShownLines"/>, moved off a table that would be cut.</summary>
    private static int Shown(int first, int last, Func<int, string> lineText)
    {
        var edge = first + ShownLines; // the first hidden line
        for (var line = first; line < edge && line < last; line++)
        {
            var header = lineText(line);
            if (!header.Contains('|') || !MarkdownTable.TryParseDelimiter(lineText(line + 1), out var aligns) || MarkdownTable.CountCells(header) != aligns.Length)
            {
                continue;
            }

            MarkdownTable.QuotePrefix(header, out var depth);
            if (Depth(lineText(line + 1)) != depth)
            {
                continue;
            }

            var end = line + 1;
            while (end + 1 <= last && MarkdownTable.IsRow(lineText(end + 1)) && Depth(lineText(end + 1)) == depth)
            {
                end++;
            }

            if (end >= edge)
            {
                return line == first ? end - first + 1 : line - first;
            }

            line = end;
        }

        return ShownLines;
    }

    private static int Depth(string line)
    {
        MarkdownTable.QuotePrefix(line, out var depth);
        return depth;
    }

    /// <summary>The folds of a text given as lines, lexed from the start of a document.</summary>
    public static List<QuoteFold> Find(IReadOnlyList<string> lines)
    {
        var quote = new bool[lines.Count];
        var tokens = new List<MarkdownToken>();
        var state = LineState.DocumentStart;
        for (var i = 0; i < lines.Count; i++)
        {
            tokens.Clear();
            state = MarkdownLineLexer.Tokenize(lines[i], state, tokens);
            quote[i] = IsQuoteLine(tokens);
        }

        return Find(lines.Count, i => quote[i], i => lines[i]);
    }

    /// <summary>A line of a block quote: the lexer's first token of it is the quote over the whole line.</summary>
    public static bool IsQuoteLine(IReadOnlyList<MarkdownToken> tokens) => tokens.Count > 0 && tokens[0].Kind == MarkdownTokenKind.Quote;

    /// <summary>The fold holding a line, among folds in document order.</summary>
    public static QuoteFold? At(IReadOnlyList<QuoteFold> folds, int line)
    {
        int lo = 0, hi = folds.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var fold = folds[mid];
            if (line < fold.FirstLine)
            {
                hi = mid - 1;
            }
            else if (line > fold.LastLine)
            {
                lo = mid + 1;
            }
            else
            {
                return fold;
            }
        }

        return null;
    }
}
