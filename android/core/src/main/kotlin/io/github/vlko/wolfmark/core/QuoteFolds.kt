package io.github.vlko.wolfmark.core

/**
 * A long block quote, folded when shown (M13-08, the desktop's `QuoteFold`): its first [SHOWN_LINES] lines stay, the
 * rest waits behind one row that opens it. Only how the note is shown – the file keeps every line. A quote is a run
 * of lines the lexer takes for a quote; it folds when at least [MIN_HIDDEN] lines would be hidden. Held to the
 * desktop's rule by `testdata/quote-folds.json`.
 */
data class QuoteFold(val firstLine: Int, val lineCount: Int) {
    val lastLine get() = firstLine + lineCount - 1

    /** The first line that is not shown while folded. */
    val firstHidden get() = firstLine + QuoteFolds.SHOWN_LINES

    val hiddenCount get() = lineCount - QuoteFolds.SHOWN_LINES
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
                if (i - first >= SHOWN_LINES + MIN_HIDDEN) folds.add(QuoteFold(first, i - first))
                first = -1
            }
        }
        return folds
    }

    /**
     * The note as it is handed to the renderer: of every fold that is not [open] only the shown lines, and after
     * them one more quote line with a link ([LINK_SCHEME]) that opens it; [more] is the link's text for a number of
     * hidden lines. A text without folds comes back as it is.
     */
    fun collapse(markdown: String, open: Set<Int>, more: (Int) -> String): String {
        val lines = markdown.split('\n')
        val folds = find(lines).filter { it.firstLine !in open }
        if (folds.isEmpty()) return markdown
        val out = StringBuilder(markdown.length)
        var next = 0
        for (fold in folds) {
            for (i in next until fold.firstHidden) out.append(lines[i]).append('\n')
            // An empty quote line first: the link is a paragraph of its own, not the end of the last shown line.
            out.append(">\n> [").append(more(fold.hiddenCount).replace("[", "").replace("]", "")).append("](").append(LINK_SCHEME).append(fold.firstLine).append(")\n")
            next = fold.lastLine + 1
        }
        for (i in next until lines.size) {
            out.append(lines[i])
            if (i < lines.size - 1) out.append('\n')
        }
        // The fold was the end of the text: the line end after the link is one too many.
        if (next == lines.size && out.isNotEmpty()) out.setLength(out.length - 1)
        return out.toString()
    }

    /** The first line of the fold a link opens, or null for any other link. */
    fun linkTarget(url: String): Int? = if (url.startsWith(LINK_SCHEME)) url.substring(LINK_SCHEME.length).toIntOrNull() else null
}
