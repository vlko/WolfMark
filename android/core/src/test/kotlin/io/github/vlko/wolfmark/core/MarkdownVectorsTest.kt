package io.github.vlko.wolfmark.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * The Markdown rules the editor shares with the desktop, against the vectors the desktop tests read too
 * (`testdata/markdown-editing.json`, `testdata/markdown-lexer.json`): the same command on the same text gives the
 * same text and selection, the same line gives the same tokens.
 */
class MarkdownVectorsTest {
    private fun vectors(name: String) = JSONObject(File(System.getProperty("wolfmark.testdata"), name).readText())

    /** "TaskDoneText" → TASK_DONE_TEXT: the desktop's names of kinds. */
    private fun constant(name: String) = name.replace(Regex("(?<=[a-z])(?=[A-Z])"), "_").uppercase()

    @Test
    fun editingCommandsGiveTheTextAndSelectionOfTheDesktop() {
        val cases = vectors("markdown-editing.json").getJSONArray("cases")
        assertTrue(cases.length() > 80)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val op = c.getString("op")
            val arg = c.optString("arg")
            val text = c.getString("text")
            val start = c.getInt("selStart")
            val length = c.getInt("selLength")
            val what = "$op $arg '$text' $start+$length"

            val edit = when (op) {
                "wrap" -> MarkdownEditing.toggleWrap(text, start, length, arg)
                "code" -> MarkdownEditing.toggleCode(text, start, length)
                "link" -> MarkdownEditing.insertLink(text, start, length)
                "task" -> MarkdownEditing.toggleTask(text, start)
                "block" -> MarkdownEditing.toggleBlock(text, start, length, BlockKind.valueOf(constant(arg)))
                "heading" -> MarkdownEditing.toggleHeading(text, start, arg.toInt())
                "continue" -> MarkdownEditing.continueList(text, start)
                "indent" -> MarkdownEditing.indent(text, start, length, arg == "out")
                else -> error("Unknown command $op")
            }

            assertEquals(what, BlockKind.valueOf(constant(c.getString("block"))), MarkdownEditing.getBlock(text, start))
            if (c.isNull("expectedText")) {
                assertNull(what, edit)
            } else {
                assertEquals(what, c.getString("expectedText"), edit!!.applyTo(text))
                assertEquals(what, c.getInt("expectedSelStart"), edit.selectionStart)
                assertEquals(what, c.getInt("expectedSelLength"), edit.selectionLength)
            }
        }
    }

    @Test
    fun linesGiveTheTokensOfTheDesktop() {
        val documents = vectors("markdown-lexer.json").getJSONArray("documents")
        assertTrue(documents.length() > 20)
        var lineCount = 0
        for (d in 0 until documents.length()) {
            val document = documents.getJSONObject(d)
            var state = if (document.getString("start") == "DocumentStart") LineState.DOCUMENT_START else LineState.NORMAL
            val lines = document.getJSONArray("lines")
            for (l in 0 until lines.length()) {
                val expected = lines.getJSONObject(l)
                val line = expected.getString("line")
                val tokens = ArrayList<MarkdownToken>()
                state = MarkdownLineLexer.tokenize(line, state, tokens)

                val listed = expected.getJSONArray("tokens").let { a -> (0 until a.length()).map { a.getString(it) } }
                assertEquals(line, listed, tokens.map { t -> "${t.start} ${t.length} ${kindName(t.kind)}" })
                val after = if (state.kind == LineStateKind.FENCED_CODE) "FencedCode ${state.fenceChar} ${state.fenceLength}" else kindName(state.kind)
                assertEquals(line, expected.getString("stateAfter"), after)
                lineCount++
            }
        }
        assertTrue(lineCount > 50)
    }

    @Test
    fun theMenuCommandsAreTheDesktopsCommands() {
        fun run(command: FormatCommand, text: String, start: Int, length: Int) = MarkdownEditing.apply(command, text, start, length).applyTo(text)

        assertEquals("a **word** b", run(FormatCommand.BOLD, "a word b", 2, 4))
        assertEquals("a word b", run(FormatCommand.BOLD, "a **word** b", 4, 4))
        assertEquals("a *word* b", run(FormatCommand.ITALIC, "a word b", 2, 4))
        assertEquals("a ~~word~~ b", run(FormatCommand.STRIKETHROUGH, "a word b", 2, 4))
        assertEquals("a `word` b", run(FormatCommand.CODE, "a word b", 2, 4))
        assertEquals("```\na\nb\n```", run(FormatCommand.CODE, "a\nb", 0, 3))
        assertEquals("see [docs](https://)", run(FormatCommand.LINK, "see docs", 4, 4))
        assertEquals("## nadpis", run(FormatCommand.HEADING2, "nadpis", 0, 6))
        assertEquals("nadpis", run(FormatCommand.HEADING2, "## nadpis", 3, 6))
        assertEquals("# a\n# b", run(FormatCommand.HEADING1, "a\nb", 0, 3))
        assertEquals("### a", run(FormatCommand.HEADING3, "# a", 2, 1))
        assertEquals("- a\n- b", run(FormatCommand.BULLET, "a\nb", 0, 3))
        assertEquals("- [ ] a\n- [x] b", run(FormatCommand.TASK, "a\n- [x] b", 0, 9))
        assertEquals("> a", run(FormatCommand.QUOTE, "a", 0, 1))
    }

    @Test
    fun aWholeNoteIsColouredLineByLineWithTheStateCarriedOn() {
        val text = "---\ntitle: x\n---\n# Nadpis\n\n```\n# kód\n```\n- [x] hotovo **tučné**"
        val ranges = MarkdownHighlight.ranges(text)
        fun parts(kind: MarkdownTokenKind) = ranges.filter { it.kind == kind }.map { text.substring(it.start, it.end) }

        assertEquals(listOf("---", "title: x", "---"), parts(MarkdownTokenKind.FRONT_MATTER))
        assertEquals(listOf("# Nadpis"), parts(MarkdownTokenKind.HEADING1))
        assertEquals(listOf("```", "```"), parts(MarkdownTokenKind.CODE_FENCE))
        assertEquals(listOf("# kód"), parts(MarkdownTokenKind.CODE_BLOCK))
        assertEquals(listOf("[x]"), parts(MarkdownTokenKind.TASK_DONE))
        assertEquals(listOf(" hotovo **tučné**"), parts(MarkdownTokenKind.TASK_DONE_TEXT))
        assertEquals(listOf("tučné"), parts(MarkdownTokenKind.STRONG))
        assertTrue(MarkdownHighlight.ranges("").isEmpty())
        assertTrue(MarkdownHighlight.ranges("\n\n").isEmpty())
        assertEquals(listOf("b"), MarkdownHighlight.ranges("a\n*b*").filter { it.kind == MarkdownTokenKind.EMPHASIS }.map { "a\n*b*".substring(it.start, it.end) })
    }

    /** TASK_DONE_TEXT → "TaskDoneText". */
    private fun kindName(kind: Enum<*>) = kind.name.split('_').joinToString("") { it.lowercase().replaceFirstChar(Char::uppercase) }

    @Test
    fun theCaretLineIsCountedFromOne() {
        assertEquals(1 to 1, LineInfo.of("", 0))
        assertEquals(1 to 1, LineInfo.of("jeden riadok", 5))
        assertEquals(1 to 3, LineInfo.of("a\nb\nc", 1))
        assertEquals(2 to 3, LineInfo.of("a\nb\nc", 2))
        assertEquals(3 to 3, LineInfo.of("a\nb\nc", 5))
        assertEquals(2 to 2, LineInfo.of("a\n", 2))
        assertEquals(3 to 3, LineInfo.of("a\nb\nc", 99))
    }

    @Test
    fun aDifferenceShowsWhatEachSideHasAlone() {
        val mine = "# Porada\n\n- [x] zavolať\n- [ ] poslať\nkoniec"
        val theirs = "# Porada\n\n- [ ] zavolať\n- [ ] poslať\npridané na počítači\nkoniec"

        assertEquals(
            listOf(
                DiffLine(DiffKind.SAME, "# Porada"),
                DiffLine(DiffKind.SAME, ""),
                DiffLine(DiffKind.MINE, "- [x] zavolať"),
                DiffLine(DiffKind.THEIRS, "- [ ] zavolať"),
                DiffLine(DiffKind.SAME, "- [ ] poslať"),
                DiffLine(DiffKind.THEIRS, "pridané na počítači"),
                DiffLine(DiffKind.SAME, "koniec"),
            ),
            LineDiff.diff(mine, theirs),
        )
        assertTrue(LineDiff.diff(mine, mine).all { it.kind == DiffKind.SAME })
        assertEquals(listOf(DiffLine(DiffKind.MINE, "a"), DiffLine(DiffKind.THEIRS, "b")), LineDiff.diff("a", "b"))
        assertEquals(listOf(DiffLine(DiffKind.SAME, "a"), DiffLine(DiffKind.MINE, "")), LineDiff.diff("a\n", "a"))
    }

    @Test
    fun bothVersionsGoIntoOneTextWithTheDifferencesMarked() {
        val mine = "# Porada\n\n- [x] zavolať\n- [ ] poslať\nkoniec\nlen v telefóne"
        val theirs = "# Porada\n\n- [ ] zavolať\n- [ ] poslať\npridané na počítači\nkoniec"

        val merged = LineDiff.merged(mine, theirs, "telefón", "OneDrive")

        assertEquals(
            """
            # Porada

            <<<<<<< telefón
            - [x] zavolať
            =======
            - [ ] zavolať
            >>>>>>> OneDrive
            - [ ] poslať
            <<<<<<< telefón
            =======
            pridané na počítači
            >>>>>>> OneDrive
            koniec
            <<<<<<< telefón
            len v telefóne
            =======
            >>>>>>> OneDrive
            """.trimIndent(),
            merged,
        )
        assertTrue(LineDiff.hasMarkers(merged))
        assertEquals(mine, LineDiff.merged(mine, mine, "a", "b"))
        // Tidied up by hand: no markers left. A heading underlined with equals signs is not one.
        assertTrue(!LineDiff.hasMarkers("# Porada\n\nNadpis\n=======\n- [x] zavolať"))
        assertTrue(!LineDiff.hasMarkers(">>>>>>> citát v citáte\n<<<<<<< nie je blok"))
        assertTrue(LineDiff.hasMarkers("a\n<<<<<<< telefón\nb\n>>>>>>> OneDrive"))
    }

    @Test
    fun tableColumnsKeepTheirWidthUntilTheTableNoLongerFits() {
        // The desktop's cases (MarkdownTableTests).
        assertEquals(listOf(50.0, 80.0), TableColumns.fit(listOf(50.0, 80.0), 200.0, 30.0).toList())
        assertEquals(listOf(40.0, 130.0, 130.0), TableColumns.fit(listOf(40.0, 500.0, 300.0), 300.0, 30.0).toList())
        assertEquals(listOf(30.0, 30.0), TableColumns.fit(listOf(10.0, 500.0), 40.0, 30.0).toList())
        assertEquals(emptyList<Double>(), TableColumns.fit(emptyList(), 100.0, 30.0).toList())
    }

    @Test
    fun aTableLineIsCutAtItsPipes() {
        assertEquals(listOf("Area", "Status"), TableColumns.cells("| Area | Status |"))
        assertEquals(listOf("Area", "Status"), TableColumns.cells("Area | Status"))
        assertEquals(listOf("Area", "Status"), TableColumns.cells("> | Area | Status |")) // a table in a quote
        assertEquals(listOf(TableAlign.LEFT, TableAlign.CENTER), TableColumns.alignments(">> |---|:-:|"))
        assertEquals("| a > b |", TableColumns.withoutQuote("| a > b |"))
        assertEquals(listOf("a | b", "", "c"), TableColumns.cells("| a \\| b |  | c |"))
        assertEquals(listOf(TableAlign.LEFT, TableAlign.CENTER, TableAlign.RIGHT, TableAlign.LEFT), TableColumns.alignments("|---|:---:|--:|:--|"))
        assertNull(TableColumns.alignments("| Area | Status |"))
        assertNull(TableColumns.alignments("| :: | --- |"))
    }

    @Test
    fun twoVersionsDifferAsOnTheDesktop() {
        val root = vectors("line-diff.json")
        val context = root.getInt("context")
        val mineLabel = root.getString("mineLabel")
        val theirsLabel = root.getString("theirsLabel")
        fun written(line: DiffLine) = when (line.kind) {
            DiffKind.SAME -> "= "
            DiffKind.MINE -> "- "
            DiffKind.THEIRS -> "+ "
            DiffKind.GAP -> "~ "
        } + line.text
        val cases = root.getJSONArray("cases")
        assertTrue(cases.length() >= 8)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val name = c.getString("name")
            val mine = c.getString("mine")
            val theirs = c.getString("theirs")
            fun listed(key: String) = c.getJSONArray(key).let { a -> (0 until a.length()).map { a.getString(it) } }
            val diff = LineDiff.diff(mine, theirs)
            assertEquals(name, listed("diff"), diff.map(::written))
            assertEquals(name, listed("compact"), LineDiff.compact(diff, context).map(::written))
            assertEquals(name, c.getString("merged"), LineDiff.merged(mine, theirs, mineLabel, theirsLabel))
        }
        val markers = root.getJSONArray("markers")
        for (i in 0 until markers.length()) {
            val m = markers.getJSONObject(i)
            assertEquals(m.getString("text"), m.getBoolean("has"), LineDiff.hasMarkers(m.getString("text")))
        }
    }

    @Test
    fun longUnchangedStretchesAreFolded() {
        val same = (1..20).map { "riadok $it" }
        val mine = (same.take(10) + "moje" + same.drop(10)).joinToString("\n")
        val theirs = same.joinToString("\n")

        val compact = LineDiff.compact(LineDiff.diff(mine, theirs), context = 2)

        assertEquals(
            listOf(
                DiffLine(DiffKind.GAP, "8"),
                DiffLine(DiffKind.SAME, "riadok 9"),
                DiffLine(DiffKind.SAME, "riadok 10"),
                DiffLine(DiffKind.MINE, "moje"),
                DiffLine(DiffKind.SAME, "riadok 11"),
                DiffLine(DiffKind.SAME, "riadok 12"),
                DiffLine(DiffKind.GAP, "8"),
            ),
            compact,
        )
        assertEquals(listOf(DiffLine(DiffKind.GAP, "20")), LineDiff.compact(LineDiff.diff(theirs, theirs)))
    }

    @Test
    fun longQuotesFoldAsOnTheDesktop() {
        val root = vectors("quote-folds.json")
        assertEquals(root.getInt("shownLines"), QuoteFolds.SHOWN_LINES)
        assertEquals(root.getInt("minHidden"), QuoteFolds.MIN_HIDDEN)
        val cases = root.getJSONArray("cases")
        assertTrue(cases.length() >= 24)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val lines = c.getJSONArray("lines").let { a -> (0 until a.length()).map { a.getString(it) } }
            val listed = c.getJSONArray("folds").let { a -> (0 until a.length()).map { a.getString(it) } }
            assertEquals(c.getString("name"), listed, QuoteFolds.find(lines).map { "${it.firstLine} ${it.lineCount} ${it.shownCount}" })
        }
    }

    @Test
    fun aFoldedQuoteIsRenderedAsItsFirstLinesAndALinkThatOpensIt() {
        val quote = (1..7).joinToString("\n") { "> riadok $it" }
        val text = "# Nadpis\n\n$quote\n\nkoniec\n\n$quote"
        val more = { hidden: Int -> "ďalších $hidden" }
        val folded = "> riadok 1\n> riadok 2\n> riadok 3\n\n[ďalších 4]"

        // The link is a paragraph under the quote – no empty quote line before it (the renderer draws those wide).
        assertEquals(
            "# Nadpis\n\n$folded(wolfmark-fold:2)\n\nkoniec\n\n$folded(wolfmark-fold:12)",
            QuoteFolds.collapse(text, emptySet(), "menej", more),
        )
        // An opened fold is whole, with a link after it that folds it again.
        assertEquals(
            "# Nadpis\n\n$quote\n\n[menej](wolfmark-fold:2)\n\nkoniec\n\n$folded(wolfmark-fold:12)",
            QuoteFolds.collapse(text, setOf(2), "menej", more),
        )
        assertEquals("text\n> a\n> b\n", QuoteFolds.collapse("text\n> a\n> b\n", emptySet(), "menej", more))
        assertEquals("> riadok 1\n> riadok 2\n> riadok 3\n\n[x](wolfmark-fold:0)\n", QuoteFolds.collapse("$quote\n", emptySet(), "menej") { "[x]" })
        // Empty quote lines at the end of the shown part are left out; text right after the quote stays a paragraph of its own.
        assertEquals(
            "> odsek\n\n[ďalších 4](wolfmark-fold:0)\n\nhneď za citátom",
            QuoteFolds.collapse("> odsek\n>\n>\n> a\n> b\n> c\n> d\nhneď za citátom", emptySet(), "menej", more),
        )

        assertEquals("odsek\n\n- a\n> vnorený\n| A | B |\nbez značky", QuoteFolds.unquote("> odsek\n>\n> - a\n>> vnorený\n  >| A | B |\nbez značky"))
        assertEquals(12, QuoteFolds.linkTarget("wolfmark-fold:12"))
        assertNull(QuoteFolds.linkTarget("https://example.com"))
        assertNull(QuoteFolds.linkTarget("wolfmark-fold:x"))
    }
}
