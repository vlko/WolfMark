package io.github.vlko.wolfmark.core

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

/** Edits made on the phone reach OneDrive only over the version they started from (ADR 0018). */
class EditDeliveryTest {
    @get:Rule
    val temp = TemporaryFolder()
    private val drive = FakeOneDrive()
    private var online = true
    private val note = "2026/11/17/praca_0927.md"
    private val remote = "WolfMark/$note"

    private val mirror by lazy { NoteMirror(File(temp.root, "mirror")) }
    private val store by lazy { EditStore(File(temp.root, "edits")) }
    private val delivery by lazy {
        // 12:00:27 – the seconds a second note of the same minute gets.
        EditDelivery(store, mirror, { if (online) drive.client() else null }, { "WolfMark" }, { 1_795_089_627_000 })
    }

    @After
    fun close() = drive.close()

    private fun seed(text: String = "# Porada\n\n- [ ] zavolať\n") {
        drive.put(remote, text)
        mirror.sync(drive.client(), "WolfMark")
    }

    /** What the editor does: the text of the copy, changed, marked as finished. */
    private fun edit(state: EditState = EditState.READY, change: (String) -> String): PendingEdit {
        val path = NotePath.parse(note)!!
        val version = mirror.version(path)!!
        val editable = NoteContent.forEditing(mirror.read(path)!!)
        return store.put(note, version.itemId, version.contentTag, change(editable.text), editable.crlf, state)
    }

    @Test
    fun anEditOfTheVersionOneDriveHasIsWrittenAndTheCopyShowsIt() {
        seed()
        val pending = edit { it.replace("[ ]", "[x]") }

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertEquals("# Porada\n\n- [x] zavolať\n", drive.text(remote))
        assertTrue(store.all().isEmpty())
        val path = NotePath.parse(note)!!
        assertEquals("# Porada\n\n- [x] zavolať\n", mirror.read(path))
        assertEquals(drive.tag(remote), mirror.version(path)!!.contentTag)
        assertEquals(1, mirror.notes().single().doneTasks)
        // The change feed reports the phone's own write: nothing is downloaded for it.
        drive.requests.clear()
        mirror.sync(drive.client(), "WolfMark")
        assertTrue(drive.requests.none { "/raw/" in it })
        // The token went to Graph only, the bytes to the session's address.
        assertEquals(listOf("WolfMark/2026/11/17/praca_0927.md"), drive.files())
    }

    @Test
    fun aNoteChangedElsewhereIsNotOverwrittenAndBothTextsAreKept() {
        seed()
        val pending = edit { "$it\nz telefónu\n" }
        drive.put(remote, "# Porada\n\nz počítača\n")

        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(pending))

