package io.github.vlko.wolfmark.core

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.time.DayOfWeek

/**
 * The day page as the desktop makes it (`testdata/day-timeline.json`, M12-30): the same day is the same timeline –
 * events, lanes, folds – and the same strip of the 24 hours on the computer and on the phone.
 */
class DayPageTest {
    private fun JSONObject.text(name: String): String? = if (isNull(name)) null else getString(name)
    private fun JSONObject.int(name: String): Int? = if (isNull(name)) null else getInt(name)
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
    private fun JSONArray.strings() = (0 until length()).map { getString(it) }

    private val kinds = mapOf(DayEventKind.NOTE to "Note", DayEventKind.NOTE_EDIT to "NoteEdit", DayEventKind.TURN_START to "TurnStart", DayEventKind.TURN_END to "TurnEnd")
    private val marks = mapOf(DayLane.NONE to '.', DayLane.START to 'S', DayLane.RUN to '|', DayLane.END to 'E', DayLane.OPEN to 'O', DayLane.INTERRUPTED to 'X')

    @Test
    fun aDayIsTheTimelineAndTheStripOfTheDesktop() {
        val cases = JSONObject(File(System.getProperty("wolfmark.testdata"), "day-timeline.json").readText()).getJSONArray("cases").objects()
        assertTrue(cases.size >= 18)
        for (c in cases) {
            val name = c.getString("name")
            val notes = c.getJSONArray("notes").objects().map { n ->
                DayNote(n.getString("path"), n.getInt("created"), n.text("tag"), n.getString("title"), n.getBoolean("session"), n.text("text"), n.int("modified"), n.getBoolean("createdToday"))
            }

            val page = DayPage.compose(notes)
            val strip = DayStrip.from(page, c.int("now"))

            val expected = c.getJSONArray("events").objects().map { e ->
                "${e.getString("time")} ${e.getString("kind")} [${e.getString("lanes")}] p${e.getInt("partner")} " +
                    "${if (e.getBoolean("joined")) "joined " else ""}${e.getString("path")}:${e.getInt("line")} " +
                    "fold ${e.int("fold") ?: "-"} | ${e.getString("header")} | ${e.getJSONArray("body").strings().joinToString("⏎")}"
            }
            val actual = page.events.map { e ->
                "${e.timeText} ${kinds[e.kind]} [${e.lanes.map { marks[it] }.joinToString("")}] p${e.partner} " +
                    "${if (e.joined) "joined " else ""}${e.path}:${e.sourceLine} fold ${e.fold ?: "-"} | ${e.header} | ${e.body.joinToString("⏎")}"
            }
            assertEquals(name, expected.joinToString("\n"), actual.joinToString("\n"))
            assertEquals(name, c.getInt("laneCount"), page.laneCount)
            assertEquals(name, c.getInt("noteCount"), page.noteCount)
            assertEquals(name, c.getInt("turnCount"), page.turnCount)
            assertEquals(name, c.getInt("workedSeconds"), page.workedSeconds)

            val bands = strip.bands.map { b -> "${if (b.kind == DayBandKind.NOTE) "Note" else "Turn"} ${b.start}-${b.end} r${b.row} e${b.event}${if (b.open) " open" else ""}${if (b.interrupted) " interrupted" else ""}" }
            assertEquals(name, c.getJSONArray("bands").strings(), bands)
            assertEquals(name, c.getInt("noteRows"), strip.noteRows)
            assertEquals(name, c.getInt("turnRows"), strip.turnRows)
        }
    }

    @Test
    fun aMinuteOfTheStripLeadsToTheFirstEventFromItOn() {
        val page = DayPage.compose(listOf(
            DayNote("a.md", 540, null, "a", false, "A"), DayNote("b.md", 720, null, "b", false, "B"), DayNote("c.md", 1080, null, "c", false, "C"),
        ))
        val strip = DayStrip.from(page, null)
        assertEquals(0, strip.eventAt(0))
        assertEquals(0, strip.eventAt(540))
        assertEquals(1, strip.eventAt(541))
        assertEquals(2, strip.eventAt(1079))
        assertEquals(2, strip.eventAt(1400))
        assertEquals(-1, DayStrip.EMPTY.eventAt(600))
        assertEquals(540 to 720, DayStrip.visibleSpan(page, 0, 1))
        assertEquals(720 to 1080, DayStrip.visibleSpan(page, 1, 50))
        assertNull(DayStrip.visibleSpan(DayPage.EMPTY, 0, 3))
        assertEquals(615, DayStrip.from(DayPage.EMPTY, 615).now)
    }

    private fun session(i: Int, from: String, to: String) =
        DayNote("s$i.md", 0, "ClaudeCode", "p$i", true, "# p$i\n\n### $from\n\nPrompt.\n\n> $from – $to · 5 min\n")

