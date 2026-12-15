package io.github.vlko.wolfmark

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.contextmenu.data.TextContextMenuItem
import androidx.compose.foundation.text.input.TextFieldState
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.unit.dp
import com.github.takahirom.roborazzi.captureRoboImage
import io.github.vlko.wolfmark.core.CalendarModel
import io.github.vlko.wolfmark.core.DiffKind
import io.github.vlko.wolfmark.core.DiffLine
import io.github.vlko.wolfmark.core.EditState
import io.github.vlko.wolfmark.core.LineDiff
import io.github.vlko.wolfmark.core.MirrorNote
import io.github.vlko.wolfmark.core.NotePath
import io.github.vlko.wolfmark.core.TagColors
import io.github.vlko.wolfmark.ui.FormatMenu
import io.github.vlko.wolfmark.ui.WolfMarkScreen
import io.github.vlko.wolfmark.ui.WolfMarkTheme
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId

/**
 * Draws the screens on the JVM (Robolectric + Roborazzi), with the app's own fonts, colours and strings, on notes
 * like the desktop's demo. `./gradlew :app:testDebugUnitTest -Pscreenshots` writes them to
 * `build/outputs/roborazzi` – to look at, and to compare with the desktop's screenshots in `docs/screenshots`.
 * Without `-Pscreenshots` the test only checks that every screen can be drawn.
 */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], qualifiers = "w360dp-h780dp-xxhdpi")
class ScreenshotTest {
    private val today = LocalDate.of(2026, 11, 5)

    private fun note(day: Int, name: String, title: String, preview: String, editedHour: Int, open: Int = 0, done: Int = 0): MirrorNote {
        val path = NotePath.parse("2026/11/%02d/%s.md".format(day, name))!!
        val edited = LocalDate.of(2026, 11, day).atTime(editedHour, 28).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
        return MirrorNote(path, title, preview, edited, open, done)
    }

    private val notes = listOf(
        note(5, "work_2208", "Calendar polish before 1.1", "Goal for this week: the calendar should explain the week at a glance.", 22, open = 3, done = 3),
        note(5, "meeting_2018", "Stand-up Thu 5 Nov", "Follow up on the OneDrive conflict report · Measure start-up time", 20, open = 2, done = 1),
        note(5, "ClaudeCode_1631", "infra-terraform", "Plan the state migration for the staging account", 16),
        note(5, "Share_1203", "example.com", "https://example.com/an-article-worth-reading", 12),
        note(4, "ClaudeCode_0900", "billing-api", "Invoice endpoint returns 500 for empty carts", 9),
        note(4, "1100", "Loose thought", "Without a tag", 11),
        note(4, "meeting_1400", "Planning", "Scope of 1.1", 14),
        note(4, "work_1700", "Review notes", "PR 214, PR 220", 17),
        note(3, "0800", "Morning pages", "", 8),
        note(3, "meeting_1000", "1:1", "Career, on-call", 10),
        note(3, "meeting_1500", "Retro", "What went well", 15),
        note(2, "ClaudeCode_1000", "wolfmark", "History pane paging", 10),
        note(2, "1200", "Groceries", "", 12),
        note(2, "meeting_1300", "Design sync", "", 13),
        note(2, "reading_2100", "Designing Data-Intensive Applications", "Chapter 7 – transactions", 21),
        note(1, "family_1000", "Weekend plan", "", 10),
        note(12, "release_0900", "v1.1 checklist", "", 9),
    )

    private val colors = TagColors.parse(
        """{"version":1,"tags":[{"name":"work","color":"#2F6FEB"},{"name":"meeting","color":"#F2B705"},{"name":"ideas","color":"#8E44AD"},
           {"name":"reading","color":"#16A085"},{"name":"family","color":"#E84A5F"},{"name":"release","color":"#00A884"}]}""",
    )

    private val markdown = """
        # Calendar polish before 1.1

        Goal for this week: the calendar should explain the week *at a glance*.

        ## Done
        - [x] Week strip shows counts per tag
        - [x] Hatched past days, dashed frame for today
        - [ ] Labels between weeks in the month view

        > A calendar is a picture of what you did.

        See [the plan](https://example.com) and `CalendarPanel.cs`.

        | Area | Status |
        |---|---|
        | Week strip | done |
        | Month labels | review |
    """.trimIndent()

