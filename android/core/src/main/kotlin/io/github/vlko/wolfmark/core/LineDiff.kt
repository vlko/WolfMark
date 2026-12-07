package io.github.vlko.wolfmark.core

/** Where the caret is in a text: for the "L 3/12" indicator of the editor. */
object LineInfo {
    /** The 1-based line of [caret] and the number of lines; an empty text has one line. */
    fun of(text: CharSequence, caret: Int): Pair<Int, Int> {
        val at = caret.coerceIn(0, text.length)
        var line = 1
        var total = 1
        for (i in text.indices) {
            if (text[i] == '\n') {
                total++
                if (i < at) line++
            }
        }
        return line to total
    }
}

enum class DiffKind {
    /** The line is in both versions. */
    SAME,

    /** Only in the first version (the phone's). */
    MINE,

    /** Only in the second version (the one in OneDrive). */
    THEIRS,

    /** Unchanged lines left out between two changes; [DiffLine.text] is their count. */
    GAP,
}

data class DiffLine(val kind: DiffKind, val text: String)

/**
 * A line-by-line difference of two versions of a note, for the conflict screen: what only the phone has, what only
 * OneDrive has, and the unchanged lines around.
 */
object LineDiff {
    /** Every line of both texts in order, each marked as shared or as belonging to one side. */
    fun diff(mine: String, theirs: String): List<DiffLine> {
        val a = mine.split('\n')
        val b = theirs.split('\n')
        var head = 0
        while (head < a.size && head < b.size && a[head] == b[head]) head++
        var tail = 0
        while (tail < a.size - head && tail < b.size - head && a[a.size - 1 - tail] == b[b.size - 1 - tail]) tail++

        val result = ArrayList<DiffLine>(a.size + b.size)
        for (i in 0 until head) result += DiffLine(DiffKind.SAME, a[i])
        middle(a.subList(head, a.size - tail), b.subList(head, b.size - tail), result)
        for (i in a.size - tail until a.size) result += DiffLine(DiffKind.SAME, a[i])
        return result
    }

    /** Longest common subsequence of the differing middle; texts too large for the table are shown as replaced whole. */
    private fun middle(a: List<String>, b: List<String>, out: MutableList<DiffLine>) {
        if (a.isEmpty() || b.isEmpty() || a.size.toLong() * b.size > MAX_CELLS) {
            a.forEach { out += DiffLine(DiffKind.MINE, it) }
            b.forEach { out += DiffLine(DiffKind.THEIRS, it) }
            return
        }
        val n = a.size
        val m = b.size
        val table = Array(n + 1) { IntArray(m + 1) }
        for (i in n - 1 downTo 0) {
            for (j in m - 1 downTo 0) {
                table[i][j] = if (a[i] == b[j]) table[i + 1][j + 1] + 1 else maxOf(table[i + 1][j], table[i][j + 1])
            }
        }
        var i = 0
        var j = 0
        while (i < n && j < m) {
            when {
                a[i] == b[j] -> {
                    out += DiffLine(DiffKind.SAME, a[i])
                    i++
                    j++
                }
                table[i + 1][j] >= table[i][j + 1] -> out += DiffLine(DiffKind.MINE, a[i++])
                else -> out += DiffLine(DiffKind.THEIRS, b[j++])
            }
        }
        while (i < n) out += DiffLine(DiffKind.MINE, a[i++])
        while (j < m) out += DiffLine(DiffKind.THEIRS, b[j++])
    }

    /**
     * Both versions in one text, to be put right by hand: what they share once, and every place where they differ
     * as a block between markers, the way version control shows a conflict –
     * ```
     * <<<<<<< phone
     * the phone's lines
     * =======
     * OneDrive's lines
     * >>>>>>> OneDrive
     * ```
     * A side that has nothing at such a place leaves its half empty.
     */
    fun merged(mine: String, theirs: String, mineLabel: String, theirsLabel: String): String {
        val out = ArrayList<String>()
        val mineRun = ArrayList<String>()
        val theirsRun = ArrayList<String>()
        fun flush() {
            if (mineRun.isEmpty() && theirsRun.isEmpty()) return
            out += "$MARK_MINE $mineLabel"
            out += mineRun
            out += MARK_BETWEEN
            out += theirsRun
            out += "$MARK_THEIRS $theirsLabel"
            mineRun.clear()
            theirsRun.clear()
        }
        for (line in diff(mine, theirs)) {
            when (line.kind) {
                DiffKind.MINE -> mineRun += line.text
                DiffKind.THEIRS -> theirsRun += line.text
                else -> {
                    flush()
                    out += line.text
                }
            }
        }
        flush()
        return out.joinToString("\n")
    }

    /**
     * True while a text still has a block of [merged] in it – a note in that state is not finished. (A lone line of
     * equals signs is ordinary Markdown: only the opening and the closing marker together count.)
     */
    fun hasMarkers(text: String): Boolean {
        var opened = false
        for (line in text.split('\n')) {
            if (line.startsWith("$MARK_MINE ") || line == MARK_MINE) opened = true
            if (opened && (line.startsWith("$MARK_THEIRS ") || line == MARK_THEIRS)) return true
        }
        return false
    }

    const val MARK_MINE = "<<<<<<<"
    const val MARK_BETWEEN = "======="
    const val MARK_THEIRS = ">>>>>>>"

    /**
     * The difference with long unchanged stretches folded: [context] lines stay around every change, the rest become
     * one [DiffKind.GAP] line carrying their count.
     */
    fun compact(lines: List<DiffLine>, context: Int = 2): List<DiffLine> {
        val keep = BooleanArray(lines.size)
        lines.forEachIndexed { i, line ->
            if (line.kind != DiffKind.SAME) {
                for (k in maxOf(0, i - context)..minOf(lines.size - 1, i + context)) keep[k] = true
            }
        }
        val result = ArrayList<DiffLine>()
        var skipped = 0
        lines.forEachIndexed { i, line ->
            if (keep[i]) {
                if (skipped > 0) result += DiffLine(DiffKind.GAP, skipped.toString())
                skipped = 0
                result += line
            } else {
                skipped++
            }
        }
        if (skipped > 0) result += DiffLine(DiffKind.GAP, skipped.toString())
        return result
    }

    private const val MAX_CELLS = 4_000_000L
}
