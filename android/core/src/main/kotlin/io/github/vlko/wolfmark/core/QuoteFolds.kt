package io.github.vlko.wolfmark.core

/**
 * A long block quote, folded when shown (M13-08, the desktop's `QuoteFold`): its first [SHOWN_LINES] lines stay, the
 * rest waits behind one row that opens it. Only how the note is shown – the file keeps every line. A quote is a run
 * of lines the lexer takes for a quote; it folds when at least [MIN_HIDDEN] lines would be hidden. A table is never
 * cut: one that would cross the edge is hidden whole, or – when the quote starts with it – shown whole. Held to the
 * desktop's rule by `testdata/quote-folds.json`.
 */
data class QuoteFold(val firstLine: Int, val lineCount: Int, val shownCount: Int = QuoteFolds.SHOWN_LINES) {
    val lastLine get() = firstLine + lineCount - 1

    /** The first line that is not shown while folded. */
    val firstHidden get() = firstLine + shownCount

    val hiddenCount get() = lineCount - shownCount
}

object QuoteFolds {
    const val SHOWN_LINES = 3
    const val MIN_HIDDEN = 2

    /** The scheme of the link that opens a fold in the rendered note: `wolfmark-fold:<first line>`. */
    const val LINK_SCHEME = "wolfmark-fold:"

    /** The folds of a text given as lines, lexed from the start of a document. */
    fun find(lines: List<String>): List<QuoteFold> {
        val folds = ArrayList<QuoteFold>()
        val tokens = ArrayList<MarkdownToken>()
        var state = LineState.DOCUMENT_START
        var first = -1
        for (i in 0..lines.size) {
            var quote = false
            if (i < lines.size) {
                tokens.clear()
                state = MarkdownLineLexer.tokenize(lines[i], state, tokens)
                quote = tokens.firstOrNull()?.kind == MarkdownTokenKind.QUOTE
            }
            if (quote) {
                if (first < 0) first = i
            } else if (first >= 0) {
                if (i - first >= SHOWN_LINES + MIN_HIDDEN) {
                    val shown = shownOff(lines, first, i - 1, SHOWN_LINES)
                    if (i - first - shown >= MIN_HIDDEN) folds.add(QuoteFold(first, i - first, shown))
                }
                first = -1
            }
        }
        return folds
    }

    /**
     * How many lines of [first, last] stay shown when it folds to [shown] lines: that many, moved off a table that
     * would be cut – before it, or after it when the lines start with it. Also the rule of the day page's folded
     * notes (`DayPage`), as the desktop's `QuoteFold.ShownOff`.
     */
    fun shownOff(lines: List<String>, first: Int, last: Int, shown: Int): Int {
        val edge = first + shown // the first hidden line
        var line = first
        while (line < edge && line < last) {
            val header = lines[line]
            val aligns = if (hasPipe(header)) TableColumns.alignments(lines[line + 1]) else null
            if (aligns == null || !hasPipe(lines[line + 1]) || TableColumns.cells(header).size != aligns.size || depth(lines[line + 1]) != depth(header)) {
                line++
                continue
            }
            var end = line + 1
            while (end + 1 <= last && lines[end + 1].isNotBlank() && hasPipe(lines[end + 1]) && depth(lines[end + 1]) == depth(header)) end++
            if (end >= edge) return if (line == first) end - first + 1 else line - first
            line = end + 1
        }
        return shown
    }

    /** An unescaped pipe: what makes a line a row of a table. */
    private fun hasPipe(line: String): Boolean {
        var i = 0
        while (i < line.length) {
            if (line[i] == '\\') i++ else if (line[i] == '|') return true
            i++
        }
        return false
    }

    /** The number of block quote markers a line starts with. */
    private fun depth(line: String): Int {
        var pos = 0
        var depth = 0
        while (pos < line.length && line[pos] == ' ') pos++
        while (pos < line.length && line[pos] == '>') {
            depth++
            pos++
            while (pos < line.length && line[pos] == ' ') pos++
        }
        return depth
    }

    /**
     * The note as it is handed to the renderer: of every fold that is not [open] only the shown lines, and after
     * them a link ([LINK_SCHEME]) that opens it; an opened fold is whole, with a link after it that folds it again.
     * The link is a paragraph of its own right under the quote, not a line of it: inside, it would need an empty
     * quote line before it, and the renderer draws those as a wide gap (for the same reason empty quote lines at
     * the end of the shown part are left out). [more] is the opening link's text for a number of hidden lines,
     * [less] the closing link's. A text without folds comes back as it is.
     */
    fun collapse(markdown: String, open: Set<Int>, less: String, more: (Int) -> String): String {
        val lines = markdown.split('\n')
        val folds = find(lines)
        if (folds.isEmpty()) return markdown
        fun plain(text: String) = text.replace("[", "").replace("]", "")
        val out = StringBuilder(markdown.length + folds.size * 48)
        var next = 0
        for (fold in folds) {
            val opened = fold.firstLine in open
            var end = if (opened) fold.lastLine + 1 else fold.firstHidden
            while (end - 1 > fold.firstLine && lines[end - 1].trim().trimStart('>', ' ').isEmpty()) end-- // empty quote lines at the end
            for (i in next until end) out.append(lines[i]).append('\n')
            out.append("\n[").append(plain(if (opened) less else more(fold.hiddenCount))).append("](").append(LINK_SCHEME).append(fold.firstLine).append(")\n")
            next = fold.lastLine + 1
            // A paragraph of its own: text right after the quote must not run on in the link's line.
            if (next < lines.size && lines[next].isNotBlank()) out.append('\n')
        }
        for (i in next until lines.size) {
            out.append(lines[i])
            if (i < lines.size - 1) out.append('\n')
        }
        // The fold was the end of the text: the line end after the link is one too many.
        if (next == lines.size && out.isNotEmpty()) out.setLength(out.length - 1)
        return out.toString()
    }

    /**
     * The text inside a block quote: every line without its first quote marker (`> a` → `a`, `>> b` → `> b`; a
     * line that has none – a lazy continuation – as it is). The note view renders it as Markdown of its own beside
     * the quote's bar.
     */
    fun unquote(quote: String): String = quote.split('\n').joinToString("\n") { line ->
        var pos = 0
        while (pos < line.length && pos < 3 && line[pos] == ' ') pos++
        if (pos < line.length && line[pos] == '>') line.substring(if (pos + 1 < line.length && line[pos + 1] == ' ') pos + 2 else pos + 1) else line
    }

    /** The first line of the fold a link opens or folds again, or null for any other link. */
    fun linkTarget(url: String): Int? = if (url.startsWith(LINK_SCHEME)) url.substring(LINK_SCHEME.length).toIntOrNull() else null
}
