namespace WolfMark.Core.Markdown;

/// <summary>What a screen reader moves by (UI Automation text units; the ones the editor tells apart).</summary>
public enum TextUnitKind
{
    /// <summary>One character; a surrogate pair is one, the line break is one.</summary>
    Character,

    /// <summary>A word with the white space after it; punctuation is a word of its own; a line starts a word.</summary>
    Word,

    /// <summary>A line of the file with its line break – not a row of a wrapped line (that would need layouts).</summary>
    Line,

    Document,
}

/// <summary>
/// Text units over the document for UI Automation (M4-12, ADR 0023): where a character, word or line starts, and
/// moving a position or a range by them. Offsets are those of <see cref="MarkdownDocumentModel"/> ('\n' is one
/// character). Nothing here needs a layout or allocates: a call costs the lines it walks over.
/// </summary>
public static class TextUnits
{
    /// <summary>The first unit start after <paramref name="offset"/>; the end of the document when there is none.</summary>
    public static int Next(MarkdownDocumentModel doc, int offset, TextUnitKind unit)
    {
        if (doc.LineCount == 0)
        {
            return 0;
        }

        var pos = Pos.At(doc, offset);
        return pos.Next(doc, unit) ? pos.Offset(doc) : doc.Length;
    }

    /// <summary>The last unit start before <paramref name="offset"/>; 0 when there is none.</summary>
    public static int Previous(MarkdownDocumentModel doc, int offset, TextUnitKind unit)
    {
        if (doc.LineCount == 0)
        {
            return 0;
        }

        var pos = Pos.At(doc, offset);
        return pos.Previous(doc, unit) ? pos.Offset(doc) : 0;
    }

    /// <summary>The unit <paramref name="offset"/> stands in; at the very end of the text the last one.</summary>
    public static (int Start, int End) Enclosing(MarkdownDocumentModel doc, int offset, TextUnitKind unit)
    {
        if (doc.LineCount == 0 || doc.Length == 0)
        {
            return (0, 0);
        }

        if (unit == TextUnitKind.Document)
        {
            return (0, doc.Length);
        }

        var pos = Pos.At(doc, offset);
        if (!pos.IsStart(doc, unit))
        {
            pos.Previous(doc, unit);
        }

        var start = pos.Offset(doc);
        return (start, pos.Next(doc, unit) ? pos.Offset(doc) : doc.Length);
    }

    /// <summary>
    /// Moves a position by <paramref name="count"/> unit starts (negative = back). <c>Moved</c> is how many it
    /// really went, with the sign of the direction – fewer at the ends of the document.
    /// </summary>
    public static (int Offset, int Moved) Move(MarkdownDocumentModel doc, int offset, TextUnitKind unit, int count)
    {
        if (doc.LineCount == 0 || count == 0)
        {
            return (doc.LineCount == 0 ? 0 : Math.Clamp(offset, 0, doc.Length), 0);
        }

        var pos = Pos.At(doc, offset);
        var moved = 0;
        if (count > 0)
        {
            var length = doc.Length;
            while (moved < count && pos.Offset(doc) < length)
            {
                if (!pos.Next(doc, unit))
                {
                    pos = Pos.At(doc, length); // the end of the text ends the last unit
                }

                moved++;
            }
        }
        else
        {
            while (moved > count && pos.Previous(doc, unit))
            {
                moved--;
            }
        }

        return (pos.Offset(doc), moved);
    }

    /// <summary>
    /// Moves a range the way UI Automation asks: a caret (empty range) moves by unit starts and stays a caret; a
    /// range collapses to its start, moves and then spans exactly one unit.
    /// </summary>
    public static (int Start, int End, int Moved) MoveRange(MarkdownDocumentModel doc, int start, int end, TextUnitKind unit, int count)
    {
        if (doc.LineCount == 0)
        {
            return (0, 0, 0);
        }

        start = Math.Clamp(start, 0, doc.Length);
        end = Math.Clamp(end, start, doc.Length);
        if (count == 0)
        {
            return (start, end, 0);
        }

        if (start == end)
        {
            var (caret, steps) = Move(doc, start, unit, count);
            return (caret, caret, steps);
        }

        var from = Enclosing(doc, start, unit).Start;
        var (to, moved) = Move(doc, from, unit, count);
        if (moved == 0)
        {
            return (start, end, 0);
        }

        if (!Pos.At(doc, to).IsStart(doc, unit))
        {
            // The end of the text, where no unit starts: there is nothing to span, so stay on the last one.
            var last = Enclosing(doc, doc.Length, unit);
            return last.Start == from ? (start, end, 0) : (last.Start, last.End, moved - 1);
        }

        var span = Enclosing(doc, to, unit);
        return (span.Start, span.End, moved);
    }

    /// <summary>
    /// Moves one end of a range by unit starts; an end that passes the other takes it along (the range is never
    /// inside out).
    /// </summary>
    public static (int Start, int End, int Moved) MoveEndpoint(MarkdownDocumentModel doc, int start, int end, bool endOfRange, TextUnitKind unit, int count)
    {
        if (doc.LineCount == 0)
        {
            return (0, 0, 0);
        }

        start = Math.Clamp(start, 0, doc.Length);
        end = Math.Clamp(end, start, doc.Length);
        var (to, moved) = Move(doc, endOfRange ? end : start, unit, count);
        return endOfRange
            ? (Math.Min(start, to), to, moved)
            : (to, Math.Max(end, to), moved);
    }

