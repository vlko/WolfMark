package io.github.vlko.wolfmark.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.time.LocalDate
import java.time.LocalTime

/**
 * `testdata/note-templates.json` is what the desktop's `NoteTemplate` is tested against too: a template gives the
 * same note on the computer and on the phone (M9-05, ADR 0024).
 */
class NoteTemplateTest {
    private val vectors = JSONObject(File(System.getProperty("wolfmark.testdata"), "note-templates.json").readText())
    private val defaults = vectors.getJSONObject("defaults")

    private fun field(v: JSONObject, name: String): Any? = (if (v.has(name)) v else defaults).opt(name).takeUnless { it == JSONObject.NULL }

    private fun context(v: JSONObject): TemplateContext {
        val older = (if (v.has("olderNotes")) v else defaults).getJSONArray("olderNotes")
        return TemplateContext(
            LocalDate.parse(field(v, "date") as String),
            LocalTime.parse(field(v, "time") as String),
            field(v, "tag") as String?,
            if (field(v, "language") == "sk") TemplateLanguage.SLOVAK else TemplateLanguage.ENGLISH,
            field(v, "previous") as String,
            field(v, "openTasks") as String,
            List(older.length()) { older.getString(it) },
        )
    }

    @Test
    fun templatesAreFilledInAsListed() {
        val all = vectors.getJSONArray("expand")
        assertTrue(all.length() > 30)
        for (i in 0 until all.length()) {
            val v = all.getJSONObject(i)
            val name = v.getString("name")
            val result = NoteTemplate.expand(v.getString("template"), context(v))
            assertEquals(name, v.getString("expected"), result.text)
            assertEquals(name, v.getInt("caret"), result.caret)
        }
    }

    @Test
    fun aTemplateSaysWhatItNeedsFromOtherNotes() {
        val all = vectors.getJSONArray("expand")
        for (i in 0 until all.length()) {
            val v = all.getJSONObject(i)
            val listed = v.getJSONArray("needs")
            val expected = List(listed.length()) {
                when (val need = listed.getString(it)) {
                    "previous" -> TemplateNeed.PREVIOUS
                    "openTasks" -> TemplateNeed.OPEN_TASKS
                    "number" -> TemplateNeed.NUMBER
                    else -> error(need)
                }
            }.toSet()
            assertEquals(v.getString("name"), expected, NoteTemplate.needs(v.getString("template")))
        }
    }

    @Test
    fun onlyAsManyOlderNotesAsTheLimitAreLookedThrough() {
        val older = List(NoteTemplate.MAX_OLDER_NOTES) { "nothing here" } + "# Standup 5"
        val context = TemplateContext(LocalDate.of(2026, 12, 17), LocalTime.MIDNIGHT, "t", TemplateLanguage.ENGLISH, olderNotes = older)
        assertEquals("# Standup 1", NoteTemplate.expand("# Standup {{number}}", context).text)
        assertEquals("# Standup 6", NoteTemplate.expand("# Standup {{number}}", context.copy(olderNotes = older.drop(1))).text)
    }
}
