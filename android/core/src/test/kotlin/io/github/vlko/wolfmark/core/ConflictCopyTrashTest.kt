package io.github.vlko.wolfmark.core

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

/** M12-27: a conflict copy goes to the notes' trash on the user's word – moved, never deleted, and nothing else can go. */
class ConflictCopyTrashTest {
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
    private val trash by lazy { ConflictCopyTrash(mirror, store, { if (online) drive.client() else null }, { "WolfMark" }, { 1_797_274_827_000 }) }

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

        val result = trash.move(path(copy))

        val trashed = "WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"
        assertEquals(trashed, (result as ConflictCopyTrash.Result.Moved).trashPath)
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

        val result = trash.move(path(copy)) as ConflictCopyTrash.Result.Moved

        assertEquals("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027-2.md", result.trashPath)
        assertEquals("an earlier one", drive.text("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"))
        assertEquals("# Porada\nz počítača\n", drive.text(result.trashPath))
    }

    @Test
    fun onlyAConflictCopyCanGo() {
        seed()
        drive.put("WolfMark/$day/Report.md", "a copied file")
        mirror.sync(drive.client(), "WolfMark")

        assertEquals(ConflictCopyTrash.Result.NotPossible, trash.move(path(note)))
        assertEquals(ConflictCopyTrash.Result.NotPossible, trash.move(path("$day/Report.md")))
        assertEquals(ConflictCopyTrash.Result.NotPossible, trash.move(path("$day/praca_1000-NOT-HERE.md")))
        assertEquals(3, drive.files().size)
        assertTrue(drive.files().none { ".wolfmark" in it })
    }

    @Test
    fun aCopyChangedElsewhereOrWithAnEditWaitingIsLeftAlone() {
        seed()
        val version = mirror.version(path(copy))!!
        store.put(copy, version.itemId, version.contentTag, "rozpísané", false, EditState.DRAFT)
        assertEquals(ConflictCopyTrash.Result.NotPossible, trash.move(path(copy)))
        store.remove(store.all().single())

        drive.put("WolfMark/$copy", "# Porada\nzmenené medzitým\n")
        assertEquals(ConflictCopyTrash.Result.Changed, trash.move(path(copy)))
        assertEquals("# Porada\nzmenené medzitým\n", drive.text("WolfMark/$copy"))
        assertNull(drive.text("WolfMark/.wolfmark/trash/$day/praca_0927-DESKTOP-VLKO.20261214-190027.md"))
    }

    @Test
    fun withoutAConnectionNothingIsMoved() {
        seed()
        online = false
        assertEquals(ConflictCopyTrash.Result.Offline, trash.move(path(copy)))
        assertEquals(2, mirror.notes().size)
    }
}
