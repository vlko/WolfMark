package io.github.vlko.wolfmark.core

/**
 * A task of a note: a list item with a box, `- [ ] call back` (also inside a quote).
 *
 * @param line the line it is on, from 0
 * @param text what is to be done – the line after its box
 * @param occurrence which of the tasks written exactly like this one it is, from 0
 */
data class TaskLine(val line: Int, val text: String, val done: Boolean, val key: String, val occurrence: Int)

/**
 * Ticks a task off – or back on – in the text of a note without the editor (M12-22; the desktop's `TaskLines`).
 * The reader knows a task by how its line reads ([key]) and by which of the lines reading so it is: the text shown
 * is not the file's – the front matter is gone and long quotes are folded – so a line number would point elsewhere.
 */
object TaskLines {
    private val TASK = Regex("""^((?:\s*>)*\s*[-*+]\s+\[)([ xX])(](?:\s.*)?)$""")

    /** How a task line reads: without the quote marks and the space around it. Null for a line that is no task. */
    fun key(line: String): String? =
        if (TASK.matches(line)) TableColumns.withoutQuote(line).trim() else null

    /** Every task of the text, in order. Lines of fenced code are not tasks, whatever they look like. */
    fun all(text: String): List<TaskLine> {
        val tasks = ArrayList<TaskLine>()
        val seen = HashMap<String, Int>()
        var inCode = false
        text.split('\n').forEachIndexed { index, raw ->
            val line = raw.trimEnd('\r')
            val trimmed = TableColumns.withoutQuote(line).trim()
            if (trimmed.startsWith("```") || trimmed.startsWith("~~~")) {
                inCode = !inCode
                return@forEachIndexed
            }
            if (inCode) return@forEachIndexed
            val match = TASK.matchEntire(line) ?: return@forEachIndexed
            val n = seen.getOrDefault(trimmed, 0)
            seen[trimmed] = n + 1
            tasks += TaskLine(index, match.groupValues[3].drop(1).trim(), match.groupValues[2] != " ", trimmed, n)
        }
        return tasks
    }

    fun open(text: String): List<TaskLine> = all(text).filter { !it.done }

    /**
     * The text with the task that reads [key] ticked when it was open and open when it was ticked – the
     * [occurrence]-th such task, the first one when there are fewer. Nothing else changes, not even the line ends.
     * Null when no task reads so any more.
     */
    fun toggle(text: String, key: String, occurrence: Int): String? {
        val same = all(text).filter { it.key == key }
        val task = same.getOrNull(occurrence) ?: same.firstOrNull() ?: return null
        var start = 0
        repeat(task.line) { start = text.indexOf('\n', start) + 1 }
        val end = text.indexOf('\n', start).let { if (it < 0) text.length else it }
        val line = text.substring(start, end)
        val match = TASK.matchEntire(line.trimEnd('\r')) ?: return null
        val box = start + match.groupValues[1].length
        return text.substring(0, box) + (if (task.done) " " else "x") + text.substring(box + 1)
    }
}
