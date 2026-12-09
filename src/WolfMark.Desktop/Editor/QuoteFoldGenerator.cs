using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace WolfMark.Desktop.Editor;

/// <summary>
/// Formatted mode, a long block quote that is not opened (M13-08, as in the Windows editor): its hidden lines become
/// one element – the row that opens them. The element spans every hidden line (as a table's grid spans the table),
/// so the caret stands before or after it and the arrows step over; a click on it opens the quote.
/// </summary>
internal sealed class QuoteFoldGenerator(MarkdownTextEditor owner) : VisualLineElementGenerator
{
    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.Document.GetLineByOffset(startOffset);
        return startOffset <= line.Offset && owner.ClosedQuoteAt(line.LineNumber) is { } fold && fold.FirstHidden == line.LineNumber - 1
            ? line.Offset
            : -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var doc = CurrentContext.Document;
        var line = doc.GetLineByOffset(offset);
        if (offset != line.Offset || owner.ClosedQuoteAt(line.LineNumber) is not { } fold || fold.FirstHidden != line.LineNumber - 1)
        {
            return null;
        }

        var theme = owner.MarkdownTheme;
        var row = new TextBlock
        {
            Text = "▸ " + owner.FoldMoreText.Replace("{0}", fold.HiddenCount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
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
}
