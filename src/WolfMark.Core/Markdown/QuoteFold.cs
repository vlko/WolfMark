namespace WolfMark.Core.Markdown;

/// <summary>
/// A long block quote, folded when shown (M13-08): its first <see cref="ShownLines"/> lines stay, the rest waits
/// behind one row that opens it. Only how the note is shown – the file is plain Markdown and keeps every line. A
/// quote is a run of lines that start with <c>&gt;</c> (as the lexer sees them: not in code or front matter); it
/// folds when at least <see cref="MinHidden"/> lines would be hidden – a row that hides one line saves nothing.
/// The same rule in Kotlin (<c>QuoteFolds.kt</c>), held together by <c>testdata/quote-folds.json</c>.
/// </summary>
public sealed record QuoteFold(int FirstLine, int LineCount)
{
    public const int ShownLines = 3;

    public const int MinHidden = 2;

    public int LastLine => FirstLine + LineCount - 1;

    /// <summary>The first line that is not shown while folded; the row that opens the fold stands in its place.</summary>
    public int FirstHidden => FirstLine + ShownLines;

    public int HiddenCount => LineCount - ShownLines;

    public bool Contains(int line) => line >= FirstLine && line <= LastLine;

    /// <summary>A line that is not shown while folded.</summary>
    public bool Hides(int line) => line >= FirstHidden && line <= LastLine;

    /// <summary>The folds of a document, in order. <paramref name="isQuote"/>: <see cref="IsQuoteLine"/> of the line's tokens.</summary>
    public static List<QuoteFold> Find(int lineCount, Func<int, bool> isQuote)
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
                folds.Add(new QuoteFold(line, count));
            }

            line = last;
        }

        return folds;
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

        return Find(lines.Count, i => quote[i]);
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
