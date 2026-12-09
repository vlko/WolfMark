using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using WolfMark.Core.Markdown;

namespace WolfMark.Editor;

/// <summary>
/// Long block quotes in formatted mode (M13-08, <see cref="QuoteFold"/>): the first lines and, in place of the first
/// hidden line, a row that opens the rest; the other hidden lines take no room – as the lines under a table's grid.
/// A fold opens by a click on its row or when the caret or the selection gets into its hidden lines (typing, find,
/// arrow right at the end of the last shown line), and stays open until another note is loaded. Arrows up and down
/// step over a closed fold; a click or a drag never lands inside one.
/// </summary>
public sealed partial class MarkdownEditor
{
    private const double FoldRowGap = 2;

    private List<QuoteFold>? _folds; // null: to be found again (the text changed)
    private readonly HashSet<int> _openFolds = []; // first lines of the folds that were opened

    /// <summary>The text of the row that opens a fold; {0} = the number of hidden lines.</summary>
    public string FoldMoreText { get; set; } = "Show all (+{0})";

    private List<QuoteFold> Folds => _folds ??= QuoteFold.Find(_doc.LineCount, line => QuoteFold.IsQuoteLine(_doc.GetTokenArray(line)));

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
        var anchor = ViewAnchor();
        _openFolds.Add(fold.FirstLine);
        _topsDirty = true;
        UpdateCanvasSize();
        RestoreViewAnchor(anchor);
        _canvas.Invalidate();
    }

    private void DrawFoldRow(CanvasDrawingSession ds, QuoteFold fold, double top)
    {
        var text = "▸ " + FoldMoreText.Replace("{0}", fold.HiddenCount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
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
        if (y < PadTop || _lines.Count == 0 || HidingFold(LineAtY(y)) is not { } fold)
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