    private val state = UiState(
        screen = Screen.NOTES,
        account = "someone@outlook.com",
        notes = notes,
        calendar = CalendarModel(notes),
        colors = colors,
        tags = listOf("meeting", "ClaudeCode", "work", "reading", "family", "release", "Share"),
        today = today,
        selectedDay = today,
        week = CalendarModel.monday(today),
        month = YearMonth.from(today),
        open = OpenNote(notes.first(), markdown, editable = true),
        lastSync = java.time.LocalTime.of(22, 48),
        pendingShares = 1,
        devices = listOf(DeviceLine("DESKTOP-VLKO", "192.168.1.20:47821")),
        version = "0.1.0",
    )

    private val nothing = object : Actions {}

    private fun shot(name: String, state: UiState) =
        captureRoboImage("build/outputs/roborazzi/$name.png") { WolfMarkScreen(state, nothing) }

    @Test
    fun weekLight() = shot("week-light", state.copy(theme = "light"))

    @Test
    fun weekDark() = shot("week-dark", state.copy(theme = "dark"))

    @Test
    fun weekFilteredByTagAndDay() = shot("week-filtered", state.copy(theme = "light", tagFilter = "meeting", dayFilter = true, selectedDay = today.minusDays(1)))

    @Test
    fun month() = shot("month", state.copy(theme = "light", view = CalendarView.MONTH))

    @Test
    fun noteOnly() = shot("note-only", state.copy(theme = "light", fullNote = true, textScale = 1.3f))

    /** The note being typed in, alone on the screen: the caret's line, undo and "done" in its bar; an edit waiting below. */
    private fun editing(theme: String) = state.copy(
        theme = theme,
        edit = EditSession(notes.first().path, "id1", "c:1", false, markdown, markdown, TextFieldState(markdown, TextRange(markdown.indexOf("## Done") + 3))),
        pendingEdits = 1,
    )

    @Test
    fun editLight() = shot("edit-light", editing("light"))

    @Test
    fun editDark() = shot("edit-dark", editing("dark"))

    /** The menu over a selection, on its own: the system's items and the formatting under them. */
    @Test
    fun formatMenu() {
        for ((name, theme) in listOf("format-menu" to "light", "format-menu-dark" to "dark")) {
            captureRoboImage("build/outputs/roborazzi/$name.png") {
                WolfMarkTheme(theme) {
                    Box(Modifier.background(LocalPalette.current.window).padding(16.dp)) {
                        FormatMenu(listOf("Cut", "Copy", "Paste", "Select all").map { TextContextMenuItem(it, it) {} }, {}, {})
                    }
                }
            }
        }
    }

    private val mine = markdown.replace("- [ ] Labels", "- [x] Labels") + "\n\nAdded on the phone."
    private val theirs = markdown.replace("at a glance", "in one look").replace("| Month labels | review |", "| Month labels | done |")

    private fun conflict(theme: String) = state.copy(
        theme = theme,
        editConflicts = 1,
        conflict = ConflictView("id1", notes.first().path.relativePath, LineDiff.compact(LineDiff.diff(mine, theirs)), remoteMissing = false),
    )

    /** "Edit by hand": both versions in the editor, the differences between markers. */
    @Test
    fun conflictByHand() {
        val merged = LineDiff.merged(mine, theirs, "phone", "OneDrive")
        shot(
            "conflict-by-hand",
            state.copy(theme = "light", edit = EditSession(notes.first().path, "id1", "c:2", false, theirs, merged, TextFieldState(merged, TextRange(merged.indexOf("<<<<<<<"))))),
        )
    }

    @Test
    fun conflictLight() = shot("conflict-light", conflict("light"))

    @Test
    fun conflictDark() = shot("conflict-dark", conflict("dark"))

    @Test
    @Config(qualifiers = "sk-w360dp-h780dp-xxhdpi")
    fun conflictInSlovakWithTheNoteDeletedElsewhere() = shot(
        "conflict-deleted-sk",
        conflict("light").let { it.copy(conflict = it.conflict!!.copy(lines = mine.split('\n').take(6).map { l -> DiffLine(DiffKind.MINE, l) }, remoteMissing = true, message = "Neuložené: bez spojenia s OneDrive")) },
    )

