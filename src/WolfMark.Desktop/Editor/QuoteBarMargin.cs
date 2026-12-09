using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace WolfMark.Desktop.Editor;

/// <summary>
/// A block quote is told from other text by a bar down its left side (formatted mode hides the <c>&gt;</c>; as in
/// the Windows editor). With line numbers on, <see cref="LineNumberMargin"/> draws it at the edge of its band; this
/// narrow margin takes its place when they are off – drawn over every row a quote line takes: wrapped rows, a
/// table's grid, the row of a folded quote.
/// </summary>
internal sealed class QuoteBarMargin(MarkdownTextEditor owner) : AbstractMargin
{
    internal const double MarginWidth = 10;
    private const double BarWidth = 3;

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }

        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (TextView is not { VisualLinesValid: true } view)
        {
            return;
        }

        var theme = owner.MarkdownTheme;
        var brush = new SolidColorBrush(theme.Quote, 0.45);
        foreach (var line in view.VisualLines)
        {
            if (owner.IsQuoteLine(line.FirstDocumentLine.LineNumber))
            {
                context.FillRectangle(brush, new Rect(0, line.VisualTop - view.VerticalOffset, BarWidth, line.Height));
            }
        }
    }
}