    /// <summary>
    /// First (or, <paramref name="backward"/>, last) occurrence of <paramref name="needle"/> inside
    /// [<paramref name="start"/>, <paramref name="end"/>) of the text; -1 when it is not there.
    /// </summary>
    public static int Find(string text, int start, int end, string needle, bool backward, bool ignoreCase)
    {
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);
        if (needle.Length == 0 || needle.Length > end - start)
        {
            return -1;
        }

        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var span = text.AsSpan(start, end - start);
        var found = backward ? span.LastIndexOf(needle, comparison) : span.IndexOf(needle, comparison);
        return found < 0 ? -1 : start + found;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || char.IsSurrogate(c) || c == '_';

    /// <summary>A word starts at the line start and at a character that is not white space and follows white space or the other kind (letters and digits against punctuation).</summary>
    private static bool IsWordStart(string text, int column)
    {
        if (column == 0)
        {
            return true;
        }

        var c = text[column];
        if (char.IsWhiteSpace(c))
        {
            return false;
        }

        var before = text[column - 1];
        return char.IsWhiteSpace(before) || IsWordChar(before) != IsWordChar(c);
    }

    /// <summary>A position as line and column: walking by units does not search the line again for every step.</summary>
    private struct Pos
    {
        private int _line;
        private int _column;

        public static Pos At(MarkdownDocumentModel doc, int offset)
        {
            offset = Math.Clamp(offset, 0, doc.Length);
            var line = doc.GetLineAtOffset(offset);
            return new Pos { _line = line, _column = offset - doc.GetLineStart(line) };
        }

        public readonly int Offset(MarkdownDocumentModel doc) => doc.GetLineStart(_line) + _column;

        /// <summary>Is a unit starting here? The end of the text starts none (but an empty last line is a line).</summary>
        public readonly bool IsStart(MarkdownDocumentModel doc, TextUnitKind unit)
        {
            var text = doc.GetLineText(_line);
            switch (unit)
            {
                case TextUnitKind.Character:
                    return _column < text.Length
                        ? !(char.IsLowSurrogate(text[_column]) && _column > 0 && char.IsHighSurrogate(text[_column - 1]))
                        : _line + 1 < doc.LineCount;
                case TextUnitKind.Word:
                    return _column == 0 || (_column < text.Length && IsWordStart(text, _column));
                case TextUnitKind.Line:
                    return _column == 0;
                default:
                    return _line == 0 && _column == 0;
            }
        }

        /// <summary>To the next unit start; false (and unmoved) when there is none before the end of the text.</summary>
        public bool Next(MarkdownDocumentModel doc, TextUnitKind unit)
        {
            var text = doc.GetLineText(_line);
            switch (unit)
            {
                case TextUnitKind.Character:
                    if (_column < text.Length)
                    {
                        var step = char.IsHighSurrogate(text[_column]) && _column + 1 < text.Length && char.IsLowSurrogate(text[_column + 1]) ? 2 : 1;
                        if (_column + step < text.Length || _line + 1 < doc.LineCount)
                        {
                            _column += step; // the line break is a character too: the column may be the line's length
                            return true;
                        }

                        return false;
                    }

                    return NextLine(doc);
                case TextUnitKind.Word:
                    for (var i = _column + 1; i < text.Length; i++)
                    {
                        if (IsWordStart(text, i))
                        {
                            _column = i;
                            return true;
                        }
                    }

                    return NextLine(doc);
                case TextUnitKind.Line:
                    return NextLine(doc);
                default:
                    return false;
            }
        }

        /// <summary>To the previous unit start; false (and unmoved) at the start of the text.</summary>
        public bool Previous(MarkdownDocumentModel doc, TextUnitKind unit)
        {
            if (_line == 0 && _column == 0)
            {
                return false;
            }

            var text = doc.GetLineText(_line);
            switch (unit)
            {
                case TextUnitKind.Character:
                    if (_column == 0)
                    {
                        _line--;
                        _column = doc.GetLineText(_line).Length; // its line break
                        return true;
                    }

                    _column -= _column >= 2 && char.IsLowSurrogate(text[_column - 1]) && char.IsHighSurrogate(text[_column - 2]) ? 2 : 1;
                    return true;
                case TextUnitKind.Word:
                    if (_column == 0)
                    {
                        _line--;
                        text = doc.GetLineText(_line);
                        _column = text.Length;
                    }

                    for (var i = Math.Min(_column, text.Length) - 1; i > 0; i--)
                    {
                        if (IsWordStart(text, i))
                        {
                            _column = i;
                            return true;
                        }
                    }

                    _column = 0;
                    return true;
                case TextUnitKind.Line:
                    if (_column == 0)
                    {
                        _line--;
                    }

                    _column = 0;
                    return true;
                default:
                    _line = 0;
                    _column = 0;
                    return true;
            }
        }

        private bool NextLine(MarkdownDocumentModel doc)
        {
            if (_line + 1 >= doc.LineCount)
            {
                return false;
            }

            _line++;
            _column = 0;
            return true;
        }
    }
}