        assertEquals("# Porada\n\nz počítača\n", drive.text(remote))
        val conflict = store.all().single()
        assertEquals(EditState.CONFLICT, conflict.state)
        assertEquals("# Porada\n\n- [ ] zavolať\n\nz telefónu\n", conflict.text)
        assertEquals("# Porada\n\nz počítača\n", conflict.remoteText)
        assertEquals(drive.tag(remote), conflict.remoteTag)
        assertFalse(conflict.remoteMissing)
        // A conflict is not sent again on its own – also not through the handle from before it was one.
        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(conflict))
        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(pending))
        assertEquals("# Porada\n\nz počítača\n", drive.text(remote))
    }

    @Test
    fun aChangeBetweenTheCheckAndTheWriteIsCaughtByOneDrive() {
        seed()
        val pending = edit { "$it\nz telefónu\n" }
        drive.beforeSession = { drive.put(remote, "v poslednej chvíli") }

        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(pending))

        assertEquals("v poslednej chvíli", drive.text(remote))
        assertEquals("v poslednej chvíli", store.all().single().remoteText)
    }

    @Test
    fun aServiceThatIgnoresThePreconditionStillDoesNotLoseTheOtherVersion() {
        seed()
        drive.ignoreIfMatch = true
        val pending = edit { "z telefónu" }
        drive.put(remote, "z počítača")

        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(pending))

        assertEquals("z počítača", drive.text(remote))
    }

    @Test
    fun aServiceThatRefusesEveryTagIsAnErrorNotAConflict() {
        seed()
        drive.refuseIfMatch = true
        val pending = edit { "z telefónu" }

        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(pending))

        assertNotNull(delivery.lastError)
        assertEquals(EditState.READY, store.all().single().state)
        assertEquals("# Porada\n\n- [ ] zavolať\n", drive.text(remote))
    }

    @Test
    fun theSameTextOnBothSidesIsNoConflict() {
        seed()
        val pending = edit { it.replace("[ ]", "[x]") }
        drive.put(remote, "# Porada\r\n\r\n- [x] zavolať\r\n") // the same change made on the desktop, other line ends

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertTrue(store.all().isEmpty())
        assertEquals("# Porada\r\n\r\n- [x] zavolať\r\n", drive.text(remote))
        assertEquals(drive.tag(remote), mirror.version(NotePath.parse(note)!!)!!.contentTag)
    }

    @Test
    fun offlineTheEditWaitsAndIsWrittenOnceLater() {
        seed()
        val pending = edit { "$it\nv lietadle\n" }
        online = false

        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(pending))
        assertEquals(EditState.READY, store.all().single().state)
        drive.failWith = 503
        online = true
        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(store.all().single()))
        assertNotNull(delivery.lastError)

        drive.failWith = null
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(store.all().single()))
        assertNull(delivery.lastError)
        assertEquals("# Porada\n\n- [ ] zavolať\n\nv lietadle\n", drive.text(remote))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun theSameEditSentFromTwoPlacesIsWrittenOnce() {
        // "Done" sends at once and schedules the worker: the worker comes with the edit it read a moment ago.
        seed()
        val pending = edit { "z telefónu" }
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))
        drive.requests.clear()

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertTrue(drive.requests.isEmpty())
        assertEquals("z telefónu", drive.text(remote))
    }

    @Test
    fun aNoteWrittenOnThePhoneIsCreatedOnceAndIsInTheCopyAtOnce() {
        seed()
        val written = store.putNew("2026/11/17/doma_1200.md", "# Z telefónu\n- [ ] kúpiť\n", EditState.READY)
        online = false
        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(written))
        assertNull(drive.text("WolfMark/2026/11/17/doma_1200.md"))

        online = true
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(written))
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(written)) // the worker with the same note: nothing more

        assertEquals("# Z telefónu\n- [ ] kúpiť\n", drive.text("WolfMark/2026/11/17/doma_1200.md"))
        assertEquals(2, drive.files().size)
        assertTrue(store.all().isEmpty())
        val created = mirror.notes().single { it.path.tag == "doma" }
        assertEquals("Z telefónu", created.title)
        assertEquals(1, created.openTasks)
        assertEquals(drive.tag("WolfMark/2026/11/17/doma_1200.md"), mirror.version(created.path)!!.contentTag)
        // The change feed reports the new file: it is here already.
        drive.requests.clear()
        mirror.sync(drive.client(), "WolfMark")
        assertTrue(drive.requests.none { "/raw/" in it })
        assertEquals(2, mirror.notes().size)
    }

    @Test
    fun aCopyOfAFileFromOutsideArrivesOnceUnderItsOwnNameWhateverIsInIt() {
        seed()
        // Characters that mean something in an address: the name must reach OneDrive as it is (M12-21).
        val name = "Report #3 100% 'final' & more+.md"
        val path = NewNote.copyPath(java.time.LocalDateTime.of(2026, 11, 17, 12, 0, 27), name, emptySet()).relativePath
        assertEquals("2026/11/17/$name", path)
        val copy = store.putNew(path, "# Report\n", EditState.READY)

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(copy))
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(copy))

        assertEquals("# Report\n", drive.text("WolfMark/$path"))
        assertEquals(2, drive.files().size)
        assertTrue(store.all().isEmpty())
        val created = mirror.notes().single { !it.path.isStandard }
        assertEquals(path, created.path.relativePath)
        assertNull(created.path.tag)

        // The same file copied again that day: the first copy is not written over.
        val again = store.putNew(path, "# Report, changed\n", EditState.READY)
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(again))
        assertEquals("# Report\n", drive.text("WolfMark/$path"))
        assertEquals("# Report, changed\n", drive.text("WolfMark/2026/11/17/Report #3 100% 'final' & more+-2.md"))
    }

    @Test
    fun aTaskTickedInTheReaderIsAnEditOverTheVersionShown() {
        seed()
        val path = NotePath.parse(note)!!

        assertTrue(delivery.toggleTask(path, "- [ ] zavolať", 0))
        val pending = store.all().single()
        assertEquals(EditState.READY, pending.state)
        assertEquals(mirror.version(path)!!.contentTag, pending.baseTag)
        // A second tap before the first is sent builds on it: one edit, back where it was.
        assertTrue(delivery.toggleTask(path, "- [x] zavolať", 0))
        assertEquals("# Porada\n\n- [ ] zavolať\n", store.all().single().text)
        assertTrue(delivery.toggleTask(path, "- [ ] zavolať", 0))

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(store.all().single()))
        assertEquals("# Porada\n\n- [x] zavolať\n", drive.text(remote))
        // And a tap after it was sent goes over the version just written.
        assertTrue(delivery.toggleTask(path, "- [x] zavolať", 0))
        assertEquals(drive.tag(remote), store.all().single().baseTag)
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(store.all().single()))
        assertEquals("# Porada\n\n- [ ] zavolať\n", drive.text(remote))

        assertFalse(delivery.toggleTask(path, "- [ ] nie je tu", 0))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun aTaskIsNotTickedOverAConflictADraftOrAnImport() {
        seed()
        val path = NotePath.parse(note)!!
        edit(EditState.DRAFT) { it + "rozpísané" }
        assertFalse(delivery.toggleTask(path, "- [ ] zavolať", 0))
        assertEquals(EditState.DRAFT, store.all().single().state)
        store.remove(store.all().single())

        // Changed elsewhere after the tick: the usual conflict, and no more ticking until it is decided.
        assertTrue(delivery.toggleTask(path, "- [ ] zavolať", 0))
        drive.put(remote, "# Porada\n\n- [ ] zavolať\n- [ ] napísať\n")
        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(store.all().single()))
        assertFalse(delivery.toggleTask(path, "- [ ] zavolať", 0))

        val imported = "WolfMark/2026/11/17/ClaudeCode_1000.md"
        drive.put(imported, "- [ ] z importu\n")
        mirror.sync(drive.client(), "WolfMark")
        assertFalse(delivery.toggleTask(NotePath.parse("2026/11/17/ClaudeCode_1000.md")!!, "- [ ] z importu", 0))
    }

    @Test
    fun aTaskOfANoteNotSentYetIsTickedInItsOwnText() {
        val written = store.putNew("2026/11/17/doma_1200.md", "- [ ] kúpiť\n", EditState.READY)
        assertTrue(delivery.toggleTask(NotePath.parse(written.path)!!, "- [ ] kúpiť", 0))
        assertEquals("- [x] kúpiť\n", store.all().single().text)
        assertTrue(store.all().single().isNew)
    }

    @Test
    fun picturesPutInWhileEditingGoFirstAndATakenNameMovesTheLink() {
        seed()
        drive.put("WolfMark/2026/11/17/assets/1200-01.jpg", "somebody else's")
        val version = mirror.version(NotePath.parse(note)!!)!!
        val first = store.newPicture(version.itemId, 12, 0, "jpg").apply { writeText("first") }
        val second = store.newPicture(version.itemId, 12, 0, "jpg").apply { writeText("second") }
        val dropped = store.newPicture(version.itemId, 12, 0, "png").apply { writeText("dropped") }
        assertEquals(listOf("1200-01.jpg", "1200-02.jpg", "1200-01.png"), listOf(first.name, second.name, dropped.name))
        val pending = edit { it + "![](assets/1200-01.jpg)\n![two](assets/1200-02.jpg)\n" }
        assertEquals(first.path, store.picture(note, "assets/1200-01.jpg")?.path)
        assertNull(store.picture(note, "assets/../edit.json"))
        assertNull(store.picture("2026/11/17/other_0900.md", "assets/1200-01.jpg"))

        online = false
        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(pending))
        assertEquals(3, store.pictures(store.all().single()).size)
        online = true
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertEquals("somebody else's", drive.text("WolfMark/2026/11/17/assets/1200-01.jpg"))
        assertEquals("second", drive.text("WolfMark/2026/11/17/assets/1200-02.jpg"))
        assertEquals("first", drive.text("WolfMark/2026/11/17/assets/1200-03.jpg"))
        assertNull(drive.text("WolfMark/2026/11/17/assets/1200-01.png"))
        assertEquals("# Porada\n\n- [ ] zavolať\n![](assets/1200-03.jpg)\n![two](assets/1200-02.jpg)\n", drive.text(remote))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun aNewNoteWithAPictureIsCreatedWithIt() {
        seed()
        val id = EditStore.newId()
        store.newPicture(id, 9, 5, "png").writeText("picture")
        val written = store.putNew("2026/11/18/0905.md", "foto\n\n![](assets/0905-01.png)\n", EditState.READY, id)

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(written))

        assertEquals("picture", drive.text("WolfMark/2026/11/18/assets/0905-01.png"))
        assertEquals("foto\n\n![](assets/0905-01.png)\n", drive.text("WolfMark/2026/11/18/0905.md"))
    }

    @Test
    fun aNewNoteNeverTakesTheNameOfAnotherAndAnEmptyOneIsNotCreated() {
        seed()
        drive.itemInCreateAnswer = false // an answer that does not say what was created: the file is asked for
        val sameMinute = store.putNew(note, "druhá poznámka tej minúty", EditState.READY)
        val empty = store.putNew("2026/11/17/1300.md", "  \n", EditState.READY)
        val draft = store.putNew("2026/11/17/1400.md", "rozpísaná", EditState.DRAFT)

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(sameMinute))
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(empty))
        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(draft))

        assertEquals("# Porada\n\n- [ ] zavolať\n", drive.text(remote))
        assertEquals("druhá poznámka tej minúty", drive.text("WolfMark/2026/11/17/praca_092727.md"))
        assertEquals(listOf("WolfMark/2026/11/17/praca_0927.md", "WolfMark/2026/11/17/praca_092727.md"), drive.files())
        assertEquals("rozpísaná", store.all().single().text)
        assertTrue(store.all().single().isNew)
        assertEquals(2, mirror.notes().size)
    }

    @Test
    fun aDraftIsNeverSent() {
        seed()
        val draft = edit(EditState.DRAFT) { "rozpísané" }

        assertEquals(EditDelivery.Outcome.RETRY_LATER, delivery.deliver(draft))

        assertEquals("# Porada\n\n- [ ] zavolať\n", drive.text(remote))
        assertEquals(EditState.DRAFT, store.all().single().state)
    }

    @Test
    fun lineEndsOfTheFileAreKeptAndAByteOrderMarkIsDropped() {
        drive.put(remote, byteArrayOf(0xEF.toByte(), 0xBB.toByte(), 0xBF.toByte()) + "prvý\r\ndruhý\r\n".toByteArray())
        mirror.sync(drive.client(), "WolfMark")
        val pending = edit {
            assertEquals("prvý\ndruhý\n", it)
            it + "tretí\n"
        }

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertEquals("prvý\r\ndruhý\r\ntretí\r\n", drive.text(remote))
    }

    @Test
    fun keepingMineWritesOverTheVersionThatWasShown() {
        seed()
        delivery.deliver(edit { "z telefónu" }.also { drive.put(remote, "z počítača") })
        val conflict = store.all().single()

        assertEquals(EditDelivery.Outcome.SAVED, delivery.keepMine(conflict))

        assertEquals("z telefónu", drive.text(remote))
        assertTrue(store.all().isEmpty())
        assertEquals("z telefónu", mirror.read(NotePath.parse(note)!!))
    }

    @Test
    fun keepingMineDoesNotWriteOverAVersionNobodySaw() {
        seed()
        delivery.deliver(edit { "z telefónu" }.also { drive.put(remote, "z počítača") })
        val conflict = store.all().single()
        drive.put(remote, "z počítača, znova")

        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.keepMine(conflict))

        assertEquals("z počítača, znova", drive.text(remote))
        assertEquals("z počítača, znova", store.all().single().remoteText)
    }

    @Test
    fun takingTheirsDropsTheEditAndTouchesNothing() {
        seed()
        delivery.deliver(edit { "z telefónu" }.also { drive.put(remote, "z počítača") })

        delivery.takeTheirs(store.all().single())

        assertTrue(store.all().isEmpty())
        assertEquals("z počítača", drive.text(remote))
    }

    @Test
    fun keepingBothMakesASecondNoteOfTheSameMoment() {
        seed()
        delivery.deliver(edit { "z telefónu" }.also { drive.put(remote, "z počítača") })

        assertEquals(EditDelivery.Outcome.SAVED, delivery.keepBoth(store.all().single()))

        assertEquals("z počítača", drive.text(remote))
        assertEquals("z telefónu", drive.text("WolfMark/2026/11/17/praca_092727.md"))
        assertTrue(store.all().isEmpty())
        // Taken as well: the number comes next, as on the desktop.
        delivery.deliver(edit { "ešte raz" }.also { drive.put(remote, "a znova") })
        assertEquals(EditDelivery.Outcome.SAVED, delivery.keepBoth(store.all().single()))
        assertEquals("ešte raz", drive.text("WolfMark/2026/11/17/praca_092727-2.md"))
    }

    @Test
    fun aNoteDeletedElsewhereIsAConflictAndCanBeWrittenAgain() {
        seed()
        val pending = edit { "z telefónu" }
        drive.delete(remote)

        assertEquals(EditDelivery.Outcome.CONFLICT, delivery.deliver(pending))
        val conflict = store.all().single()
        assertTrue(conflict.remoteMissing)
        assertNull(drive.text(remote))

        assertEquals(EditDelivery.Outcome.SAVED, delivery.keepMine(conflict))
        assertEquals("z telefónu", drive.text(remote))
        assertTrue(store.all().isEmpty())
    }

    @Test
    fun aRenamedNoteIsStillTheSameNote() {
        seed()
        val pending = edit { "z telefónu" }
        drive.rename(remote, "WolfMark/2026/11/17/doma_0927.md") // the tag was changed on the desktop

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(pending))

        assertEquals("z telefónu", drive.text("WolfMark/2026/11/17/doma_0927.md"))
        assertNull(drive.text(remote))
    }

    @Test
    fun anEmptiedNoteIsWrittenAsOneEmptyLine() {
        seed()
        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(edit { "" }))
        assertEquals("\n", drive.text(remote))
    }

    @Test
    fun anAnswerWithoutATagIsFollowedByAQuestion() {
        seed()
        drive.tagInUploadAnswer = false

        assertEquals(EditDelivery.Outcome.SAVED, delivery.deliver(edit { "z telefónu" }))

        assertEquals(drive.tag(remote), mirror.version(NotePath.parse(note)!!)!!.contentTag)
    }

    @Test
    fun onePendingEditPerNoteSurvivesARestart() {
        seed()
        val first = edit(EditState.DRAFT) { "prvý pokus" }
        store.update(first, text = "druhý pokus", state = EditState.READY)

        val again = EditStore(File(temp.root, "edits")).all().single()

        assertEquals("druhý pokus", again.text)
        assertEquals(EditState.READY, again.state)
        assertEquals(drive.id(remote), again.itemId)
        assertEquals(again.text, EditStore(File(temp.root, "edits")).find(again.itemId)?.text)
        assertNull(store.find("nothing-with-this-id"))
    }

    @Test
    fun theChangeFeedDoesNotTouchAPendingEdit() {
        seed()
        edit(EditState.DRAFT) { "rozpísané v telefóne" }
        drive.put(remote, "z počítača")

        mirror.sync(drive.client(), "WolfMark")

        assertEquals("z počítača", mirror.read(NotePath.parse(note)!!))
        assertEquals("rozpísané v telefóne", store.all().single().text)
    }

    @Test
    fun importsFromClaudeCodeAreNotEdited() {
        val own = NotePath.parse("2026/11/17/praca_0927.md")!!
        assertFalse(NoteContent.isReadOnly(own, "# Moja\n"))
        assertFalse(NoteContent.isReadOnly(own, "---\nsource: web\n---\n# Moja\n"))
        assertTrue(NoteContent.isReadOnly(own, "---\ntitle: x\nsource: ClaudeCode\n---\n# Import\n"))
        assertFalse(NoteContent.isReadOnly(own, "---\ntitle: x\n---\nsource: claudecode\n"))
        assertTrue(NoteContent.isReadOnly(NotePath.parse("2026/11/17/claudecode_0927.md")!!, "# Import\n"))
    }
}