    /**
     * The day page (M12-30): the day as one timeline – a long note folded, two Claude Code sessions running at once
     * with a note written meanwhile, a turn with no end yet – under the strip of the 24 hours, an evening's work
     * outside the working hours.
     */
    private fun dayPage(theme: String): UiState {
        fun turn(from: String, to: String, duration: String, prompt: String, rest: String = "") = "\n### $from\n\n$prompt\n\n> $from – $to · $duration$rest\n"
        fun session(path: String, project: String, body: String) =
            io.github.vlko.wolfmark.core.DayNote(path, 0, "ClaudeCode", project, true, "---\nsource: claudecode\n---\n# $project\n$body")
        val page = io.github.vlko.wolfmark.core.DayPage.compose(
            listOf(
                io.github.vlko.wolfmark.core.DayNote("2026/11/05/meeting_0927.md", 9 * 60 + 27, "meeting", "Stand-up Thu 5 Nov", false, markdown.replace("# Calendar polish before 1.1", "# Stand-up Thu 5 Nov"), 14 * 60 + 5),
                session("2026/11/05/ClaudeCode_1120.md", "WolfMark", turn("11:20", "11:58", "38 min", "Refactor the indexer so that writes go through one channel.", " · files 4 · commands 12 · tests 2\n> - files: `IndexWriter.cs`, `IndexDb.cs`\n>\n> Writes go through `Channel<WriteJob>`.") + "\n### 19:40\n\nAdd a test for two writes at once.\n\n> 19:40 – … · unfinished\n"),
                session("2026/11/05/ClaudeCode_1141.md", "billing-api", turn("11:41", "11:49", "8 min", "Why does the import fail on a name longer than 255 characters?", " · files 1 · tests 1") + turn("11:52", "11:53", "40 s", "Commit it.", " · interrupted · commands 1")),
                io.github.vlko.wolfmark.core.DayNote("2026/11/05/work_1145.md", 11 * 60 + 45, "work", "Hotfix for the export", false, "# Hotfix for the export\n\nWhile Claude works: check `ExportJob` for the same limit."),
            ),
        )
        val view = DayPageView(
            today, page, io.github.vlko.wolfmark.core.DayStrip.from(page, 20 * 60 + 10), page.events.map { it.body.joinToString("\n") },
            io.github.vlko.wolfmark.core.WorkHours().offSpans(today.dayOfWeek), previous = today.minusDays(1), next = null, loading = false,
        )
        return state.copy(theme = theme, dayPage = view)
    }

    @Test
    fun dayPageLight() = shot("day-page", dayPage("light"))

    @Test
    fun dayPageDark() = shot("day-page-dark", dayPage("dark"))

    /** A turn the user stopped: its prompt alone with a ring struck through, what it did under it – between two turns that finished. */
    @Test
    fun dayPageWithAnInterruptedTurn() {
        val text = "---\nsource: claudecode\n---\n# WolfMark\n" +
            "\n### 10:00\n\nRun the tests.\n\n> 10:00 – 10:04 · 4 min · commands 2\n" +
            "\n### 10:10\n\nCommit it.\n\n> 10:10 – 10:11 · 40 s · interrupted · commands 1\n> - commands: git commit\n" +
            "\n### 10:12\n\nNot yet – fix the message first.\n\n> 10:12 – 10:15 · 3 min · files 1\n"
        val page = io.github.vlko.wolfmark.core.DayPage.compose(listOf(io.github.vlko.wolfmark.core.DayNote("2026/11/05/ClaudeCode_1000.md", 0, "ClaudeCode", "WolfMark", true, text)))
        shot(
            "day-page-interrupted",
            state.copy(theme = "light", dayPage = DayPageView(today, page, io.github.vlko.wolfmark.core.DayStrip.from(page, null), page.events.map { it.body.joinToString("\n") }, loading = false)),
        )
    }

    /** An empty day: the hours, the time outside the working hours, and where the arrows lead. */
    @Test
    fun dayPageOfAnEmptyDay() = shot(
        "day-page-empty",
        state.copy(theme = "light", dayPage = DayPageView(today, offHours = io.github.vlko.wolfmark.core.WorkHours().offSpans(today.dayOfWeek), previous = today.minusDays(1), loading = false)),
    )

    /** A new note: the empty editor for today, under the tag the list is narrowed to. */
    @Test
    fun newNote() {
        val path = NotePath.parse("2026/11/05/meeting_2301.md")!!
        val note = MirrorNote(path, "", "", 0)
        shot(
            "new-note",
            state.copy(
                theme = "light", tagFilter = "meeting", open = OpenNote(note, "", editable = true, pending = EditState.DRAFT),
                edit = EditSession(path, "new-1", null, false, "", "", TextFieldState(""), isNew = true),
            ),
        )
    }

