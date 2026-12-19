using System.Globalization;
using WolfMark.App.ViewModels;
using WolfMark.Core.Markdown;
using WolfMark.Core.Notes;
using WolfMark.Core.Pdf;
using WolfMark.Core.Tags;

namespace WolfMark.App.Export;

/// <summary>What the PDF of a day page is made of: the page as it is shown, and what the screen adds to it.</summary>
/// <param name="Summary">"DAY PAGE · NOTES 2 · CLAUDE CODE 3 · 46 MIN" – the line under the date.</param>
/// <param name="OffHours">Stretches outside the working hours (minutes of the day): shaded on the strip.</param>
/// <param name="OpenFolds">First lines of the folds the reader opened on screen; every other fold stays folded.</param>
/// <param name="ColorOf">A tag's colour; null or empty: the colour of notes without a tag.</param>
internal sealed record DayPdfInput(
    DateOnly Day,
    string Summary,
    DayPage Page,
    DayStrip Strip,
    IReadOnlyList<(int From, int To)> OffHours,
    IReadOnlyCollection<int> OpenFolds,
    Func<string?, TagColor> ColorOf,
    DateTimeOffset Now,
    CultureInfo Culture);

/// <summary>
/// The day page as a PDF (M9-06, ADR 0025; the page itself: ADR 0022). It looks as on screen: the date and the
/// day's summary, the strip of its 24 hours, then the events down a timeline – the time of each in the first
/// column, the lanes of the Claude Code sessions that run past it in the second, the tag's colour by its header.
/// What is folded on screen is folded here (one row stands for the hidden lines), what the reader opened is whole.
/// The lanes are drawn row by row, so they run on across a page break. Pure but for the pictures.
/// </summary>
internal static class DayPagePdf
{
    private const double TimeWidth = 36;
    private const double LaneStep = 9;
    private const double LaneWidth = 2;
    private const double SwatchColumn = 13;
    private const double Swatch = 6;
    private const double HeaderSize = 9;
    private const double GapHeight = 13;
    private const double JoinedGapHeight = 4;

