package io.github.vlko.wolfmark.core

/** A band of the strip as a rectangle. [opacity] below 1: a turn with no end yet, or bands drawn over each other. */
data class DayStripBar(val x: Double, val y: Double, val width: Double, val height: Double, val opacity: Double, val band: DayBand)

/**
 * Where things are on the strip of the day (the desktop's `DayStripLayout`, in the same units – dp here, pixels
 * there). The strip is always as high whatever the day holds: the hours' labels and the zones under them. There is
 * a zone for notes and one for Claude Code, but only for what the day has: a day of notes alone gives the notes all
 * of the height. A zone shares its height evenly among the rows its day needs; past [DayStrip.MAX_DRAWN_ROWS] the
 * rest is drawn over the last row, see-through.
 */
object DayStripLayout {
    const val LABEL_HEIGHT = 13.0
    const val GAP = 3.0

    /** The height the zones share. */
    const val ZONES_HEIGHT = 51.0

    /** Of [ZONES_HEIGHT] when a day has both: the notes' part; the rest, less the gap, is Claude Code's. */
    const val NOTES_SHARE = 18.0

    /** A band is never thicker: one note alone in the whole height would be a block, not a mark. */
    const val MAX_BAR_HEIGHT = 22.0

    /** A band is never narrower: a note written in a minute can still be seen and hit. */
    const val MIN_BAND_WIDTH = 4.0

    /** The frame of what is in view stands this far out of the zones, above and below. */
    const val FRAME_OUTSET = 2.0

    const val ZONES_TOP = LABEL_HEIGHT + GAP
    const val HEIGHT = ZONES_TOP + ZONES_HEIGHT + FRAME_OUTSET + 1
    const val FRAME_TOP = ZONES_TOP - FRAME_OUTSET
    const val FRAME_HEIGHT = ZONES_HEIGHT + 2 * FRAME_OUTSET

    class Zones(val notesTop: Double, val notesHeight: Double, val turnsTop: Double, val turnsHeight: Double)

    /** The zones of a day: each one's top and height; a zone the day has nothing for has no height. */
    fun zones(strip: DayStrip): Zones = when {
        strip.noteRows > 0 && strip.turnRows > 0 -> Zones(ZONES_TOP, NOTES_SHARE, ZONES_TOP + NOTES_SHARE + GAP, ZONES_HEIGHT - NOTES_SHARE - GAP)
        strip.noteRows > 0 -> Zones(ZONES_TOP, ZONES_HEIGHT, ZONES_TOP + ZONES_HEIGHT, 0.0)
        strip.turnRows > 0 -> Zones(ZONES_TOP, 0.0, ZONES_TOP, ZONES_HEIGHT)
        else -> Zones(ZONES_TOP, 0.0, ZONES_TOP, 0.0)
    }

    fun x(minute: Int, width: Double): Double = minute.coerceIn(0, DayStrip.DAY_MINUTES) * width / DayStrip.DAY_MINUTES

    fun minuteAt(x: Double, width: Double): Int =
        if (width <= 0) 0 else Math.round(x * DayStrip.DAY_MINUTES / width).toInt().coerceIn(0, DayStrip.DAY_MINUTES)

    fun bars(strip: DayStrip, width: Double): List<DayStripBar> {
        val zones = zones(strip)
        return strip.bands.map { band ->
            val note = band.kind == DayBandKind.NOTE
            val zone = if (note) zones.notesHeight else zones.turnsHeight
            val rows = if (note) strip.noteRows else strip.turnRows
            val drawn = rows.coerceIn(1, DayStrip.MAX_DRAWN_ROWS)
            // Few rows in a high zone: the bands keep a thickness that reads as a mark and stand in its middle.
            val rowHeight = minOf(MAX_BAR_HEIGHT, zone / drawn)
            val top = (if (note) zones.notesTop else zones.turnsTop) + (zone - rowHeight * drawn) / 2
            val row = minOf(band.row, drawn - 1)
            val shared = rows > drawn && band.row >= drawn - 1
            var x = x(band.start, width)
            val w = maxOf(MIN_BAND_WIDTH, x(band.end, width) - x)
            if (x + w > width) x = maxOf(0.0, width - w) // the last minutes of the day: the least width still fits
            // A hair between rows that are thick enough to spare it.
            val height = if (rowHeight >= 5) rowHeight - 1 else rowHeight
            DayStripBar(x, top + row * rowHeight, w, height, if (band.open || band.interrupted) 0.45 else if (shared) 0.6 else 1.0, band)
        }
    }

    /** The event a tap at a point of the strip leads to: the band under it (the one drawn last wins), else the first event from that time on. -1 on an empty day. */
    fun eventAt(strip: DayStrip, bars: List<DayStripBar>, x: Double, y: Double, width: Double): Int {
        for (b in bars.asReversed()) {
            if (x >= b.x && x <= b.x + b.width && y >= b.y && y <= b.y + b.height) return b.band.event
        }
        return strip.eventAt(minuteAt(x, width))
    }

    /** The frame of what is in view: from–to as x and width, never narrower than a band. */
    fun frame(from: Int, to: Int, width: Double): Pair<Double, Double> {
        val x = x(from, width)
        val w = maxOf(MIN_BAND_WIDTH + 2, x(to, width) - x)
        return maxOf(0.0, minOf(x - 1, width - w)) to w
    }
}