    private val tables = """
        # Tables

        | Area | Status |
        |---|---|
        | Week strip | done |
        | Month labels | **review** |

        | Left | Centre | Right |
        |:---|:---:|---:|
        | a | b | 1 |
        | longer text | `code` | 1 234 |

        | What | A column with a long text that has to wrap on a phone | Third |
        |---|---|---|
        | One | The quick brown fox jumps over the lazy dog, twice, and then once more for good measure. | [link](https://example.com) |
        | Two | short | ~~gone~~ |
    """.trimIndent()

    /** M12-19: tables as grids – as wide as their text, wrapped when they do not fit. */
    @Test
    fun tablesAreGrids() {
        shot("tables-light", state.copy(theme = "light", fullNote = true, open = state.open!!.copy(markdown = tables)))
        shot("tables-dark", state.copy(theme = "dark", fullNote = true, open = state.open.copy(markdown = tables)))
    }

    /** M13-08: a long quote – the trace of a Claude Code turn – shows its first lines and a link to the rest. */
    @Test
    fun aLongQuoteIsFolded() {
        // As the import writes a turn: the time with the counts, the names, an empty quote line, the answer.
        val text = "# WolfMark\n\n### 14:03\n\nFix the failing tests\n\n" +
            "> 14:03 – 14:41 · 38 min · files 1 · commands 3 · tests 2\n> - files: `TranscriptParser.cs`\n> - commands: Run the sync tests · Build the solution\n>\n" +
            "> The tests pass again: the parser skipped records without a time.\n>\n> - `TranscriptParser.cs`: reads the time of the attachment\n> - 794 tests passed\n>\n> Not run: the Windows app.\n\n### 15:10\n\nCommit it"
        shot("quote-folded", state.copy(theme = "light", fullNote = true, open = state.open!!.copy(markdown = text)))
        // Short enough to stay whole: the gaps between the blocks of a quote are those of ordinary paragraphs.
        val whole = "### 14:03\n\nPrompt\n\n> 14:03 – 14:05 · 2 min · commands 1\n> - commands: Run the tests\n>\n> Done – **all** tests pass.\n\nAfter the quote."
        shot("quote-whole", state.copy(theme = "light", fullNote = true, open = state.open.copy(markdown = whole)))
        // A table in a quote is a grid too (Claude's answers bring them).
        val table = "Before.\n\n> Results:\n>\n> | Where | Result |\n> |---|---|\n> | tests | 810 passed |\n\nAfter."
        shot("quote-table", state.copy(theme = "light", fullNote = true, open = state.open.copy(markdown = table)))
    }

    /** M12-19: a picture is a preview a few lines high; a tap shows it whole. */
    @Test
    fun aPictureIsAPreviewAndOpensWhole() {
        TestImages.loadInPlace()
        val link = TestImages.picture(1200, 900)
        val text = "# A picture\n\nBefore the picture.\n\n![a picture]($link)\n\nAfter the picture, and inline ![small]($link) too."
        shot("picture-preview", state.copy(theme = "light", fullNote = true, open = state.open!!.copy(markdown = text)))
        shot("picture-whole", state.copy(theme = "light", fullNote = true, open = state.open.copy(markdown = text), image = link))
        TestImages.reset()
    }

    @Test
    fun tagPicker() = shot("tag-picker", state.copy(theme = "light", tagPicker = true))

    @Test
    @Config(qualifiers = "sk-w360dp-h780dp-xxhdpi")
    fun tagPickerSaysWhyTheTagWasNotChanged() =
        shot("tag-picker-offline-sk", state.copy(theme = "light", tagPicker = true, tagMessage = "Zmena tagu potrebuje spojenie s OneDrive."))

    @Test
    fun editFormatted() = shot("edit-formatted", editing("light").copy(editPreview = markdown))

    @Test
    fun aDraftAndAConflictShowInTheBar() {
        shot("draft-waiting", state.copy(theme = "light", open = state.open!!.copy(pending = EditState.DRAFT)))
        shot("edit-conflict", state.copy(theme = "light", open = state.open.copy(pending = EditState.CONFLICT), editConflicts = 1))
    }

    @Test
    fun settings() = shot("settings", state.copy(theme = "light", screen = Screen.SETTINGS))

    @Test
    @Config(qualifiers = "sk-w360dp-h780dp-xxhdpi")
    fun weekInSlovak() = shot("week-sk", state.copy(theme = "light"))