    public static byte[] Render(DayPdfInput input, PdfFonts fonts, Func<PdfDocument, Func<string, PdfImageRef?>>? images = null)
    {
        var page = input.Page;
        var style = new PdfMarkdownStyle();
        var date = input.Day.ToString("D", input.Culture);
        var document = new PdfDocument { Title = date, Created = input.Now };
        var set = PdfPaper.Add(document, fonts);
        var (timeLight, timeRegular) = (document.AddFont(fonts.TimeLight), document.AddFont(fonts.TimeRegular));
        var flow = new PdfFlow(document, PdfPaper.MarginX, PdfPaper.MarginTop, PdfPaper.MarginX, PdfPaper.MarginBottom);
        var markdown = new PdfMarkdown(flow, set, style) { ImageOf = images?.Invoke(document) };
        var left = flow.Left;

        // The head, as wide as the sheet: the date, the summary, the day at a glance.
        markdown.PlainRow(date, set.Bold, 16, style.Ink, 0);
        if (input.Summary.Length > 0)
        {
            markdown.PlainRow(input.Summary.ToUpper(input.Culture), timeRegular, 9.5, style.Muted, 0);
        }

        Strip(input, flow, markdown.Place(DayStripLayout.Height + 14, 0) + 6, timeRegular, style);
        var rule = markdown.Place(10, 0);
        flow.Page.Line(left, rule + 3, flow.Right, rule + 3, 1.2, style.Ink);

        // The timeline: the text of every event starts on the same vertical, right of the three columns.
        var lanesLeft = left + TimeWidth;
        flow.Left = lanesLeft + (page.LaneCount * LaneStep) + SwatchColumn;
        var laneColor = PdfPaper.Color(input.ColorOf(TagName.ClaudeCode));
        var headerLine = -1; // the header whose first row was drawn
        var gap = false;     // the row being placed is the room under an event
        markdown.RowPlaced = row =>
        {
            if (page.SectionAt(row.Line) is not { } section)
            {
                return;
            }

            var header = !gap && row.Line == section.FirstLine && headerLine != row.Line;
            var middle = row.Top + ((row.Bottom - row.Top) / 2);
            for (var l = 0; l < section.Lanes.Count; l++)
            {
                var x = lanesLeft + (l * LaneStep) + (LaneStep / 2);
                Lane(row.Page, section.Lanes[l], header, gap, x, row.Top, middle, row.Bottom, laneColor);
            }

            if (!header)
            {
                return;
            }

            headerLine = row.Line;
            // The time: the hour large and light, the minutes small beside it; where something ended, smaller and muted.
            var end = section.Kind is DayEventKind.TurnEnd or DayEventKind.NoteEdit;
            var size = end ? 11.5 : 16;
            var color = end ? style.Muted : style.Quote;
            var hours = section.Hours.ToString("00", CultureInfo.InvariantCulture);
            var minutes = section.Minutes.ToString("00", CultureInfo.InvariantCulture);
            var baseline = row.Top + (HeaderSize * 1.5) - 3.6 + (end ? 0 : 1.6);
            var right = lanesLeft - 5;
            var minutesWidth = timeRegular.Font.Measure(minutes, size * 0.46);
            row.Page.Text(timeRegular, size * 0.46, right - minutesWidth, baseline, minutes, color);
            row.Page.Text(timeLight, size, right - minutesWidth - 1.5 - timeLight.Font.Measure(hours, size), baseline, hours, color);
            if (section.Kind != DayEventKind.TurnEnd)
            {
                var swatch = PdfPaper.Color(input.ColorOf(section.Tag));
                row.Page.FillRect(flow.Left - SwatchColumn + 2, row.Top + (HeaderSize * 0.75) - (Swatch / 2) + 0.6, Swatch, Swatch, swatch);
            }
        };

        var folds = QuoteFold.Merge(page.Folds, QuoteFold.Find(page.Lines));
        folds.RemoveAll(f => input.OpenFolds.Contains(f.FirstLine));
        for (var s = 0; s < page.Sections.Count; s++)
        {
            var section = page.Sections[s];
            var last = section.LastLine;
            while (last > section.FirstLine && string.IsNullOrWhiteSpace(page.Lines[last]))
            {
                last--; // the room between two events is a row of its own, below
            }

            // A header is not left alone at the foot of a page.
            flow.Need((HeaderSize * 1.5) + (last > section.FirstLine ? markdown.LineHeight * 2 : 0));
            markdown.PlainRow(page.Lines[section.FirstLine], set.Bold, HeaderSize, end(section) ? style.Muted : style.Quote, section.FirstLine);
            markdown.Render(page.Lines, section.FirstLine + 1, last - section.FirstLine, LineState.Normal, folds);
            if (s + 1 == page.Sections.Count)
            {
                break;
            }

            var joined = page.Sections[s + 1].Joined;
            gap = true;
            var top = markdown.Place(joined ? JoinedGapHeight : GapHeight, section.FirstLine);
            gap = false;
            if (!joined)
            {
                var y = top + (GapHeight / 2);
                flow.Page.Line(left, y, lanesLeft, y, 0.6, style.Rule);
                flow.Page.Line(flow.Left - SwatchColumn, y, flow.Right, y, 0.6, style.Rule);
                // The rule stops at the lanes that run on, so that they stay whole.
                for (var l = 0; l < page.LaneCount; l++)
                {
                    if (l >= section.Lanes.Count || !Runs(section.Lanes[l]))
                    {
                        flow.Page.Line(lanesLeft + (l * LaneStep), y, lanesLeft + ((l + 1) * LaneStep), y, 0.6, style.Rule);
                    }
                }
            }
        }

        flow.Left = left;
        PdfPaper.Footer(document, set.Regular, "WolfMark · " + input.Day.ToString("d", input.Culture), style.Muted);
        return document.Save();

        static bool end(DaySection section) => section.Kind is DayEventKind.TurnEnd or DayEventKind.NoteEdit;
    }

