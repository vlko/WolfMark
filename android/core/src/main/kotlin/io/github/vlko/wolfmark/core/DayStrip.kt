package io.github.vlko.wolfmark.core

import java.time.DayOfWeek

enum class DayBandKind { NOTE, TURN }

/**
 * A stretch of the day on the strip. Minutes of the day, [end] at most 24 h.
 *
 * @param row the row within its zone (notes, turns): what overlaps in time is in different rows
 * @param event the event of the page a tap on the band leads to: the note, the prompt
 * @param open a turn with no end yet: it runs to now (today) or is a mark at its start
 */
data class DayBand(
    val kind: DayBandKind, val start: Int, val end: Int, val row: Int, val tag: String?, val project: String?, val event: Int, val open: Boolean,
    /** A turn the user stopped: it runs to where it was stopped, drawn fainter than one that finished. */
    val interrupted: Boolean = false,
)

/**
 * The day at a glance (the desktop's `DayStrip`): the 24 hours as one strip above the day page. A turn of a Claude
 * Code session is a band from its prompt to its end; a note is one from where it was created to where it was last
 * changed that day (an estimate). A zone – notes, turns – has as many rows as the day needs at once, with no limit;
 * whoever draws it shares the zone's height among them. Held to the desktop by `testdata/day-timeline.json`.
 */
class DayStrip private constructor(
    val bands: List<DayBand>,
    val noteRows: Int,
    val turnRows: Int,
    private val times: IntArray,
    /** The minute of now when the day is today; null for another day. */
    val now: Int?,
) {
    /** The event a minute of the strip leads to: the first one at or after it, else the last; -1 on an empty day. */
    fun eventAt(minute: Int): Int {
        for (i in times.indices) if (times[i] >= minute) return i
        return times.size - 1
    }

    companion object {
        const val DAY_MINUTES = 24 * 60

        /** Rows drawn apart in a zone; bands of the rows past them are drawn over the last one. */
        const val MAX_DRAWN_ROWS = 12

        val EMPTY = DayStrip(emptyList(), 0, 0, IntArray(0), null)

        private fun clamp(minute: Int) = minute.coerceIn(0, DAY_MINUTES)

        /** @param nowMinute the minute of the day it is now, when the page is today's: an open turn runs up to it */
        fun from(page: DayPage, nowMinute: Int?): DayStrip {
            val events = page.events
            val now = nowMinute?.let { clamp(it) }
            if (events.isEmpty()) return if (now == null) EMPTY else DayStrip(emptyList(), 0, 0, IntArray(0), now)

            val bands = ArrayList<DayBand>()
            val times = IntArray(events.size)
            val noteRows = ArrayList<RowState>() // the last band of each row
            val turnRows = ArrayList<RowState>()
            val rowOfSession = HashMap<String, Int>()
            for ((i, e) in events.withIndex()) {
                val start = clamp(e.time)
                times[i] = start
                when (e.kind) {
                    DayEventKind.NOTE -> {
                        val end = if (e.partner >= 0) maxOf(start, clamp(events[e.partner].time)) else start
                        bands.add(DayBand(DayBandKind.NOTE, start, end, row(noteRows, start, end, -1, null), e.tag, null, i, false))
                    }

                    DayEventKind.NOTE_EDIT -> if (e.partner < 0) {
                        // A note of another day, changed on this one: only where it was changed is known here.
                        bands.add(DayBand(DayBandKind.NOTE, start, start, row(noteRows, start, start, -1, null), e.tag, null, i, false))
                    }

                    DayEventKind.TURN_START -> {
                        val open = e.partner < 0 && DayLane.OPEN in e.lanes
                        val until = if (e.partner < 0) e.until else null
                        if (e.partner >= 0 || open || until != null) {
                            val end = when {
                                open -> maxOf(start, clamp(nowMinute ?: start))
                                until != null -> maxOf(start, clamp(until))
                                else -> maxOf(start, clamp(events[e.partner].time))
                            }
                            val row = row(turnRows, start, end, rowOfSession[e.path] ?: -1, e.path)
                            rowOfSession[e.path] = row
                            bands.add(DayBand(DayBandKind.TURN, start, end, row, e.tag, e.project, i, open, until != null))
                        }
                    }

                    DayEventKind.TURN_END -> Unit
                }
            }
            return DayStrip(bands, noteRows.size, turnRows.size, times, now)
        }

        /** The last band of a row: until when the row is taken, when the band really ended, whose it was. */
        private class RowState(val busyUntil: Int, val end: Int, val owner: String?)

        /**
         * The row of a band: the one it would like (its session's last) when that is free, else the lowest free one,
         * else a new one. Times are minutes: a band of no length still takes its minute – two notes of the same
         * minute get a row each – but not against its own session, whose quick turns of one minute follow each other
         * in one row.
         */
        private fun row(rows: MutableList<RowState>, start: Int, end: Int, preferred: Int, owner: String?): Int {
            var row = -1
            if (preferred >= 0 && preferred < rows.size) {
                val last = rows[preferred]
                if (last.busyUntil <= start || (owner != null && last.owner == owner && last.end <= start)) row = preferred
            }
            var r = 0
            while (row < 0 && r < rows.size) {
                if (rows[r].busyUntil <= start) row = r
                r++
            }
            val state = RowState(maxOf(end, start + 1), end, owner)
            if (row < 0) {
                rows.add(state)
                return rows.size - 1
            }
            rows[row] = state
            return row
        }

        /** The part of the day in view: from the time of the first visible event to that of the last. Null for an empty page. */
        fun visibleSpan(page: DayPage, first: Int, last: Int): Pair<Int, Int>? {
            if (page.events.isEmpty()) return null
            val from = clamp(page.events[first.coerceIn(0, page.events.size - 1)].time)
            return from to maxOf(from, clamp(page.events[last.coerceIn(0, page.events.size - 1)].time))
        }
    }
}

/**
 * When the work is done (the desktop's `WorkHoursSettings`): from–to in minutes of the day, on which days of the
 * week. The strip of the day page shows what is outside. Of this phone – the desktop keeps its own.
 */
data class WorkHours(val enabled: Boolean = true, val from: Int = 8 * 60, val to: Int = 17 * 60, val days: Set<DayOfWeek> = DEFAULT_DAYS) {
    /**
     * The stretches of a day outside the working hours, in minutes of the day: the whole day when it is no working
     * day; before the start and after the end otherwise. None when switched off – or when the hours make no sense.
     */
    fun offSpans(day: DayOfWeek): List<Pair<Int, Int>> {
        val start = from.coerceIn(0, DayStrip.DAY_MINUTES)
        val end = to.coerceIn(0, DayStrip.DAY_MINUTES)
        if (!enabled || start >= end) return emptyList()
        if (day !in days) return listOf(0 to DayStrip.DAY_MINUTES)
        return buildList {
            if (start > 0) add(0 to start)
            if (end < DayStrip.DAY_MINUTES) add(end to DayStrip.DAY_MINUTES)
        }
    }

    companion object {
        val DEFAULT_DAYS: Set<DayOfWeek> = setOf(DayOfWeek.MONDAY, DayOfWeek.TUESDAY, DayOfWeek.WEDNESDAY, DayOfWeek.THURSDAY, DayOfWeek.FRIDAY)
    }
}
