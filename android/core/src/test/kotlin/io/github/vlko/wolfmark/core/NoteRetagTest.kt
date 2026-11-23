package io.github.vlko.wolfmark.core

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

/** A tag changed on the phone renames the note in OneDrive, as the desktop renames it (ADR 0018). */
class NoteRetagTest {
    @get:Rule
    val temp = TemporaryFolder()
    private val drive = FakeOneDrive()
    private var online = true
    private val day = "2026/11/17"
    private val note = "$day/praca_0927.md"

    private val mirror by lazy { NoteMirror(File(temp.root, "mirror")) }
    private val store by lazy { EditStore(File(temp.root, "edits")) }
    private val retag by lazy { NoteRetag(mirror, store, { if (online) drive.client() else null }, { "WolfMark" }) }

    @After
    fun close() = drive.close()

    private fun seed(vararg others: String) {
        drive.put("WolfMark/$note", "# Porada\n")
        others.forEach { drive.put("WolfMark/$day/$it", "iná") }
        mirror.sync(drive.client(), "WolfMark")
    }

    private fun path(relative: String = note) = NotePath.parse(relative)!!

    private fun renamed(result: NoteRetag.Result) = (result as NoteRetag.Result.Renamed).path.relativePath

    @Test
    fun theNoteGetsTheNewTagInOneDriveAndInTheCopyAtOnce() {
        seed()
        val id = drive.id("WolfMark/$note")

        assertEquals("$day/doma_0927.md", renamed(retag.retag(path(), "doma")))

        assertEquals(listOf("WolfMark/$day/doma_0927.md"), drive.files())
        assertEquals(id, drive.id("WolfMark/$day/doma_0927.md")) // the same note, renamed – not a copy
        assertEquals("# Porada\n", mirror.read(path("$day/doma_0927.md")))
        assertNull(mirror.read(path()))
        assertEquals(listOf("doma"), mirror.notes().map { it.path.tag })
        // The change feed reports the rename the phone made itself: nothing is downloaded for it.
        drive.requests.clear()
        mirror.sync(drive.client(), "WolfMark")
        assertTrue(drive.requests.none { "/raw/" in it })
        assertEquals(listOf("$day/doma_0927.md"), mirror.notes().map { it.path.relativePath })
    }

    @Test
    fun theTagCanBeTakenOffAndTheSameTagChangesNothing() {
        seed()

        assertEquals(NoteRetag.Result.Unchanged, retag.retag(path(), "praca"))
        assertEquals("$day/0927.md", renamed(retag.retag(path(), null)))

        assertEquals(listOf("WolfMark/$day/0927.md"), drive.files())
    }

    @Test
    fun aTakenNameGetsSecondsAndThenANumberAndNothingIsOverwritten() {
        seed("doma_0927.md", "doma_092700.md")

        assertEquals("$day/doma_092700-2.md", renamed(retag.retag(path(), "doma")))

        assertEquals("iná", drive.text("WolfMark/$day/doma_0927.md"))
        assertEquals("iná", drive.text("WolfMark/$day/doma_092700.md"))
        assertEquals("# Porada\n", drive.text("WolfMark/$day/doma_092700-2.md"))
    }

    @Test
    fun anEditBeingWrittenGoesWithTheNote() {
        seed()
        val version = mirror.version(path())!!
        store.put(note, version.itemId, version.contentTag, "rozpísané", false, EditState.DRAFT)

        retag.retag(path(), "doma")

        val edit = store.all().single()
        assertEquals("$day/doma_0927.md", edit.path)
        assertEquals("rozpísané", edit.text)
        assertEquals(EditState.DRAFT, edit.state)
        // And it is still sent to the same note.
        val delivery = EditDelivery(store, mirror, { drive.client() }, { "WolfMark" })
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(store.update(edit, state = EditState.READY)))
        assertEquals("rozpísané", drive.text("WolfMark/$day/doma_0927.md"))
    }

    @Test
    fun withoutAConnectionNothingChanges() {
        seed()
        online = false
        assertEquals(NoteRetag.Result.Offline, retag.retag(path(), "doma"))
        online = true
        drive.failWith = 503
        assertTrue(retag.retag(path(), "doma") is NoteRetag.Result.Failed)

        drive.failWith = null
        assertEquals(listOf("WolfMark/$note"), drive.files())
        assertEquals(listOf("praca"), mirror.notes().map { it.path.tag })
    }

    @Test
    fun aConflictCopyKeepsItsMarkAndOtherNamesAreLeftAlone() {
        drive.put("WolfMark/$day/praca_0927-NAZOVPC.md", "kópia")
        drive.put("WolfMark/readme.md", "mimo dní")
        mirror.sync(drive.client(), "WolfMark")

        assertEquals("$day/doma_0927-NAZOVPC.md", renamed(retag.retag(path("$day/praca_0927-NAZOVPC.md"), "doma")))
        assertEquals(NoteRetag.Result.NotPossible, retag.retag(path("readme.md"), "doma"))
        assertEquals(NoteRetag.Result.NotPossible, retag.retag(path("$day/doma_0927-NAZOVPC.md"), "nie je tag"))
        assertEquals(NoteRetag.Result.NotPossible, retag.retag(path("$day/nie_je_tu_1200.md".replace("nie_je_tu", "inde")), "doma"))
    }

    @Test
    fun aNoteDeletedElsewhereCannotBeRenamed() {
        seed()
        drive.delete("WolfMark/$note")

        assertTrue(retag.retag(path(), "doma") is NoteRetag.Result.Failed)
        assertTrue(drive.files().isEmpty())
    }
}
