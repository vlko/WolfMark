package io.github.vlko.wolfmark.core

/** A note's Markdown made ready for the reader, where the renderer's reading of it differs from how notes are written. */
object ReaderText {
    private val ITEM = Regex("""^(?:[-*+]|\d{1,9}[.)])(?:\s|$)""")

    /**
     * A line written right under a list is a line of its own, as the desktop shows it. Markdown reads it as more
     * of the last item ("lazy continuation") – two tasks and a remark under them came out as the remark glued to
     * the second task. An empty line is put before such a line; a line indented under its item stays part of it.
     * Fenced code is left alone, and inside a quote the empty line is a quoted one.
     */
    fun ownLines(markdown: String): String {
        if ('\n' !in markdown) return markdown
        val lines = markdown.split('\n')
        val out = StringBuilder(markdown.length + 16)
        var inList = false
        var inCode = false
        lines.forEachIndexed { index, line ->
            val body = TableColumns.withoutQuote(line)
            val trimmed = body.trim()
            when {
                trimmed.startsWith("```") || trimmed.startsWith("~~~") -> {
                    inCode = !inCode
                    inList = false
                }
                inCode -> Unit
                trimmed.isEmpty() -> inList = false
                ITEM.containsMatchIn(trimmed) -> inList = true
                // Indented under the item: its own text, on purpose.
                body[0] == ' ' || body[0] == '\t' -> Unit
                inList -> {
                    out.append(line, 0, line.length - body.length).setLength(out.length.let { end ->
                        var e = end
                        while (e > 0 && out[e - 1] == ' ') e--
                        e
                    })
                    out.append('\n')
                    inList = false
                }
            }
            out.append(line)
            if (index < lines.lastIndex) out.append('\n')
        }
        return out.toString()
    }
}
