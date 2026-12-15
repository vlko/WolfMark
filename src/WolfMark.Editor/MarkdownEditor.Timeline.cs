using System.Globalization;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Text;
using Windows.Foundation;
using Windows.UI;
using WolfMark.Core.Notes;

namespace WolfMark.Editor;

/// <summary>
/// The day page (M9-02, ADR 0022): a day's notes and the prompts of its Claude Code sessions as one read-only
/// text, with a timeline where the line numbers would be – three columns of a fixed width, so that the text of
/// every event starts on the same vertical: the time of the event by its header, the lanes of the sessions that
/// run past it (a dot where a turn starts, a ring where it ends, a dashed tail under a turn with no end yet) and
/// the tag's colour by the header. A rule parts two events. The same in the Avalonia app
/// (src/WolfMark.Desktop/Editor/TimelineMargin.cs).
/// </summary>
public sealed partial class MarkdownEditor
{
    private const double TimelineTime = 62;
    private const double TimelineLaneStep = 16;
    private const float TimelineLaneWidth = 3;
    private const double TimelineSwatchColumn = 26;
    private const float TimelineSwatch = 9;

    private DayPage? _timeline;
    private long _foldToggled; // when a fold was last opened or closed (a second click right after is no double click on a line)
    private CanvasStrokeStyle? _timelineDashes;

    /// <summary>
    /// The day page this editor shows, set before its text is loaded; null for a note. The timeline takes the place
    /// of the line numbers, the header of each event is drawn as one and is no Markdown.
    /// </summary>
    public DayPage? Timeline
    {
        get => _timeline;
        set
        {
            if (ReferenceEquals(_timeline, value))
            {
                return;
            }

            _timeline = value;
            _visibleLines = (-1, -1); // another page: its lines in view are reported anew
            InvalidateFolds();
            OnViewportResized(); // the lanes take room from the text
            _canvas.Invalidate();
        }
    }

    /// <summary>The colour of the lanes (the tag of Claude Code).</summary>
    public Color TimelineLaneColor { get; set; } = Color.FromArgb(255, 0x80, 0x80, 0x80);

    /// <summary>The colour by the header of a note without a tag.</summary>
    public Color TimelineUntaggedColor { get; set; } = Color.FromArgb(255, 0x80, 0x80, 0x80);

    /// <summary>What is behind the page: the ring that ends a lane is filled with it.</summary>
    public Color TimelineBackground { get; set; } = Color.FromArgb(255, 0xFF, 0xFF, 0xFF);

    /// <summary>
    /// The lines in view changed (0-based, first and last): the strip above the day page shows where in the day
    /// the reader is. Raised only for another range than the last one.
    /// </summary>
    public event EventHandler<(int First, int Last)>? VisibleLinesChanged;

    private (int First, int Last) _visibleLines = (-1, -1);

    private void ReportVisibleLines()
    {
        if (VisibleLinesChanged is null || _lines.Count == 0 || _scroll.ViewportHeight <= 0)
        {
            return;
        }

        var top = _scroll.VerticalOffset;
        var range = (LineAtY(top + 1), LineAtY(top + _scroll.ViewportHeight - 1));
        if (range != _visibleLines)
        {
            _visibleLines = range;
            VisibleLinesChanged(this, range);
        }
    }

    /// <summary>Scrolls a line (0-based) to the top of the view – an event of the day page picked on the strip.</summary>
    public void ScrollToLine(int line)
    {
        if (_lines.Count == 0)
        {
            return;
        }

        _followCaret = false;
        _scroll.ChangeView(null, Math.Max(0, LineTop(Math.Clamp(line, 0, _lines.Count - 1)) - 6), null, disableAnimation: true);
    }

    /// <summary>The words drawn at the right end of an event's header: a click on the header opens the note it came from.</summary>
    public string TimelineOpenText { get; set; } = "Open";

    /// <summary>
    /// The folds of the day page's long notes – only while the text shown is that page's (the page is set before
    /// its text is loaded: until then its line numbers are not this document's).
    /// </summary>
    private IReadOnlyList<WolfMark.Core.Markdown.QuoteFold>? PageFolds =>
        _timeline is { } page && page.LineCount == _doc.LineCount ? page.Folds : null;

