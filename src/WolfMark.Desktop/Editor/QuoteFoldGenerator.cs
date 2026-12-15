using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Rendering;
using WolfMark.Core.Markdown;

namespace WolfMark.Desktop.Editor;

/// <summary>
/// Formatted mode, a long block quote that is not opened (M13-08, as in the Windows editor): its hidden lines become
/// one element – the row that opens them. The element spans every hidden line (as a table's grid spans the table),
/// so the caret stands before or after it and the arrows step over; a click on it opens the quote. An opened quote
/// gets a row after its last line that closes it again – an element of no text, as wide as the view, so it wraps
/// onto a row of its own.
/// </summary>
internal sealed class QuoteFoldGenerator(MarkdownTextEditor owner) : VisualLineElementGenerator
{
    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.Document.GetLineByOffset(startOffset);
        if (startOffset <= line.Offset && owner.ClosedQuoteAt(line.LineNumber) is { } fold && fold.FirstHidden == line.LineNumber - 1)
        {
            return line.Offset;
        }

        // The end of the visual line (a table's grid ends it with the table's last line).
        var last = CurrentContext.VisualLine.LastDocumentLine;
        return startOffset <= last.EndOffset && owner.OpenQuoteEndingAt(last.LineNumber) is not null && owner.ShownTableAt(last.LineNumber) is null
            ? last.EndOffset
            : -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var doc = CurrentContext.Document;
        var line = doc.GetLineByOffset(offset);
        var theme = owner.MarkdownTheme;
        var last = CurrentContext.VisualLine.LastDocumentLine;
        if (offset == last.EndOffset && owner.OpenQuoteEndingAt(last.LineNumber) is { } open && owner.ShownTableAt(last.LineNumber) is null)
        {
            // Wider than what is left of the row: it wraps under the text. (Under a table's grid the grid's own
            // element carries the row – an element after the grid would stand beside it.)
            var less = LessRow(owner, open, CurrentContext.TextView);
            less.Width = Math.Max(80, CurrentContext.TextView.Bounds.Width - 40);
            return new InlineObjectElement(0, TableElementGenerator.OnBaseline(less));
        }

        if (offset != line.Offset || owner.ClosedQuoteAt(line.LineNumber) is not { } fold || fold.FirstHidden != line.LineNumber - 1)
        {
            return null;
        }

        var row = new TextBlock
        {
            // A folded note of the day page: only a mark that the text goes on – the toggle is under the event's time.
            Text = owner.IsPageFold(fold)
                ? "⋯"
                : "▸ " + owner.FoldMoreText.Replace("{0}", fold.HiddenCount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
            FontFamily = theme.Font,
            FontSize = theme.FontSize * 0.9,
            Foreground = new SolidColorBrush(theme.Link),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        var first = fold.FirstLine;
        row.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            owner.OpenQuote(first);
        };
        return new InlineObjectElement(doc.GetLineByNumber(fold.LastLine + 1).EndOffset - line.Offset, TableElementGenerator.OnBaseline(row));
    }

    /// <summary>The row under an opened quote that folds it again.</summary>
    internal static TextBlock LessRow(MarkdownTextEditor owner, QuoteFold fold, TextView view)
    {
        var theme = owner.MarkdownTheme;
        var less = new TextBlock
        {
            Text = "▴ " + owner.FoldLessText,
            FontFamily = theme.Font,
            FontSize = theme.FontSize * 0.9,
            Foreground = new SolidColorBrush(theme.Link),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        var start = fold.FirstLine;
        less.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            owner.CloseQuote(start, e.GetPosition(view).Y);
        };
        return less;
    }
}
