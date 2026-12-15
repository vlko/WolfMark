using System.Globalization;
using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using WolfMark.Core.Notes;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Editor;

/// <summary>
/// The left edge of the day page (M9-02), as on Windows (src/WolfMark.Editor/MarkdownEditor.Timeline.cs): three
/// columns of a fixed width, so that the text of every event starts on the same vertical – the time of the event
/// by its header, the lanes of the Claude Code sessions that run past it (a dot where a turn starts, a ring where
/// it ends, a dashed tail under a turn that has no end yet) and the tag's colour by the header.
/// </summary>
internal sealed class TimelineMargin(MarkdownTextEditor owner) : AbstractMargin
{
    private const double TimeWidth = 62;
    private const double LaneStep = 16;
    private const double LaneWidth = 3;
    private const double SwatchColumn = 22;
    private const double Swatch = 9;

    protected override Size MeasureOverride(Size availableSize) =>
        new(owner.Timeline is { } page ? TimeWidth + (page.LaneCount * LaneStep) + SwatchColumn : 0, 0);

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

    /// <summary>A click on the toggle under an event's time opens its long note or folds it again.</summary>
    protected override void OnPointerPressed(Avalonia.Input.PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);
        if (point.X > TimeWidth || TextView is not { VisualLinesValid: true } view || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        foreach (var visualLine in view.VisualLines)
        {
            var top = visualLine.VisualTop - view.VerticalOffset;
            if (point.Y >= top && point.Y < top + Math.Min(visualLine.Height, view.DefaultLineHeight + 6)
                && owner.PageFoldStartingAt(visualLine.FirstDocumentLine.LineNumber) is { } toggle)
            {
                e.Handled = true;
                owner.TogglePageFold(toggle.Fold);
                return;
            }
        }
    }

    /// <summary>The line of the page (0-based) ends an event that the next one is parted from by a rule.</summary>
    internal static bool HasRuleAfter(DayPage page, DaySection section, int line)
    {
        if (line != section.LastLine || section.LineCount < 2)
        {
            return false;
        }

        return page.SectionAt(line + 1) is { Joined: false };
    }

