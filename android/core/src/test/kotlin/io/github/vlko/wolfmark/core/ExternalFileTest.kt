package io.github.vlko.wolfmark.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.time.LocalDateTime

/** A file opened from another app and its copy among the notes (M12-21, ADR 0021). */
class ExternalFileTest {
    private val now = LocalDateTime.of(2026, 12, 14, 9, 5, 27)

    @Test
    fun namesAreCleanedAsTheSharedVectorsSay() {
        val names = JSONObject(File(System.getProperty("wolfmark.testdata"), "external-names.json").readText()).getJSONArray("names")
        assertTrue(names.length() > 50)
        for (i in 0 until names.length()) {
            val v = names.getJSONObject(i)
            val name = v.getString("name")
            assertEquals(name, if (v.isNull("expected")) null else v.getString("expected"), ExternalName.clean(name))
        }
    }

    @Test
    fun aCleanedNameIsANoteOfItsDayButNeverOneWithATimeOfItsOwn() {
        val names = JSONObject(File(System.getProperty("wolfmark.testdata"), "external-names.json").readText()).getJSONArray("names")
        for (i in 0 until names.length()) {
            val cleaned = ExternalName.clean(names.getJSONObject(i).getString("name")) ?: continue
            val path = NotePath.parse("2026/12/14/$cleaned")
            assertEquals(cleaned, "2026/12/14/$cleaned", path?.relativePath)
            assertFalse(cleaned, path!!.isStandard)
            assertEquals("cleaning twice changes nothing", cleaned, ExternalName.clean(cleaned))
        }
    }

    @Test
    fun halvesOfCharactersAndNoNameAtAllAreNoName() {
        assertNull(ExternalName.clean(null))
        assertEquals("ab.md", ExternalName.clean("a\uD83Db.md"))
        assertEquals("ab.md", ExternalName.clean("a\uDE80b.md"))
    }

    @Test
    fun markdownIsToldByTheNameAndOnlyThenByTheType() {
        assertTrue(ExternalFile.isMarkdown("notes.md", null))
        assertTrue(ExternalFile.isMarkdown("NOTES.MARKDOWN", "application/octet-stream"))
        assertTrue(ExternalFile.isMarkdown("dir/notes.md", "text/plain"))
        assertTrue(ExternalFile.isMarkdown(null, "text/markdown"))
        assertTrue(ExternalFile.isMarkdown("attachment", "text/x-markdown; charset=utf-8"))
        assertFalse(ExternalFile.isMarkdown("notes.txt", "text/plain"))
        assertFalse(ExternalFile.isMarkdown("notes.md.exe", "text/markdown"))
        assertFalse(ExternalFile.isMarkdown(null, null))
        assertFalse(ExternalFile.isMarkdown("photo.jpg", "image/jpeg"))
    }

    @Test
    fun textIsUtf8WithoutItsMarkAndAnythingElseIsNotText() {
        assertEquals("# Ahoj\r\nsvet", ExternalFile.decode(byteArrayOf(0xEF.toByte(), 0xBB.toByte(), 0xBF.toByte()) + "# Ahoj\r\nsvet".toByteArray()))
        assertEquals("žltý kôň", ExternalFile.decode("žltý kôň".toByteArray()))
        assertEquals("", ExternalFile.decode(ByteArray(0)))
        assertNull(ExternalFile.decode(byteArrayOf(0x50, 0x4B, 0x03, 0x04, 0xFF.toByte(), 0xFE.toByte())))
        assertNull(ExternalFile.decode("a\u0000b".toByteArray()))
        assertNull("UTF-16", ExternalFile.decode("ahoj".toByteArray(Charsets.UTF_16LE) + byteArrayOf(0xFF.toByte())))
    }

    @Test
    fun picturesOfAFileFromOutsideAreOnlyNamed() {
        assertEquals(
            "a `[graph]` b `[x.png]` c `[code]`",
            ExternalFile.withoutPictures("a ![graph](img/graph.png) b ![](file:///data/data/app/files/x.png \"t\") c ![co`de](https://example.com/p?x=1)"),
        )
        assertEquals("[a link](https://example.com) stays", ExternalFile.withoutPictures("[a link](https://example.com) stays"))
        assertEquals("`[\$1]`", ExternalFile.withoutPictures("![\$1](a.png)"))
    }

    @Test
    fun aFileWrittenOnWindowsIsReadWithPlainLineEnds() {
        // An attachment from Outlook: with its line ends left in, the reader showed a table as one line of text.
        val table = "| a | b |\r\n|---|---|\r\n| 1 | 2 |\r\n"
        assertEquals("| a | b |\n|---|---|\n| 1 | 2 |\n", NoteText.body(table))
        assertEquals("# T\n\n| a |\n|---|\n", NoteText.body("---\r\ntitle: x\r\n---\r\n# T\r\n\r\n| a |\r\n|---|\r\n"))
        assertEquals("old\nmac\n", NoteText.body("old\rmac\r"))
        assertEquals("plain\n", NoteText.body("plain\n"))
    }

    @Test
    fun aFileOverTheLimitIsNotReadInPart() {
        assertEquals(10, ExternalFile.read(ByteArray(10).inputStream(), 10)!!.size)
        assertNull(ExternalFile.read(ByteArray(11).inputStream(), 10))
        assertEquals(0, ExternalFile.read(ByteArray(0).inputStream())!!.size)
    }

    @Test
    fun aNewNoteIsNamedByTheTimeAndToldApartFromTheOnesKnown() {
        assertEquals("2026/12/14/0905.md", NewNote.path(now, null, emptySet()).relativePath)
        assertEquals("2026/12/14/praca_0905.md", NewNote.path(now, "praca", emptySet()).relativePath)
        assertEquals("2026/12/14/praca_090527.md", NewNote.path(now, "praca", setOf("2026/12/14/praca_0905.md")).relativePath)
        assertEquals(
            "2026/12/14/Praca_090527-2.md",
            NewNote.path(now, "Praca", setOf("2026/12/14/praca_0905.md", "2026/12/14/praca_090527.md")).relativePath,
        )
    }

    @Test
    fun aCopyKeepsTheFilesNameAndGetsANumberWhenItIsTaken() {
        assertEquals("2026/12/14/Report Q3.md", NewNote.copyPath(now, "Report Q3.md", emptySet()).relativePath)
        assertEquals("2026/12/14/Report Q3-2.md", NewNote.copyPath(now, "Report Q3.md", setOf("2026/12/14/report q3.md")).relativePath)
        assertEquals(
            "2026/12/14/Report Q3-3.md",
            NewNote.copyPath(now, "Report Q3.md", setOf("2026/12/14/report q3.md", "2026/12/14/report q3-2.md")).relativePath,
        )
        assertFalse(NewNote.copyPath(now, "Report Q3.md", emptySet()).isStandard)
        // The same name on another day is another note.
        assertEquals("2026/12/14/Report Q3.md", NewNote.copyPath(now, "Report Q3.md", setOf("2026/12/13/report q3.md")).relativePath)
    }

    @Test
    fun aCopyWithoutAUsableNameIsNamedLikeANewNote() {
        assertEquals("2026/12/14/0905.md", NewNote.copyPath(now, null, emptySet()).relativePath)
        assertEquals("2026/12/14/0905.md", NewNote.copyPath(now, "2024.md", emptySet()).relativePath)
        assertEquals("2026/12/14/090527.md", NewNote.copyPath(now, "praca_1403.md", setOf("2026/12/14/0905.md")).relativePath)
        assertEquals("2026/12/14/passwd.md", NewNote.copyPath(now, "../../../etc/passwd.md", emptySet()).relativePath)
    }
}
