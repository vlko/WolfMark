package io.github.vlko.wolfmark.core

/** A note's Markdown made ready for the reader, where the renderer's reading of it differs from how notes are written. */
object ReaderText {
    /** The line under a table's header or a heading written with an underline: nothing is to come between. */
    private val RULE = Regex("""^[\s|:=\-]*[-=][\s|:=\-]*$""")
    private val ITEM = Regex("""^(?:[-*+]|\d{1,9}[.)])(?:\s|$)""")

    /**
     * Every line of a note is a line of its own, as the desktop shows it – the note is read the way it was typed.
     * Markdown joins lines that follow each other: "one⏎two" reads "one two", and a line right under a list is
     * taken for more of its last item ("lazy continuation"). Two things are done about it, in the text handed to
     * the renderer only:
     *  - a line followed by another gets the two spaces at its end that make Markdown break the line there;
     *  - a line right under a list gets an empty line before it, so it is no part of the item (a line indented
     *    under its item stays part of it).
     * Fenced code and tables are left alone, and inside a quote the empty line is a quoted one.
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
            if (index < lines.lastIndex) {
                val next = TableColumns.withoutQuote(lines[index + 1]).trim()
                val breaks = !inCode && trimmed.isNotEmpty() && next.isNotEmpty() &&
                    !trimmed.startsWith("```") && !trimmed.startsWith("~~~") && !next.startsWith("```") && !next.startsWith("~~~") &&
                    '|' !in trimmed && !RULE.matches(trimmed) && !RULE.matches(next) &&
                    !line.endsWith("  ") && !line.endsWith("\\")
                if (breaks) out.append("  ")
                out.append('\n')
            }
        }
        return out.toString()
    }
}