    public override void Render(DrawingContext context)
    {
        if (owner.Timeline is not { } page || TextView is not { VisualLinesValid: true } view)
        {
            return;
        }

        var theme = owner.MarkdownTheme;
        var rule = new Pen(new SolidColorBrush(theme.Muted, 0.45), 1);
        var muted = new SolidColorBrush(theme.Muted);
        var ink = new SolidColorBrush(theme.Quote);
        var hole = new SolidColorBrush(owner.TimelineBackground);
        foreach (var visualLine in view.VisualLines)
        {
            var line = visualLine.FirstDocumentLine.LineNumber - 1;
            if (page.SectionAt(line) is not { } section)
            {
                continue;
            }

            var top = visualLine.VisualTop - view.VerticalOffset;
            var bottom = top + visualLine.Height;
            var header = section.FirstLine == line;
            var last = visualLine.LastDocumentLine.LineNumber - 1 >= section.LastLine;
            if (HasRuleAfter(page, section, visualLine.LastDocumentLine.LineNumber - 1))
            {
                var y = Math.Round(top + (visualLine.Height / 2)) + 0.5;
                context.DrawLine(rule, new Point(0, y), new Point(Bounds.Width, y));
            }

            // The middle of the header's first row: where a lane starts or ends and the swatch sits.
            var row = visualLine.TextLines.Count > 0 ? visualLine.TextLines[0] : null;
            var rowTop = row is null ? top : visualLine.GetTextLineVisualYPosition(row, VisualYPosition.TextTop) - view.VerticalOffset;
            var middle = rowTop + ((row?.Height ?? visualLine.Height) / 2);

            for (var l = 0; l < section.Lanes.Count; l++)
            {
                var mark = section.Lanes[l];
                if (mark == DayLane.None)
                {
                    continue;
                }

                var x = TimeWidth + (l * LaneStep) + (LaneStep / 2);
                var brush = new SolidColorBrush(owner.TimelineLaneColor);
                var pen = new Pen(brush, LaneWidth, lineCap: PenLineCap.Round);
                if (!header)
                {
                    switch (mark)
                    {
                        case DayLane.Start or DayLane.Run:
                            context.DrawLine(pen, new Point(x, top), new Point(x, bottom));
                            break;
                        case DayLane.Open when !(last && section.LineCount > 1 && page.SectionAt(section.LastLine + 1) is not null):
                            context.DrawLine(new Pen(brush, LaneWidth, new DashStyle([1.6, 1.6], 0)), new Point(x, top), new Point(x, bottom - (last ? 4 : 0)));
                            break;
                    }

                    continue;
                }

                switch (mark)
                {
                    case DayLane.Run:
                        context.DrawLine(pen, new Point(x, top), new Point(x, bottom));
                        break;
                    case DayLane.Start:
                        context.DrawLine(pen, new Point(x, middle), new Point(x, bottom));
                        context.DrawEllipse(brush, null, new Point(x, middle), 5, 5);
                        break;
                    case DayLane.End:
                        context.DrawLine(pen, new Point(x, top), new Point(x, middle));
                        context.DrawEllipse(hole, new Pen(brush, LaneWidth), new Point(x, middle), 4, 4);
                        break;
                    case DayLane.Open:
                        context.DrawLine(new Pen(brush, LaneWidth, new DashStyle([1.6, 1.6], 0)), new Point(x, middle), new Point(x, bottom));
                        context.DrawEllipse(brush, null, new Point(x, middle), 5, 5);
                        break;
                    case DayLane.Interrupted:
                        // Stopped by the user: a ring struck through – no lane, the turn has no end of its own.
                        context.DrawEllipse(hole, new Pen(brush, 2), new Point(x, middle), 4.5, 4.5);
                        context.DrawLine(new Pen(brush, 2), new Point(x - 5.5, middle + 5.5), new Point(x + 5.5, middle - 5.5));
                        break;
                }
            }

            if (!header && row is not null && owner.PageFoldStartingAt(line + 1) is { } toggle)
            {
                // Under the time of a long note: the toggle that opens it (with the number of hidden lines) or folds it again.
                var label = toggle.Open ? "▾" : "▸ +" + toggle.Fold.HiddenCount.ToString(CultureInfo.InvariantCulture);
                var mark = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(theme.Font), theme.FontSize * 0.92, new SolidColorBrush(theme.Link));
                context.DrawText(mark, new Point(TimeWidth - 10 - mark.Width, rowTop + row.Baseline - mark.Baseline));
            }

            if (!header || row is null)
            {
                continue;
            }

            // The time: the hour large and light, the minutes small beside it – as the note's time in the gutter.
            var end = section.Kind is DayEventKind.TurnEnd or DayEventKind.NoteEdit;
            var size = theme.FontSize * (end ? 1.35 : 1.9);
            var brushTime = end ? muted : ink;
            var baseline = rowTop + row.Baseline;
            var hours = new FormattedText(section.Hours.ToString("00", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Typo.Lead), size, brushTime);
            var minutes = new FormattedText(section.Minutes.ToString("00", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Typo.Condensed), size * 0.46, brushTime);
            var right = TimeWidth - 10;
            var hoursBaseline = baseline + ((size - theme.FontSize) * 0.28); // a larger hour sits a little lower than the text beside it
            context.DrawText(minutes, new Point(right - minutes.Width, hoursBaseline - minutes.Baseline));
            context.DrawText(hours, new Point(right - minutes.Width - 2 - hours.Width, hoursBaseline - hours.Baseline));

            if (section.Kind != DayEventKind.TurnEnd)
            {
                var color = section.Tag is { Length: > 0 } tag ? theme.TagColor(tag) : owner.TimelineUntaggedColor;
                context.FillRectangle(new SolidColorBrush(color), new Rect(Bounds.Width - SwatchColumn + 6, Math.Round(middle - (Swatch / 2)), Swatch, Swatch));
            }
        }
    }
}

/// <summary>The rule between two events of the day page, across the text (the margin draws its own part).</summary>
internal sealed class TimelineRules(MarkdownTextEditor owner) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (owner.Timeline is not { } page || !textView.VisualLinesValid)
        {
            return;
        }

        var pen = new Pen(new SolidColorBrush(owner.MarkdownTheme.Muted, 0.45), 1);
        foreach (var visualLine in textView.VisualLines)
        {
            var line = visualLine.LastDocumentLine.LineNumber - 1;
            if (page.SectionAt(line) is { } section && TimelineMargin.HasRuleAfter(page, section, line))
            {
                var y = Math.Round(visualLine.VisualTop - textView.VerticalOffset + (visualLine.Height / 2)) + 0.5;
                // From the left edge of the view: the padding that centres the text is inside it.
                drawingContext.DrawLine(pen, new Point(-4000, y), new Point(textView.Bounds.Width + 4000, y));
            }

            // At the right end of an event's header: what a click on it does.
            if (owner.TimelineOpenText.Length > 0 && visualLine.TextLines.Count > 0
                && page.HeaderAt(visualLine.FirstDocumentLine.LineNumber - 1) is not null)
            {
                var theme = owner.MarkdownTheme;
                var row = visualLine.TextLines[0];
                var top = visualLine.GetTextLineVisualYPosition(row, VisualYPosition.TextTop) - textView.VerticalOffset;
                var open = new FormattedText(owner.TimelineOpenText + " ↗", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(theme.Font), theme.FontSize * 0.82, new SolidColorBrush(theme.Link));
                drawingContext.DrawText(open, new Point(textView.Bounds.Width - open.Width - 4, top + row.Baseline - open.Baseline));
            }
        }
    }
}