    private val external = ExternalUi(
        name = "Quarterly report – draft 3 (final).md",
        markdown = "# Quarterly report\n\nRevenue grew in **Q3**; details below.\n\n- [x] numbers checked\n- [ ] send to the board\n\n`[chart]`\n\n| Quarter | Revenue |\n|---|---|\n| Q2 | 1.2 |\n| Q3 | 1.5 |\n",
        theme = "light",
    )

    private fun externalShot(name: String, state: ExternalUi) =
        captureRoboImage("build/outputs/roborazzi/$name.png") { io.github.vlko.wolfmark.ui.ExternalNoteScreen(state, {}, {}, { _, _ -> }) }

    @Test
    fun aFileFromOutsideTheNotes() = externalShot("external-light", external)

    @Test
    fun aFileFromOutsideTheNotesInTheDark() = externalShot("external-dark", external.copy(theme = "dark"))

    @Test
    fun aFileFromOutsideBeforeSigningIn() = externalShot("external-sign-in", external.copy(copyBlock = CopyBlock.SIGN_IN))

    @Test
    fun aFileThatIsNotMarkdown() = externalShot("external-refused", ExternalUi(name = "invoice.pdf", markdown = "", failure = R.string.external_not_markdown, copyBlock = CopyBlock.EMPTY, theme = "light"))

    @Test
    fun openTasksInPlaceOfTheHistory() {
        val tasks = listOf(
            TaskNote(notes[0], io.github.vlko.wolfmark.core.TaskLines.open("- [ ] Labels between weeks in the month view\n- [ ] Screenshot of the month\n- [ ] Ask about the colours"), editable = true),
            TaskNote(notes[1], io.github.vlko.wolfmark.core.TaskLines.open("- [ ] Follow up on the OneDrive conflict report\n- [ ] Measure start-up time"), editable = true),
            TaskNote(notes[2], io.github.vlko.wolfmark.core.TaskLines.open("- [ ] From an import: only shown"), editable = false),
        )
        shot("open-tasks", state.copy(theme = "light", tasksOnly = true, taskNotes = tasks))
    }

    @Test
    fun aWeekOfTheMonthIsNamedByANote() {
        val labelled = TagColors.parse(
            """{"version":1,"tags":[{"name":"work","color":"#2F6FEB"},{"name":"meeting","color":"#F2B705"},
               {"name":"release","color":"#00A884","showInCalendarLabels":true},{"name":"family","color":"#E84A5F","showInCalendarLabels":true}]}""",
        )
        shot("month-labels", state.copy(theme = "light", view = CalendarView.MONTH, colors = labelled))
    }

    @Test
    fun aConflictCopySaysWhatItIsAndHowItDiffers() {
        val copy = note(5, "work_2208-DESKTOP-VLKO", "Calendar polish before 1.1", "The computer's version", 21)
        val lines = LineDiff.compact(LineDiff.diff("# Calendar polish\n\nGoal for this week.\n- [ ] Labels\nA line only the computer has\n", "# Calendar polish\n\nGoal for this week.\n- [x] Labels\n![](assets/2208-01.jpg)\n"))
        shot("conflict-copy", state.copy(theme = "light", notes = listOf(copy) + notes, copyConflict = CopyConflictView(copy, notes.first(), "DESKTOP-VLKO", "work_2208.md", lines)))
        shot(
            "conflict-copy-waiting",
            state.copy(theme = "light", notes = listOf(copy) + notes, copyConflict = CopyConflictView(copy, notes.first(), "DESKTOP-VLKO", "work_2208.md", lines, waiting = WaitingEdit(false, EditState.CONFLICT, null))),
        )
    }

    @Test
    fun settingsListWhatWaits() {
        val copy = note(5, "work_2208-DESKTOP-VLKO", "Calendar polish before 1.1", "The computer's version", 21)
        val waiting = listOf(
            WaitingItem(notes[1], WaitingKind.CONFLICT), WaitingItem(copy, WaitingKind.COPY),
            WaitingItem(notes[5], WaitingKind.UNSENT, "no connection"), WaitingItem(notes[8], WaitingKind.DRAFT),
        )
        shot("settings-waiting", state.copy(theme = "light", screen = Screen.SETTINGS, waiting = waiting))
        shot("week-waiting", state.copy(theme = "light", waiting = waiting))
    }

    @Test
    fun signIn() = shot("sign-in", UiState(screen = Screen.SIGN_IN, theme = "light"))

    @Test
    fun emptyNotebook() = shot("empty", UiState(screen = Screen.NOTES, theme = "light", today = today, selectedDay = today, week = CalendarModel.monday(today)))
}
