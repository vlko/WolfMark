package io.github.vlko.wolfmark.core

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

/** M12-27: the ways out of a conflict copy – each on the user's word, nothing deleted, nothing written over, and only a conflict copy. */
class ConflictCopiesTest {
    @get:Rule
    val temp = TemporaryFolder()
    private val drive = FakeOneDrive()
    private var online = true
    private val day = "2026/11/17"
    private val note = "$day/praca_0927.md"
    private val copy = "$day/praca_0927-DESKTOP-VLKO.md"

    private val mirror by lazy { NoteMirror(File(temp.root, "mirror")) }
    private val store by lazy { EditStore(File(temp.root, "edits")) }

    // 2026-12-14 19:00:27 UTC
    private val copies by lazy { ConflictCopies(mirror, store, { if (online) drive.client() else null }, { "WolfMark" }, { 1_797_274_827_000 }) }

    @After
    fun close() = drive.close()

    private fun seed() {
        drive.put("WolfMark/$note", "# Porada\nz telefónu\n")
        drive.put("WolfMark/$copy", "# Porada\nz počítača\n")
        mirror.sync(drive.client(), "WolfMark")
    }

    private fun path(relative: String) = NotePath.parse(relative)!!

    @Test
    fun theCopyGoesToTheTrashUnderTheDesktopsNameAndTheNoteStays() {
        seed()
        val id = drive.id("WolfMark/$copy")

        val result = copies.trash(path(copy))

        val trashed = "WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"
        assertEquals(trashed, (result as ConflictCopies.Result.Moved).trashPath)
        assertEquals(listOf(trashed, "WolfMark/$note"), drive.files())
        assertEquals("# Porada\nz počítača\n", drive.text(trashed))
        assertEquals("the same file, moved – not a new one", id, drive.id(trashed))
        assertEquals("# Porada\nz telefónu\n", drive.text("WolfMark/$note"))
        // The phone's copy forgets it at once, and the change feed has nothing to add.
        assertEquals(listOf(note), mirror.notes().map { it.path.relativePath })
        mirror.sync(drive.client(), "WolfMark")
        assertEquals(listOf(note), mirror.notes().map { it.path.relativePath })
    }

    @Test
    fun aNameTakenInTheTrashIsNeverReplaced() {
        seed()
        drive.put("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md", "an earlier one")

        val result = copies.trash(path(copy)) as ConflictCopies.Result.Moved

        assertEquals("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027-2.md", result.trashPath)
        assertEquals("an earlier one", drive.text("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"))
        assertEquals("# Porada\nz počítača\n", drive.text(result.trashPath))
    }

    @Test
    fun onlyAConflictCopyCanGo() {
        seed()
        drive.put("WolfMark/$day/Report.md", "a copied file")
        mirror.sync(drive.client(), "WolfMark")

        assertEquals(ConflictCopies.Result.NotPossible, copies.trash(path(note)))
        assertEquals(ConflictCopies.Result.NotPossible, copies.trash(path("$day/Report.md")))
        assertEquals(ConflictCopies.Result.NotPossible, copies.trash(path("$day/praca_1000-NOT-HERE.md")))
        assertEquals(3, drive.files().size)
        assertTrue(drive.files().none { ".wolfmark" in it })
    }

    @Test
    fun aCopyChangedElsewhereOrWithAnEditWaitingIsLeftAlone() {
        seed()
        val version = mirror.version(path(copy))!!
        store.put(copy, version.itemId, version.contentTag, "rozpísané", false, EditState.DRAFT)
        assertEquals(ConflictCopies.Result.NotPossible, copies.trash(path(copy)))
        store.remove(store.all().single())

        drive.put("WolfMark/$copy", "# Porada\nzmenené medzitým\n")
        assertEquals(ConflictCopies.Result.Changed, copies.trash(path(copy)))
        assertEquals("# Porada\nzmenené medzitým\n", drive.text("WolfMark/$copy"))
        assertNull(drive.text("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"))
    }

    @Test
    fun withoutAConnectionNothingIsMoved() {
        seed()
        online = false
        assertEquals(ConflictCopies.Result.Offline, copies.trash(path(copy)))
        assertEquals(2, mirror.notes().size)
    }

    private val delivery by lazy { EditDelivery(store, mirror, { if (online) drive.client() else null }, { "WolfMark" }, { 1_797_274_827_000 }) }

