using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using WolfMark.Core.Markdown;

namespace WolfMark.Editor;

/// <summary>
/// Long block quotes in formatted mode (M13-08, <see cref="QuoteFold"/>): the first lines and, in place of the first
/// hidden line, a row that opens the rest; the other hidden lines take no room – as the lines under a table's grid.
/// A fold opens by a click on its row or when the caret or the selection gets into its hidden lines (typing, find,
/// arrow right at the end of the last shown line), and stays open until another note is loaded or the row under its
/// last line closes it again. Arrows up and down step over a closed fold; a click or a drag never lands inside one.
/// </summary>
public sealed partial class MarkdownEditor
{
    private const double FoldRowGap = 2;

    private List<QuoteFold>? _folds; // null: to be found again (the text changed)
    private readonly HashSet<int> _openFolds = []; // first lines of the folds that were opened

    /// <summary>First lines of the folds the reader opened: the export of the day page folds what is folded here (M9-06).</summary>
    public IReadOnlyCollection<int> OpenFolds => _openFolds;

    /// <summary>The text of the row that opens a fold; {0} = the number of hidden lines.</summary>
    public string FoldMoreText { get; set; } = "Show all (+{0})";

    /// <summary>The text of the row under an opened fold that closes it again.</summary>
    public string FoldLessText { get; set; } = "Show less";

    private List<QuoteFold> Folds => _folds ??= FindFolds();

    /// <summary>The long quotes and, on the day page, its long notes (<see cref="PageFolds"/>).</summary>
    private List<QuoteFold> FindFolds()
    {
        var quotes = QuoteFold.Find(_doc.LineCount, line => QuoteFold.IsQuoteLine(_doc.GetTokenArray(line)), _doc.GetLineText);
        return PageFolds is { Count: > 0 } page ? QuoteFold.Merge(page, quotes) : quotes;
    }

    /// <summary>The text changed: folds are found again when next asked for.</summary>
    private void InvalidateFolds() => _folds = null;

    /// <summary>Open folds keep their place over an edit: lines below it move with the text.</summary>
    private void ShiftOpenFolds(MarkdownUpdate update)
    {
        var delta = update.InsertedLines - update.RemovedLines;
        if (_openFolds.Count == 0 || delta == 0)
        {
            return;
        }

        var moved = _openFolds.Select(line => line >= update.FirstLine + update.RemovedLines ? line + delta : line).ToList();
        _openFolds.Clear();
        _openFolds.UnionWith(moved);
    }

    /// <summary>The closed fold over this line (shown or hidden lines alike): formatted mode, not opened.</summary>
    private QuoteFold? ClosedFold(int line) =>
        _mode == MarkdownEditorMode.Formatted && _lines.Count > 0 && QuoteFold.At(Folds, line) is { } fold && !_openFolds.Contains(fold.FirstLine) ? fold : null;

    /// <summary>The closed fold that hides this line.</summary>
    private QuoteFold? HidingFold(int line) => ClosedFold(line) is { } fold && fold.Hides(line) ? fold : null;

    /// <summary>The fold row in place of the first hidden line, 0 for the other hidden lines; null: the line is shown.</summary>
    private double? FoldLineHeight(int line) =>
        HidingFold(line) is not { } fold ? null : line == fold.FirstHidden ? _emptyLineHeight + FoldRowGap : 0;

    /// <summary>The opened fold that ends with this line: the row that closes it stands under the line.</summary>
    private QuoteFold? OpenFoldEndingAt(int line) =>
        _mode == MarkdownEditorMode.Formatted && _openFolds.Count > 0 && _lines.Count > 0
        && QuoteFold.At(Folds, line) is { } fold && fold.LastLine == line && _openFolds.Contains(fold.FirstLine)
        && !IsPageFold(fold) // a note of the day page is folded again by the toggle under its time
            ? fold : null;

    /// <summary>The room under a line for the row that closes its fold.</summary>
    private double FoldCloseHeight(int line) => OpenFoldEndingAt(line) is null ? 0 : _emptyLineHeight + FoldRowGap;

    /// <summary>The opened fold whose closing row is under a point.</summary>
    private QuoteFold? FoldCloseRowAt(Point point)
    {
        if (_lines.Count == 0 || point.Y < PadTop || _openFolds.Count == 0)
        {
            return null;
        }

        var line = LineAtY(point.Y);
        if (OpenFoldEndingAt(line) is not { } fold)
        {
            return null;
        }

        var bottom = LineTop(line) + LineHeight(line);
        return point.Y >= bottom - FoldCloseHeight(line) && point.Y < bottom ? fold : null;
    }

