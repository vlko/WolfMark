package io.github.vlko.wolfmark.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * The prompts of a Claude Code session note, read as the desktop reads them (`testdata/session-turns.json`): the
 * day page shows the same turns at the same times on the computer and on the phone.
 */
class SessionNoteTurnsTest {
    private fun describe(t: JSONObject) = listOf(
        t.getInt("heading"), t.getInt("start"), t.getInt("promptLine"), t.getInt("promptCount"), t.getInt("quoteLine"), t.getInt("quoteCount"),
        if (t.isNull("end")) "-" else t.getInt("end"),
        "[" + (if (t.isNull("duration")) "" else t.getString("duration")) + "]",
        "[" + (if (t.isNull("mark")) "" else t.getString("mark")) + "]",
        "[" + t.getString("counts") + "]", t.getInt("tailLine"), t.getInt("tailCount"),
    ).joinToString(" ")

    private fun describe(t: SessionTurn) = listOf(
        t.headingLine, t.start, t.promptLine, t.promptCount, t.quoteLine, t.quoteCount, t.end ?: "-",
        "[" + (t.duration ?: "") + "]", "[" + (t.mark ?: "") + "]", "[" + t.counts + "]", t.tailLine, t.tailCount,
    ).joinToString(" ")

    @Test
    fun turnsAreReadAsTheDesktopReadsThem() {
        val cases = JSONObject(File(System.getProperty("wolfmark.testdata"), "session-turns.json").readText()).getJSONArray("cases")
        assertTrue(cases.length() >= 12)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val name = c.getString("name")
            val lines = c.getJSONArray("lines").let { a -> (0 until a.length()).map { a.getString(it) } }
            val note = SessionNoteTurns.parse(lines)
            assertEquals(name, if (c.isNull("project")) null else c.getString("project"), note.project)
            val expected = c.getJSONArray("turns").let { a -> (0 until a.length()).map { describe(a.getJSONObject(it)) } }
            assertEquals(name, expected, note.turns.map { describe(it) })
        }
    }

    @Test
    fun aDurationIsReadBackInSeconds() {
        assertEquals(12, SessionNoteTurns.parseDuration("12 s"))
        assertEquals(38 * 60, SessionNoteTurns.parseDuration("38 min"))
        assertEquals(7200, SessionNoteTurns.parseDuration("2 h"))
        assertEquals(7500, SessionNoteTurns.parseDuration("2 h 5 min"))
        assertEquals(0, SessionNoteTurns.parseDuration(""))
        assertEquals(0, SessionNoteTurns.parseDuration(null))
        assertEquals(0, SessionNoteTurns.parseDuration("soon"))
        assertEquals(0, SessionNoteTurns.parseDuration("5 days"))
    }
}
