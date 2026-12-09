package io.github.vlko.wolfmark.core

import kotlin.math.floor

enum class TableAlign { LEFT, CENTER, RIGHT }

/**
 * A Markdown table as the reader draws it – the desktop's rules (`MarkdownTable`): cells between pipes, the second
 * line says how each column is aligned, and columns are as wide as their text until the table no longer fits.
 */
object TableColumns {
    /** The cells of one line of a table: split at pipes that are not escaped, the outer pipes left out, trimmed. */
    fun cells(quoted: String): List<String> {
        val line = withoutQuote(quoted)
        val cells = ArrayList<String>()
        val cell = StringBuilder()
        var i = 0
        while (i < line.length) {
            val c = line[i]
            if (c == '\\' && i + 1 < line.length && line[i + 1] == '|') {
                cell.append('|')
                i += 2
                continue
            }
            if (c == '|') {
                cells += cell.toString()
                cell.clear()
            } else {
                cell.append(c)
            }
            i++
        }
        cells += cell.toString()
        val trimmed = line.trim()
        val from = if (trimmed.startsWith("|")) 1 else 0
        val to = if (trimmed.endsWith("|") && !trimmed.endsWith("\\|") && cells.size > from) cells.size - 1 else cells.size
        return cells.subList(from, maxOf(from, to)).map { it.trim() }
    }

    /**
     * A table's line without the block quote markers it starts with (`> | a | b |`): a table can stand in a quote,
     * and the markers are no part of its first cell (the desktop's `MarkdownTable.QuotePrefix`).
     */
    fun withoutQuote(line: String): String {
        var pos = 0
        while (pos < line.length && line[pos] == ' ') pos++
        if (pos >= line.length || line[pos] != '>') return line
        while (pos < line.length && line[pos] == '>') {
            pos++
            while (pos < line.length && line[pos] == ' ') pos++
        }
        return line.substring(pos)
    }

    /** How the delimiter line (`|:---|:---:|---:|`) aligns each column; null when the line is not one. */
    fun alignments(line: String): List<TableAlign>? {
        val cells = cells(line)
        if (cells.isEmpty()) return null
        return cells.map { cell ->
            if (cell.isEmpty() || cell.any { it != '-' && it != ':' } || !cell.contains('-')) return null
            when {
                cell.startsWith(":") && cell.endsWith(":") -> TableAlign.CENTER
                cell.endsWith(":") -> TableAlign.RIGHT
                else -> TableAlign.LEFT
            }
        }
    }

    /**
     * Column widths for a grid: each its natural width when they fit; otherwise the narrow columns keep theirs and
     * the wide ones share the rest equally (water filling), never below [minimum]. The desktop's `FitColumns`.
     */
    fun fit(natural: List<Double>, available: Double, minimum: Double): DoubleArray {
        val widths = DoubleArray(natural.size) { maxOf(natural[it], minimum) }
        if (widths.sum() <= available) return widths

        val open = widths.indices.toMutableList()
        var left = available
        while (open.isNotEmpty()) {
            val share = left / open.size
            val narrow = open.filter { widths[it] <= share }
            if (narrow.isEmpty()) {
                for (c in open) widths[c] = maxOf(minimum, floor(share))
                break
            }
            for (c in narrow) {
                left -= widths[c]
                open.remove(c)
            }
        }
        return widths
    }
}