    @Test
    fun theStripIsAsHighWhateverTheDayHoldsAndAZoneExistsOnlyForWhatItHas() {
        val width = 1440.0 // a dp a minute
        val plain = DayNote("n.md", 540, "praca", "n", false, "text", 600)
        val bottom = DayStripLayout.ZONES_TOP + DayStripLayout.ZONES_HEIGHT

        val both = DayStripLayout.zones(DayStrip.from(DayPage.compose(listOf(plain, session(0, "10:00", "11:00"))), null))
        assertEquals(DayStripLayout.NOTES_SHARE, both.notesHeight, 0.0)
        assertEquals(bottom, both.turnsTop + both.turnsHeight, 0.001)

        val notes = DayStrip.from(DayPage.compose(listOf(plain)), null)
        assertEquals(DayStripLayout.ZONES_HEIGHT, DayStripLayout.zones(notes).notesHeight, 0.0)
        assertEquals(0.0, DayStripLayout.zones(notes).turnsHeight, 0.0)
        val bar = DayStripLayout.bars(notes, width).single()
        assertEquals(DayStripLayout.MAX_BAR_HEIGHT - 1, bar.height, 0.0) // one band alone keeps a thickness …
        assertEquals(DayStripLayout.ZONES_TOP + (DayStripLayout.ZONES_HEIGHT - DayStripLayout.MAX_BAR_HEIGHT) / 2, bar.y, 0.001) // … in the middle
        assertEquals(540.0, bar.x, 0.001)
        assertEquals(60.0, bar.width, 0.001)

        val ten = DayStripLayout.bars(DayStrip.from(DayPage.compose((0 until 10).map { session(it, "10:0$it", "11:00") }), null), width)
        assertEquals(10, ten.map { it.y }.distinct().size)
        assertTrue(ten.all { it.y >= DayStripLayout.ZONES_TOP - 0.001 && it.y + it.height <= bottom + 0.001 })

        val many = DayStripLayout.bars(DayStrip.from(DayPage.compose((0 until 15).map { session(it, "10:%02d".format(it), "11:00") }), null), width)
        assertEquals(DayStrip.MAX_DRAWN_ROWS, many.map { it.y }.distinct().size)
        assertEquals(4, many.count { it.opacity < 1 })

        // A tap: the band under it, else the first event from that time on.
        val day = DayPage.compose(listOf(plain, session(0, "10:30", "11:00")))
        val strip = DayStrip.from(day, null)
        val bars = DayStripLayout.bars(strip, width)
        val turn = bars.single { it.band.kind == DayBandKind.TURN }
        assertEquals(DayEventKind.TURN_START, day.events[DayStripLayout.eventAt(strip, bars, 640.0, turn.y + 1, width)].kind)
        assertEquals(DayEventKind.NOTE, day.events[DayStripLayout.eventAt(strip, bars, 560.0, bars[0].y + 1, width)].kind)
        assertEquals(DayEventKind.TURN_END, day.events[DayStripLayout.eventAt(strip, bars, 650.0, 2.0, width)].kind)
        assertEquals(-1, DayStripLayout.eventAt(DayStrip.EMPTY, emptyList(), 10.0, 10.0, width))

        val (x, w) = DayStripLayout.frame(1440, 1440, width)
        assertTrue(x + w <= width)
        assertTrue(DayStripLayout.FRAME_TOP + DayStripLayout.FRAME_HEIGHT < DayStripLayout.HEIGHT)
    }

    @Test
    fun workingHoursLeaveTheRestOfTheDayOff() {
        val hours = WorkHours()
        assertEquals(listOf(0 to 480, 1020 to 1440), hours.offSpans(DayOfWeek.WEDNESDAY))
        assertEquals(listOf(0 to 1440), hours.offSpans(DayOfWeek.SATURDAY))
        assertEquals(emptyList<Pair<Int, Int>>(), hours.copy(enabled = false).offSpans(DayOfWeek.SATURDAY))
        assertEquals(emptyList<Pair<Int, Int>>(), hours.copy(from = 600, to = 600).offSpans(DayOfWeek.MONDAY))
        assertEquals(emptyList<Pair<Int, Int>>(), hours.copy(from = 1020, to = 480).offSpans(DayOfWeek.MONDAY))
        assertEquals(emptyList<Pair<Int, Int>>(), hours.copy(from = 0, to = 1440).offSpans(DayOfWeek.MONDAY))
        assertEquals(listOf(0 to 360), hours.copy(from = 360, to = 5000).offSpans(DayOfWeek.MONDAY))
        assertEquals(listOf(0 to 480, 1020 to 1440), hours.copy(days = setOf(DayOfWeek.SUNDAY)).offSpans(DayOfWeek.SUNDAY))
    }
}