    @Test
    fun theCopysVersionBecomesTheNotesAndTheCopyGoesToTheTrash() {
        seed()

        val result = copies.useCopy(path(copy), path(note), delivery)

        assertTrue(result is ConflictCopies.Result.Moved)
        assertEquals("# Porada\nz počítača\n", drive.text("WolfMark/$note"))
        assertEquals("# Porada\nz počítača\n", drive.text((result as ConflictCopies.Result.Moved).trashPath))
        assertEquals(2, drive.files().size)
        assertTrue(store.all().isEmpty())
        assertEquals("# Porada\nz počítača\n", mirror.read(path(note)))
        assertEquals(listOf(note), mirror.notes().map { it.path.relativePath })
    }

    @Test
    fun aNoteChangedElsewhereIsNotReplacedByTheCopy() {
        seed()
        drive.put("WolfMark/$note", "# Porada\nzmenené medzitým\n")

        assertEquals(ConflictCopies.Result.Changed, copies.useCopy(path(copy), path(note), delivery))

        assertEquals("# Porada\nzmenené medzitým\n", drive.text("WolfMark/$note"))
        assertEquals("# Porada\nz počítača\n", drive.text("WolfMark/$copy"))
        assertTrue(store.all().isEmpty())
        online = false
        assertEquals(ConflictCopies.Result.Offline, copies.useCopy(path(copy), path(note), delivery))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun aMergeByHandIsADraftOfTheNoteWithBothVersionsAndNothingIsSent() {
        seed()

        assertTrue(copies.mergeDraft(path(copy), path(note), "note", "copy"))

        val draft = store.all().single()
        assertEquals(EditState.DRAFT, draft.state)
        assertEquals(note, draft.path)
        assertEquals(mirror.version(path(note))!!.contentTag, draft.baseTag)
        assertEquals("# Porada\n<<<<<<< note\nz telefónu\n=======\nz počítača\n>>>>>>> copy\n", draft.text)
        assertTrue(LineDiff.hasMarkers(draft.text))
        assertEquals("# Porada\nz telefónu\n", drive.text("WolfMark/$note"))
        // Asked for again, the merge left unfinished is gone on with – not started over.
        store.update(draft, text = draft.text.replace("z telefónu", "z telefónu, rozrobené"))
        assertTrue(copies.mergeDraft(path(copy), path(note), "note", "copy"))
        assertTrue("rozrobené" in store.all().single().text)
    }

    @Test
    fun anUnfinishedMergeIsGivenUpByTakingTheCopysVersionButAnyOtherEditIsNot() {
        seed()
        assertTrue(copies.mergeDraft(path(copy), path(note), "note", "copy"))

        assertTrue(copies.useCopy(path(copy), path(note), delivery) is ConflictCopies.Result.Moved)
        assertEquals("# Porada\nz počítača\n", drive.text("WolfMark/$note"))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun aNoteWithItsOwnEditWaitingIsNotReplacedOrMergedOver() {
        seed()
        val version = mirror.version(path(note))!!
        store.put(note, version.itemId, version.contentTag, "# Porada\nrozpísané v telefóne\n", false, EditState.DRAFT)

        assertEquals(ConflictCopies.Result.Waiting, copies.useCopy(path(copy), path(note), delivery))
        assertTrue(!copies.mergeDraft(path(copy), path(note), "note", "copy"))
        assertEquals("# Porada\nrozpísané v telefóne\n", store.all().single().text)
        assertEquals("# Porada\nz telefónu\n", drive.text("WolfMark/$note"))
    }

    @Test
    fun keptAsANoteTheCopyGetsAnOrdinaryNameThatIsFree() {
        seed()
        val id = drive.id("WolfMark/$copy")

        val kept = copies.keepAsNote(path(copy)) as ConflictCopies.Result.Kept

        // 19:00:27 – the seconds a second note of the same minute gets.
        assertEquals("$day/praca_092727.md", kept.path)
        assertEquals(id, drive.id("WolfMark/$day/praca_092727.md"))
        assertEquals(listOf("WolfMark/$day/praca_0927.md", "WolfMark/$day/praca_092727.md"), drive.files())
        assertEquals(listOf(note, "$day/praca_092727.md"), mirror.notes().map { it.path.relativePath }.sorted())
        assertTrue(mirror.notes().none { it.path.name?.isConflictCopy == true })
        assertEquals(ConflictCopies.Result.NotPossible, copies.keepAsNote(path(note)))
    }

    @Test
    fun keptAsANoteNeverTakesATakenName() {
        seed()
        drive.put("WolfMark/$day/praca_092727.md", "iná")
        mirror.sync(drive.client(), "WolfMark")

        val kept = copies.keepAsNote(path(copy)) as ConflictCopies.Result.Kept

        assertEquals("$day/praca_092727-2.md", kept.path)
        assertEquals("iná", drive.text("WolfMark/$day/praca_092727.md"))
        assertEquals("# Porada\nz počítača\n", drive.text("WolfMark/$day/praca_092727-2.md"))
    }
}
