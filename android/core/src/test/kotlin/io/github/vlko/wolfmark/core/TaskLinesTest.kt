package io.github.vlko.wolfmark.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId

/** M12-22: a task ticked in the reader; M12-09: what the month view and the list of open tasks are made of. */
class TaskLinesTest {
    private val note = """
        # Plan

        - [ ] call back
        - [x] send the report
          - [ ] nested one
        > - [ ] in a quote
        > > * [X] deeper

        ```
        - [ ] not a task, code
        ```
        - [ ] call back
        + [ ]
        - [] not a box
    """.trimIndent()

    @Test
    fun tasksAreListItemsWithABoxAlsoInQuotesButNotInCode() {
        val tasks = TaskLines.all(note)
        assertEquals(listOf("call back", "send the report", "nested one", "in a quote", "deeper", "call back", ""), tasks.map { it.text })
        assertEquals(listOf(false, true, false, false, true, false, false), tasks.map { it.done })
        assertEquals(listOf(2, 3, 4, 5, 6, 11, 12), tasks.map { it.line })
        assertEquals(listOf(0, 0, 0, 0, 0, 1, 0), tasks.map { it.occurrence })
        assertEquals("- [ ] in a quote", tasks[3].key)
        assertEquals(5, TaskLines.open(note).size)
    }

    @Test
    fun aTaskIsTickedAndUntickedWhereItStandsAndNothingElseChanges() {
        val ticked = TaskLines.toggle(note, "- [ ] call back", 0)!!
        assertEquals(note.replaceFirst("- [ ] call back", "- [x] call back"), ticked)
        assertEquals(note, TaskLines.toggle(ticked, "- [x] call back", 0))

        // The second of two tasks that read the same.
        val second = TaskLines.toggle(note, "- [ ] call back", 1)!!
        assertEquals(note.lines().mapIndexed { i, l -> if (i == 11) "- [x] call back" else l }.joinToString("\n"), second)

        // Inside quotes the marks stay; an upper-case X is a tick too.
        assertEquals(note.replace("> - [ ] in a quote", "> - [x] in a quote"), TaskLines.toggle(note, "- [ ] in a quote", 0))
        assertEquals(note.replace("> > * [X] deeper", "> > * [ ] deeper"), TaskLines.toggle(note, "* [X] deeper", 0))
        assertEquals(note.replace("  - [ ] nested one", "  - [x] nested one"), TaskLines.toggle(note, TaskLines.key("  - [ ] nested one")!!, 0))
    }

    @Test
    fun aTaskThatIsNoLongerThereChangesNothing() {
        assertNull(TaskLines.toggle(note, "- [ ] gone", 0))
        assertNull(TaskLines.toggle(note, "- [ ] not a task, code", 0))
        assertNull(TaskLines.key("plain line"))
        // Fewer such tasks than when the note was shown: the first one.
        assertEquals(note.replace("- [x] send the report", "- [ ] send the report"), TaskLines.toggle(note, "- [x] send the report", 3))
    }

    @Test
    fun lineEndsOfWindowsStayAsTheyAre() {
        assertEquals("- [x] a\r\n- [ ] b\r\n", TaskLines.toggle("- [ ] a\r\n- [ ] b\r\n", "- [ ] a", 0))
        assertEquals("- [ ] a\r\n- [x] b", TaskLines.toggle("- [ ] a\r\n- [ ] b", "- [ ] b", 0))
    }

    @Test
    fun aWeekIsNamedByItsFirstNoteWithALabelTag() {
        fun at(day: Int, name: String, title: String) = MirrorNote(NotePath.parse("2026/11/%02d/%s.md".format(day, name))!!, title, "", 0)
        val model = CalendarModel(
            listOf(at(3, "work_0900", "Plain"), at(5, "release_1400", "v1.1 out"), at(4, "release_1000", "Freeze"), at(4, "release_0800", ""), at(30, "release_0900", "Next")),
            ZoneId.of("UTC"),
        )
        val labels = TagColors.parse("""{"tags":[{"name":"Release","showInCalendarLabels":true},{"name":"work","color":"#112233"}]}""").labelTags
        assertEquals(setOf("release"), labels)
        val november = YearMonth.of(2026, 11)
        assertEquals("Freeze", model.weekLabel(LocalDate.of(2026, 11, 2), november, labels)?.title)
        assertNull(model.weekLabel(LocalDate.of(2026, 11, 9), november, labels))
        assertNull(model.weekLabel(LocalDate.of(2026, 11, 2), november, emptySet()))
        // The week of 30 November belongs to both months; its note is named only in its own.
        assertEquals("Next", model.weekLabel(LocalDate.of(2026, 11, 30), november, labels)?.title)
        assertNull(model.weekLabel(LocalDate.of(2026, 11, 30), YearMonth.of(2026, 12), labels))
    }

    @Test
    fun everyLineIsALineOfItsOwn() {
        val b = "  " // the two spaces that break a line
        // Lines of a paragraph: each one ends where it was ended.
        assertEquals("Text$b\nDruhý riadok$b\ntretí", ReaderText.ownLines("Text\nDruhý riadok\ntretí"))
        assertEquals("one\n\ntwo", ReaderText.ownLines("one\n\ntwo"))
        // Right under a list: an empty line, so it is no part of the last item.
        assertEquals("- [ ] a$b\n- [ ] b$b\n\ntext$b\nmore", ReaderText.ownLines("- [ ] a\n- [ ] b\ntext\nmore"))
        assertEquals("1. one$b\n\nafter", ReaderText.ownLines("1. one\nafter"))
        // Indented under its item it is the item's own text; nested items are items.
        assertEquals("- a$b\n  still a$b\n  - nested$b\n\nout", ReaderText.ownLines("- a\n  still a\n  - nested\nout"))
        // In a quote the empty line is a quoted one.
        assertEquals("> - [ ] a$b\n>\n> text$b\nplain", ReaderText.ownLines("> - [ ] a\n> text\nplain"))
        // Left alone: code, tables, a heading with its underline, a line already broken, a single line.
        for (same in listOf("```\n- a\ntext\n```", "| a | b |\n|---|---|\n| 1 | 2 |", "a | b\n--- | ---\n1 | 2", "Title\n=====", "a  \nb", "a\\\nb", "- a", "")) {
            assertEquals(same, ReaderText.ownLines(same))
        }
        assertEquals("text\n```\ncode\nmore\n```\nafter", ReaderText.ownLines("text\n```\ncode\nmore\n```\nafter"))
    }
}