    private bool IsPageFold(WolfMark.Core.Markdown.QuoteFold fold) =>
        PageFolds is { Count: > 0 } && ReferenceEquals(_timeline!.FoldStartingAt(fold.FirstLine), fold);

    /// <summary>The fold of a long note whose toggle is under a point: in the column of the time, on the first line of the note's text.</summary>
    private WolfMark.Core.Markdown.QuoteFold? TimelineToggleAt(Point point)
    {
        if (PageFolds is not { Count: > 0 } || _lines.Count == 0 || point.Y < PadTop)
        {
            return null;
        }

        var left = PadLeft - TimelineGutter;
        if (point.X < left || point.X > left + TimelineTime)
        {
            return null;
        }

        var line = LineAtY(point.Y);
        return _timeline!.FoldStartingAt(line) is { } fold && point.Y < LineTop(line) + _emptyLineHeight + 4 ? fold : null;
    }

    /// <summary>A point over what a click acts on: the header of an event (opens its note) or a long note's toggle.</summary>
    private bool TimelineClickableAt(Point point) =>
        _timeline is not null && _lines.Count > 0 && point.Y >= PadTop
        && (TimelineHeader(LineAtY(point.Y)) is not null || TimelineToggleAt(point) is not null);

    /// <summary>Opens a folded note, or folds an opened one again. The header stays where it is: nothing above it changes.</summary>
    private void ToggleTimelineFold(WolfMark.Core.Markdown.QuoteFold fold)
    {
        if (!_openFolds.Contains(fold.FirstLine))
        {
            OpenFold(fold);
            return;
        }

        _foldToggled = Environment.TickCount64;
        _openFolds.Remove(fold.FirstLine);
        _topsDirty = true;
        if (HidingFold(_doc.GetLineAtOffset(_caret)) is not null || HidingFold(_doc.GetLineAtOffset(_anchor)) is not null)
        {
            // A caret left in the lines that go would open the fold at once.
            _caret = _anchor = FoldEdgeOffset(fold.FirstHidden) ?? _caret;
            _preferredX = -1;
            RestartBlink();
            RefreshActiveFormats();
            SyncIme();
        }

        UpdateCanvasSize();
        _canvas.Invalidate();
    }

    /// <summary>A line of the day page was picked (0-based): a click on the header of an event, a double click anywhere in it.</summary>
    public event EventHandler<int>? LineActivated;

    /// <summary>Room the timeline takes left of the text.</summary>
    private double TimelineGutter =>
        _timeline is { } page ? TimelineTime + (page.LaneCount * TimelineLaneStep) + TimelineSwatchColumn : 0;

    /// <summary>The header of an event of the day page at a line, or null.</summary>
    private DaySection? TimelineHeader(int line) => _timeline?.HeaderAt(line);

    /// <summary>The line ends an event that the next one is parted from by a rule.</summary>
    private static bool TimelineRuleAfter(DayPage page, DaySection section, int line) =>
        line == section.LastLine && section.LineCount > 1 && page.SectionAt(line + 1) is { Joined: false };

    /// <summary>
    /// The header of an event: the weight of a label; the end of a turn and a note's later change quieter than
    /// where something starts.
    /// </summary>
    private void StyleTimelineHeader(CanvasTextLayout layout, int length, DaySection header)
    {
        if (length <= 0)
        {
            return;
        }

        var quiet = header.Kind is DayEventKind.TurnEnd or DayEventKind.NoteEdit;
        layout.SetFontWeight(0, length, FontWeights.SemiBold);
        layout.SetColor(0, length, quiet ? _theme.Quote : _theme.Heading);
    }

    /// <summary>A click on the header of an event of the day page.</summary>
    private bool TimelineHeaderClicked(Point point)
    {
        if (_timeline is null || _lines.Count == 0)
        {
            return false;
        }

        var line = LineAtY(point.Y);
        if (TimelineHeader(line) is null)
        {
            return false;
        }

        LineActivated?.Invoke(this, line);
        return true;
    }

