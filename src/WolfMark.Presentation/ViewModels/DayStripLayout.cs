using WolfMark.Core.Notes;

namespace WolfMark.App.ViewModels;

/// <summary>A band of the strip as a rectangle. <paramref name="Opacity"/> below 1: a turn with no end yet, or bands drawn over each other.</summary>
internal readonly record struct DayStripBar(double X, double Y, double Width, double Height, double Opacity, DayBand Band);

/// <summary>
/// Where things are on the strip of the day (M9-02): the same in both apps. The strip is always as high –
/// <see cref="Height"/> – whatever the day holds: the hours' labels and the zones under them. There is a zone for
/// notes and one for Claude Code, but only for what the day has: a day of notes alone (or the notebook of someone
/// who does not use Claude Code) gives the notes all of the height, and the other way round. A zone shares its
/// height evenly among the rows its day needs (ten sessions at once get a tenth each); past
/// <see cref="DayStrip.MaxDrawnRows"/> the rest is drawn over the last row, see-through.
/// </summary>
internal static class DayStripLayout
{
    public const double LabelHeight = 13;
    public const double Gap = 3;

    /// <summary>The height the zones share.</summary>
    public const double ZonesHeight = 51;

    /// <summary>Of <see cref="ZonesHeight"/> when a day has both: the notes' part; the rest, less the gap, is Claude Code's.</summary>
    public const double NotesShare = 18;

    /// <summary>A band is never thicker: one note alone in the whole height would be a block, not a mark.</summary>
    public const double MaxBarHeight = 22;

    /// <summary>A band is never narrower: a note written in a minute can still be seen and hit.</summary>
    public const double MinBandWidth = 4;

    /// <summary>The frame of what is in view stands this far out of the zones, above and below.</summary>
    public const double FrameOutset = 2;

    public const double ZonesTop = LabelHeight + Gap;

    /// <summary>With room under the zones for the frame's lower edge: on the strip's own edge it was cut at some widths.</summary>
    public const double Height = ZonesTop + ZonesHeight + FrameOutset + 1;

    public const double FrameTop = ZonesTop - FrameOutset;
    public const double FrameHeight = ZonesHeight + (2 * FrameOutset);

    /// <summary>The zones of a day: each one's top and height; a zone the day has nothing for has no height.</summary>
    public static (double NotesTop, double NotesHeight, double TurnsTop, double TurnsHeight) Zones(DayStrip strip)
    {
        var (notes, turns) = (strip.NoteRows > 0, strip.TurnRows > 0);
        return (notes, turns) switch
        {
            (true, true) => (ZonesTop, NotesShare, ZonesTop + NotesShare + Gap, ZonesHeight - NotesShare - Gap),
            (true, false) => (ZonesTop, ZonesHeight, ZonesTop + ZonesHeight, 0),
            (false, true) => (ZonesTop, 0, ZonesTop, ZonesHeight),
            _ => (ZonesTop, 0, ZonesTop, 0),
        };
    }

    public static double X(int minute, double width) => Math.Clamp(minute, 0, DayStrip.DayMinutes) * width / DayStrip.DayMinutes;

    public static int MinuteAt(double x, double width) =>
        width <= 0 ? 0 : (int)Math.Clamp(Math.Round(x * DayStrip.DayMinutes / width), 0, DayStrip.DayMinutes);

    public static List<DayStripBar> Bars(DayStrip strip, double width)
    {
        var bars = new List<DayStripBar>(strip.Bands.Count);
        var zones = Zones(strip);
        foreach (var band in strip.Bands)
        {
            var (top, zone, rows) = band.Kind == DayBandKind.Note ? (zones.NotesTop, zones.NotesHeight, strip.NoteRows) : (zones.TurnsTop, zones.TurnsHeight, strip.TurnRows);
            var drawn = Math.Clamp(rows, 1, DayStrip.MaxDrawnRows);
            // Few rows in a high zone: the bands keep a thickness that reads as a mark and stand in its middle.
            var rowHeight = Math.Min(MaxBarHeight, zone / drawn);
            top += (zone - (rowHeight * drawn)) / 2;
            var row = Math.Min(band.Row, drawn - 1);
            var shared = rows > drawn && band.Row >= drawn - 1;
            var x = X(band.Start, width);
            var w = Math.Max(MinBandWidth, X(band.End, width) - x);
            if (x + w > width)
            {
                x = Math.Max(0, width - w); // the last minutes of the day: the least width still fits
            }

            // A hair between rows that are thick enough to spare it.
            var height = rowHeight >= 5 ? rowHeight - 1 : rowHeight;
            bars.Add(new DayStripBar(x, top + (row * rowHeight), w, height, band.Open || band.Interrupted ? 0.45 : shared ? 0.6 : 1, band));
        }

        return bars;
    }

    /// <summary>
    /// The event a click at a point of the strip leads to: the band under it (the one drawn last wins), else the
    /// first event from that time on. -1 on an empty day.
    /// </summary>
    public static int SectionAt(DayStrip strip, IReadOnlyList<DayStripBar> bars, double x, double y, double width)
    {
        for (var i = bars.Count - 1; i >= 0; i--)
        {
            var b = bars[i];
            if (x >= b.X && x <= b.X + b.Width && y >= b.Y && y <= b.Y + b.Height)
            {
                return b.Band.Section;
            }
        }

        return strip.SectionAt(MinuteAt(x, width));
    }

    /// <summary>The frame of what is in view: from–to as x and width, never narrower than a band.</summary>
    public static (double X, double Width) Frame(int from, int to, double width)
    {
        var x = X(from, width);
        var w = Math.Max(MinBandWidth + 2, X(to, width) - x);
        return (Math.Max(0, Math.Min(x - 1, width - w)), w);
    }
}