    /// <summary>The lane runs on under this event.</summary>
    private static bool Runs(DayLane lane) => lane is DayLane.Start or DayLane.Run;

    /// <summary>
    /// A lane beside one row, by the rules of the screen (<c>TimelineMargin</c>): a dot where a turn starts, a ring
    /// where it ends, a line while it runs, a dashed tail under one with no end yet, a struck ring for one the user stopped.
    /// </summary>
    private static void Lane(PdfPage page, DayLane mark, bool header, bool gap, double x, double top, double middle, double bottom, PdfColor color)
    {
        // Rows meet edge to edge: a hair of overlap, or a viewer shows a seam in the lane between them.
        const double Overlap = 0.3;
        if (!header)
        {
            if (Runs(mark))
            {
                page.Line(x, top - Overlap, x, bottom + Overlap, LaneWidth, color);
            }
            else if (mark == DayLane.Open && !gap)
            {
                page.Line(x, top, x, bottom, LaneWidth, color, dash: 1.6);
            }

            return;
        }

        switch (mark)
        {
            case DayLane.Run:
                page.Line(x, top - Overlap, x, bottom + Overlap, LaneWidth, color);
                break;
            case DayLane.Start:
                page.Line(x, middle, x, bottom + Overlap, LaneWidth, color);
                page.Circle(x, middle, 3.2, color);
                break;
            case DayLane.End:
                page.Line(x, top - Overlap, x, middle, LaneWidth, color);
                page.Circle(x, middle, 2.6, PdfColor.White, color, LaneWidth);
                break;
            case DayLane.Open:
                page.Line(x, middle, x, bottom, LaneWidth, color, dash: 1.6);
                page.Circle(x, middle, 3.2, color);
                break;
            case DayLane.Interrupted:
                page.Circle(x, middle, 2.9, PdfColor.White, color, 1.4);
                page.Line(x - 3.6, middle + 3.6, x + 3.6, middle - 3.6, 1.4, color);
                break;
        }
    }

    /// <summary>The 24 hours of the day (<see cref="DayStripLayout"/>): the hours, what is outside working time, the bands, now.</summary>
    private static void Strip(DayPdfInput input, PdfFlow flow, double top, PdfFont font, PdfMarkdownStyle style)
    {
        var page = flow.Page;
        var (x0, width) = (flow.Left, flow.Width);
        var offHours = new PdfColor(0xEC, 0xEB, 0xE6);
        foreach (var (from, to) in input.OffHours)
        {
            var (a, b) = (DayStripLayout.X(from, width), DayStripLayout.X(to, width));
            page.FillRect(x0 + a, top + DayStripLayout.ZonesTop, b - a, DayStripLayout.ZonesHeight, offHours);
        }

        for (var hour = 0; hour <= 24; hour++)
        {
            var x = x0 + DayStripLayout.X(hour * 60, width);
            var major = hour % 3 == 0;
            page.Line(x, top + DayStripLayout.LabelHeight, x, top + DayStripLayout.ZonesTop + DayStripLayout.ZonesHeight, 0.5, major ? style.Rule : style.Rule.Faded(0.55));
            if (major)
            {
                var label = hour.ToString(CultureInfo.InvariantCulture);
                page.Text(font, 7.5, hour == 24 ? x - 2 - font.Font.Measure(label, 7.5) : x + 2, top + 9, label, style.Muted);
            }
        }

        foreach (var bar in DayStripLayout.Bars(input.Strip, width))
        {
            page.FillRect(x0 + bar.X, top + bar.Y, bar.Width, bar.Height, PdfPaper.Color(input.ColorOf(bar.Band.Tag)).Faded(bar.Opacity));
        }

        if (input.Strip.Now is { } now)
        {
            var x = x0 + Math.Min(width - 1, DayStripLayout.X(now, width));
            page.Line(x, top + DayStripLayout.LabelHeight, x, top + DayStripLayout.ZonesTop + DayStripLayout.ZonesHeight, 1.4, style.Ink);
        }
    }
}
