package io.github.vlko.wolfmark.core

/** A stretch of a whole text to be drawn as [kind]; [end] is exclusive. Later ranges refine earlier ones. */
data class StyledRange(val start: Int, val end: Int, val kind: MarkdownTokenKind)

/**
 * What the editor colours: the tokens of [MarkdownLineLexer] for every line of a note, at their place in the whole
 * text. Lexing starts at the start of a note (front matter) and carries the line state through code blocks.
 */
object MarkdownHighlight {
    /** Notes longer than this are shown plain: lexing runs on every key, and nobody types a book on a phone. */
    const val MAX_LENGTH = 200_000

    fun ranges(text: CharSequence): List<StyledRange> {
        if (text.length > MAX_LENGTH) return emptyList()
        val result = ArrayList<StyledRange>()
        val tokens = ArrayList<MarkdownToken>()
        var state = LineState.DOCUMENT_START
        var lineStart = 0
        while (lineStart <= text.length) {
            var lineEnd = lineStart
            while (lineEnd < text.length && text[lineEnd] != '\n') lineEnd++
            tokens.clear()
            state = MarkdownLineLexer.tokenize(text.substring(lineStart, lineEnd), state, tokens)
            for (t in tokens) {
                if (t.length > 0) result += StyledRange(lineStart + t.start, lineStart + t.end, t.kind)
            }
            lineStart = lineEnd + 1
        }
        return result
    }
}