    /// <summary>A double click anywhere on the day page: the note behind that line.</summary>
    private bool TimelineDoubleClicked(Point point)
    {
        if (_timeline is null || _lines.Count == 0)
        {
            return false;
        }

        if (Environment.TickCount64 - _foldToggled < 600 || point.X < PadLeft - 8)
        {
            return true; // the second click of two on a fold's row or toggle, or one in the timeline: no line was picked
        }

        LineActivated?.Invoke(this, LineAtY(point.Y));
        return true;
    }

    /// <summary>The timeline beside one line: called for every line in the drawn region, hidden ones (height 0) included.</summary>
    private void DrawTimeline(CanvasDrawingSession ds, int line, double lineTop)
    {
        if (_timeline is not { } page || page.SectionAt(line) is not { } section)
        {
            return;
        }

        var height = LineHeight(line);
        if (height <= 0)
        {
            return; // under a folded quote or a table's grid: the row that stands for it draws the lanes
        }

        var top = (float)lineTop;
        var bottom = (float)(lineTop + height);
        var left = (float)(PadLeft - TimelineGutter);
        var header = section.FirstLine == line;

        // A folded quote or a grid stands for several lines: the rule comes after the last of them.
        var lastOfRow = line;
        while (lastOfRow + 1 < _lines.Count && lastOfRow < section.LastLine && LineHeight(lastOfRow + 1) <= 0)
        {
            lastOfRow++;
        }

        if (TimelineRuleAfter(page, section, lastOfRow))
        {
            var y = (float)Math.Round(lineTop + (height / 2)) + 0.5f;
            var right = (float)Math.Max(_scroll.ViewportWidth, PadLeft + _layoutWidth + PadRight);
            ds.DrawLine(0, y, right, y, WithAlpha(_theme.Muted, 0x73), 1);
        }

        // The middle of the header's first row: where a lane starts or ends and the swatch sits.
        var rowHeight = (float)_emptyLineHeight;
        var baseline = rowHeight * 0.78f;
        if (header && ShownTable(line) is null && HidingFold(line) is null && !IsBlock(line))
        {
            var layout = EnsureLayout(line);
            if (layout.LineMetrics is { Length: > 0 } metrics)
            {
                rowHeight = metrics[0].Height;
                baseline = metrics[0].Baseline;
            }
        }

        var middle = top + (rowHeight / 2);
        var afterLast = lastOfRow >= section.LastLine && section.LineCount > 1 && page.SectionAt(section.LastLine + 1) is not null;
        for (var l = 0; l < section.Lanes.Count; l++)
        {
            var mark = section.Lanes[l];
            if (mark == DayLane.None)
            {
                continue;
            }

            var x = left + (float)(TimelineTime + (l * TimelineLaneStep) + (TimelineLaneStep / 2));
            var color = TimelineLaneColor;
            if (!header)
            {
                if (mark is DayLane.Start or DayLane.Run)
                {
                    ds.DrawLine(x, top, x, bottom, color, TimelineLaneWidth);
                }
                else if (mark == DayLane.Open && !afterLast)
                {
                    ds.DrawLine(x, top, x, bottom, color, TimelineLaneWidth, TimelineDashes());
                }

                continue;
            }

            switch (mark)
            {
                case DayLane.Run:
                    ds.DrawLine(x, top, x, bottom, color, TimelineLaneWidth);
                    break;
                case DayLane.Start:
                    ds.DrawLine(x, middle, x, bottom, color, TimelineLaneWidth);
                    ds.FillCircle(x, middle, 5, color);
                    break;
                case DayLane.End:
                    ds.DrawLine(x, top, x, middle, color, TimelineLaneWidth);
                    ds.FillCircle(x, middle, 4, TimelineBackground);
                    ds.DrawCircle(x, middle, 4, color, TimelineLaneWidth);
                    break;
                case DayLane.Open:
                    ds.DrawLine(x, middle, x, bottom, color, TimelineLaneWidth, TimelineDashes());
                    ds.FillCircle(x, middle, 5, color);
                    break;
                case DayLane.Interrupted:
                    // Stopped by the user: a ring struck through – no lane, the turn has no end of its own.
                    ds.FillCircle(x, middle, 4.5f, TimelineBackground);
                    ds.DrawCircle(x, middle, 4.5f, color, 2);
                    ds.DrawLine(x - 5.5f, middle + 5.5f, x + 5.5f, middle - 5.5f, color, 2);
                    break;
            }
        }

        if (!header)
        {
            // Under the time of a long note: the toggle that opens it (with the number of hidden lines) or folds it again.
            if (PageFolds is { Count: > 0 } && page.FoldStartingAt(line) is { } fold)
            {
                var open = _openFolds.Contains(fold.FirstLine);
                var label = open ? "▾" : "▸ +" + fold.HiddenCount.ToString(CultureInfo.InvariantCulture);
                using var toggleFormat = new CanvasTextFormat { FontFamily = MarkdownTheme.ToFaceName(_theme.FontFamily), FontSize = (float)_theme.FontSize * 0.92f, WordWrapping = CanvasWordWrapping.NoWrap };
                using var toggle = new CanvasTextLayout(ds, label, toggleFormat, 0, 0);
                ds.DrawTextLayout(toggle, left + (float)TimelineTime - 10 - (float)toggle.LayoutBounds.Width, top + ((float)_emptyLineHeight - (float)toggle.LayoutBounds.Height) / 2, _theme.Link);
            }

            return;
        }

        // At the right end of the header: what a click on it does.
        if (TimelineOpenText.Length > 0)
        {
            var openLabel = TimelineOpenText + " ↗";
            using var openFormat = new CanvasTextFormat { FontFamily = MarkdownTheme.ToFaceName(_theme.FontFamily), FontSize = (float)_theme.FontSize * 0.82f, WordWrapping = CanvasWordWrapping.NoWrap };
            using var openLayout = new CanvasTextLayout(ds, openLabel, openFormat, 0, 0);
            ds.DrawTextLayout(openLayout, (float)(PadLeft + _layoutWidth) - (float)openLayout.LayoutBounds.Width, top + baseline - openLayout.LineMetrics[0].Baseline, _theme.Link);
        }

        // The time: the hour large and light, the minutes small beside it – as the note's time left of the editor.
        var quiet = section.Kind is DayEventKind.TurnEnd or DayEventKind.NoteEdit;
        var size = (float)_theme.FontSize * (quiet ? 1.35f : 1.9f);
        var ink = quiet ? _theme.Muted : _theme.Quote;
        var face = MarkdownTheme.ToFaceName(_theme.FontFamily);
        using var hourFormat = new CanvasTextFormat { FontFamily = face, FontSize = size, FontWeight = FontWeights.Light, WordWrapping = CanvasWordWrapping.NoWrap };
        using var minuteFormat = new CanvasTextFormat { FontFamily = face, FontSize = size * 0.46f, WordWrapping = CanvasWordWrapping.NoWrap };
        using var hours = new CanvasTextLayout(ds, section.Hours.ToString("00", CultureInfo.InvariantCulture), hourFormat, 0, 0);
        using var minutes = new CanvasTextLayout(ds, section.Minutes.ToString("00", CultureInfo.InvariantCulture), minuteFormat, 0, 0);
        var timeRight = left + (float)TimelineTime - 10;
        // A larger hour sits a little lower than the text beside it.
        var timeBaseline = top + baseline + (float)((size - _theme.FontSize) * 0.28);
        var minutesLeft = timeRight - (float)minutes.LayoutBounds.Width;
        ds.DrawTextLayout(minutes, minutesLeft, timeBaseline - minutes.LineMetrics[0].Baseline, ink);
        ds.DrawTextLayout(hours, minutesLeft - 2 - (float)hours.LayoutBounds.Width, timeBaseline - hours.LineMetrics[0].Baseline, ink);

        if (section.Kind != DayEventKind.TurnEnd)
        {
            var color = section.Tag is { Length: > 0 } tag ? _theme.TagColor(tag) : TimelineUntaggedColor;
            ds.FillRectangle((float)(PadLeft - TimelineSwatchColumn + 6), (float)Math.Round(middle - (TimelineSwatch / 2)), TimelineSwatch, TimelineSwatch, color);
        }
    }

    private CanvasStrokeStyle TimelineDashes() => _timelineDashes ??= new CanvasStrokeStyle { CustomDashStyle = [1.6f, 1.6f] };
}