    /// <summary>
    /// Folds the quote again. A caret left in the lines that go moves to the end of the last shown one (it would
    /// open the fold at once). The view moves so that the row that opens the fold again comes under the pointer,
    /// where the closing row just was (<paramref name="pointerY"/>, canvas coordinates): after a long quote the text
    /// would otherwise jump to something far below it.
    /// </summary>
    private void CloseFold(QuoteFold fold, double pointerY)
    {
        _foldToggled = Environment.TickCount64;
        var inView = pointerY - _scroll.VerticalOffset;
        _openFolds.Remove(fold.FirstLine);
        _topsDirty = true;
        if (HidingFold(_doc.GetLineAtOffset(_caret)) is not null || HidingFold(_doc.GetLineAtOffset(_anchor)) is not null)
        {
            _caret = _anchor = FoldEdgeOffset(fold.FirstHidden) ?? _caret;
            _preferredX = -1;
            RestartBlink();
            RefreshActiveFormats();
            SyncIme();
        }

        UpdateCanvasSize();
        var first = fold.FirstHidden;
        double Offset() => Math.Max(0, LineTop(first) + ((_emptyLineHeight + FoldRowGap) / 2) - inView);
        _scroll.ChangeView(null, Offset(), null, disableAnimation: true);
        _dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Again once the shorter canvas is laid out (as RestoreViewAnchor does).
            if (first < _lines.Count)
            {
                _scroll.ChangeView(null, Offset(), null, disableAnimation: true);
            }
        });
        _canvas.Invalidate();
    }

    private void DrawFoldCloseRow(CanvasDrawingSession ds, int line, double top)
    {
        if (OpenFoldEndingAt(line) is null)
        {
            return;
        }

        var text = "▴ " + FoldLessText;
        using var layout = new CanvasTextLayout(ds, text, _format, _layoutWidth, 0) { WordWrapping = CanvasWordWrapping.NoWrap };
        layout.SetFontSize(0, text.Length, (float)_theme.FontSize * 0.9f);
        ds.DrawTextLayout(layout, (float)PadLeft, (float)(top + LineHeight(line) - FoldCloseHeight(line) + FoldRowGap), _theme.Link);
    }

    /// <summary>The caret or the other end of the selection got into hidden lines: their fold opens.</summary>
    private void SyncFolds()
    {
        if (_mode != MarkdownEditorMode.Formatted || _lines.Count == 0)
        {
            return;
        }

        if (HidingFold(_doc.GetLineAtOffset(_caret)) is { } atCaret)
        {
            _openFolds.Add(atCaret.FirstLine);
            _topsDirty = true;
        }

        if (_anchor != _caret && HidingFold(_doc.GetLineAtOffset(_anchor)) is { } atAnchor)
        {
            _openFolds.Add(atAnchor.FirstLine);
            _topsDirty = true;
        }
    }

    /// <summary>The closed fold whose row is under a point.</summary>
    private QuoteFold? FoldRowAt(Point point)
    {
        if (_lines.Count == 0 || point.Y < PadTop)
        {
            return null;
        }

        var line = LineAtY(point.Y);
        return HidingFold(line) is { } fold && line == fold.FirstHidden && point.Y < LineTop(line) + _emptyLineHeight + FoldRowGap ? fold : null;
    }

    private void OpenFold(QuoteFold fold)
    {
        _foldToggled = Environment.TickCount64;
        var anchor = ViewAnchor();
        _openFolds.Add(fold.FirstLine);
        _topsDirty = true;
        UpdateCanvasSize();
        RestoreViewAnchor(anchor);
        _canvas.Invalidate();
    }

    private const float QuoteBarWidth = 3;

    /// <summary>
    /// A block quote is told from other text by a bar down its left side, in the margin before the text (formatted
    /// mode hides the <c>&gt;</c>) – over every row a quote line takes: wrapped rows, a table's grid, the fold's row.
    /// </summary>
    private void DrawQuoteBar(CanvasDrawingSession ds, int line, double top)
    {
        if (_mode != MarkdownEditorMode.Formatted || !QuoteFold.IsQuoteLine(_doc.GetTokenArray(line)))
        {
            return;
        }

        var height = LineHeight(line);
        if (height > 0)
        {
            // Inside the number column, along its right edge (DrawGutterBand ends 4 before the text): the last strip of
            // the band, right of the numbers and the ↪ of wrapped rows (they end 10 before the edge). Without line
            // numbers there is no band – the bar stands at the same place before the text.
            ds.FillRectangle((float)PadLeft - 4 - QuoteBarWidth, (float)top, QuoteBarWidth, (float)height, WithAlpha(_theme.Quote, 0x70));
        }
    }

    private void DrawFoldRow(CanvasDrawingSession ds, QuoteFold fold, double top)
    {
        // A folded note of the day page: only a mark that the text goes on – the toggle is under the event's time.
        var text = IsPageFold(fold)
            ? "⋯"
            : "▸ " + FoldMoreText.Replace("{0}", fold.HiddenCount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        using var layout = new CanvasTextLayout(ds, text, _format, _layoutWidth, 0) { WordWrapping = CanvasWordWrapping.NoWrap };
        layout.SetFontSize(0, text.Length, (float)_theme.FontSize * 0.9f);
        ds.DrawTextLayout(layout, (float)PadLeft, (float)(top + FoldRowGap), _theme.Link);
    }

    /// <summary>
    /// A point in a closed fold's hidden lines (its row, or below the last line of a text that ends with it) stands
    /// for the end of the fold's last shown line: clicks and drags do not open folds by landing in them.
    /// </summary>
    private int? FoldEdgeOffset(int line)
    {
        if (HidingFold(line) is not { } fold)
        {
            return null;
        }

        var shown = fold.FirstHidden - 1;
        return _doc.GetLineStart(shown) + _doc.GetLineText(shown).Length;
    }

    /// <summary>For an arrow up or down that would land in a closed fold's row: the y of the line beyond it.</summary>
    private double SkipFoldRow(double y, int direction)
    {
        if (y < PadTop || _lines.Count == 0)
        {
            return y;
        }

        if (direction > 0 && FoldCloseRowAt(new Point(0, y)) is { } open)
        {
            // Under the last line of an opened fold is its closing row, not text: on to the line after it.
            return open.LastLine + 1 < _lines.Count ? LineTop(open.LastLine + 1) + 1 : y;
        }

        if (HidingFold(LineAtY(y)) is not { } fold)
        {
            return y;
        }

        if (direction < 0)
        {
            return LineTop(fold.FirstHidden) - 2;
        }

        return fold.LastLine + 1 < _lines.Count ? LineTop(fold.LastLine + 1) + 1 : y;
    }
}
