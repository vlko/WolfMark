package io.github.vlko.wolfmark.core

/**
 * One prompt of a Claude Code session note and what followed it: the lines of the prompt under `### HH:mm`, the
 * quote with the turn's line (`> 14:03 – 14:41 · 38 min · files 2`), the trace and the answer, and what else stands
 * before the next prompt (a compaction's quote). Lines are 0-based, of the note's file.
 *
 * @param headingLine the line of `### HH:mm`
 * @param start when the prompt was written, minutes of the day
 * @param quoteLine the turn's line, -1 when the turn left none (a local command, an older note)
 * @param quoteCount lines of the turn's quote, the turn's line included
 * @param end when the turn ended, minutes of the day; null while it is open or when it left no line
 * @param duration "38 min" as written, null without an end
 * @param mark the word after the duration (interrupted, unfinished), in the language the note was written in
 * @param counts "files 2 · commands 12" as written, empty when the turn used no tools
 */
data class SessionTurn(
    val headingLine: Int,
    val start: Int,
    val promptLine: Int,
    val promptCount: Int,
    val quoteLine: Int,
    val quoteCount: Int,
    val end: Int?,
    val duration: String?,
    val mark: String?,
    val counts: String,
    val tailLine: Int,
    val tailCount: Int,
) {
    /** The turn has a line but no end yet: Claude still works, or the transcript ends in the turn. */
    val isOpen get() = quoteLine >= 0 && end == null

    /** The turn was stopped by the user: its mark is the word the import writes for that. The day page shows such a turn as its prompt alone. */
    val isInterrupted get() = end != null && mark != null && SessionNoteTurns.INTERRUPTED_WORDS.any { it.equals(mark, ignoreCase = true) }

    /**
     * How much the note knows of the turn: 0 a prompt nothing followed, 1 a turn still open, 2 one that has an end
     * but never finished (its transcript stopped in it), 3 a turn that ended. Of two copies of a prompt the one that
     * knows more is the one shown.
     */
    val completeness
        get() = when {
            quoteLine < 0 -> 0
            end == null -> 1
            mark != null && SessionNoteTurns.UNFINISHED_WORDS.any { it.equals(mark, ignoreCase = true) } -> 2
            else -> 3
        }

    /** How long Claude worked, in seconds, read back from [duration]; 0 when it cannot be read. */
    val workedSeconds get() = SessionNoteTurns.parseDuration(duration)
}

/** The turns of a session note and the project in its heading. */
data class SessionNote(val project: String?, val turns: List<SessionTurn>)

/**
 * Reads the prompts of a `ClaudeCode_HHmm.md` note back from its text (the desktop's `SessionNoteTurns`, M9-02 /
 * M12-30): the day page puts each of them on the day's timeline at its own time. Read tolerantly – a note without
 * `### HH:mm` headings has no turns and is shown as any other note; a heading inside front matter or a code block
 * is text, not a prompt. Held to the desktop's rule by `testdata/session-turns.json`.
 */
object SessionNoteTurns {
    /** "interrupted" in the languages of the app, as the desktop's import writes it after a turn's duration. */
    val INTERRUPTED_WORDS = listOf("interrupted", "prerušené")

    /** "unfinished" likewise: a turn that has an end but never finished. */
    val UNFINISHED_WORDS = listOf("unfinished", "nedokončené")

    private const val DASH = " – "
    private const val DOT = " · "

    fun parse(lines: List<String>): SessionNote {
        // Which lines are plain text: a heading or a quote counts only outside front matter and code.
        val plain = BooleanArray(lines.size)
        val tokens = ArrayList<MarkdownToken>()
        var state = LineState.DOCUMENT_START
        for (i in lines.indices) {
            tokens.clear()
            val next = MarkdownLineLexer.tokenize(lines[i], state, tokens)
            plain[i] = (state.kind == LineStateKind.NORMAL || state.kind == LineStateKind.DOCUMENT_START) && next.kind == LineStateKind.NORMAL
            state = next
        }

        var project: String? = null
        val headings = ArrayList<Pair<Int, Int>>()
        for (i in lines.indices) {
            if (!plain[i]) continue
            val line = lines[i]
            val time = if (line.startsWith("### ")) parseTime(line.substring(4).trimEnd()) else null
            if (time != null) {
                headings.add(i to time)
            } else if (project == null && headings.isEmpty() && line.startsWith("# ")) {
                project = line.substring(2).trim().ifEmpty { null }
            }
        }

        val turns = headings.mapIndexed { h, (heading, start) ->
            readTurn(lines, plain, heading, start, if (h + 1 < headings.size) headings[h + 1].first else lines.size)
        }
        return SessionNote(project, turns)
    }

    /** Lines of front matter at the start of a note – the day page leaves them out. */
    fun frontMatterLines(lines: List<String>): Int {
        if (lines.isEmpty() || lines[0].trimEnd() != "---") return 0
        for (i in 1 until lines.size) {
            val line = lines[i].trimEnd()
            if (line == "---" || line == "...") return i + 1
        }
        return 0
    }

    private class TurnLine(val end: Int?, val duration: String?, val mark: String?, val counts: String)

    private fun readTurn(lines: List<String>, plain: BooleanArray, heading: Int, start: Int, end: Int): SessionTurn {
        var quote = -1
        var turn: TurnLine? = null
        for (i in heading + 1 until end) {
            if (!plain[i]) continue
            turn = readTurnLine(lines[i], start)
            if (turn != null) {
                quote = i
                break
            }
        }

        val (promptLine, promptCount) = trim(lines, heading + 1, if (quote >= 0) quote else end)
        if (quote < 0 || turn == null) {
            return SessionTurn(heading, start, promptLine, promptCount, -1, 0, null, null, null, "", end, 0)
        }

        var quoteEnd = quote + 1
        while (quoteEnd < end && lines[quoteEnd].startsWith(">")) quoteEnd++
        val (tailLine, tailCount) = trim(lines, quoteEnd, end)
        return SessionTurn(heading, start, promptLine, promptCount, quote, quoteEnd - quote, turn.end, turn.duration, turn.mark, turn.counts, tailLine, tailCount)
    }

    /** `> 14:03 – 14:41 · 38 min · interrupted · files 2` or `> 14:03 – … · unfinished` of the prompt written at [start]. */
    private fun readTurnLine(line: String, start: Int): TurnLine? {
        if (!line.startsWith("> ") || line.length < 7 + DASH.length || parseTime(line.substring(2, 7)) != start || !line.startsWith(DASH, 7)) {
            return null
        }

        val rest = line.substring(7 + DASH.length)
        val cut = rest.indexOf(DOT)
        val to = if (cut < 0) rest else rest.substring(0, cut)
        val parts = if (cut < 0) emptyList() else rest.substring(cut + DOT.length).split(DOT)
        var first = 0
        var end: Int? = null
        var duration: String? = null
        if (to != "…") {
            val minutes = parseTime(to)
            if (minutes == null || parts.isEmpty()) return null
            end = minutes
            duration = parts[0].trim()
            first = 1
        }

        var mark: String? = null
        if (first < parts.size && !isCount(parts[first])) {
            mark = parts[first].trim()
            first++
        }

        return TurnLine(end, duration, mark, parts.drop(first).joinToString(DOT) { it.trim() })
    }

    /** "files 2": a word and a number – what tells a count from the word that marks the turn. */
    private fun isCount(part: String): Boolean {
        val text = part.trim()
        val space = text.lastIndexOf(' ')
        if (space <= 0 || space == text.length - 1) return false
        return text.substring(space + 1).all { it in '0'..'9' }
    }

    /** "HH:mm" as minutes of the day, null for anything else. */
    private fun parseTime(text: String): Int? {
        if (text.length != 5 || text[2] != ':' || !listOf(0, 1, 3, 4).all { text[it] in '0'..'9' }) return null
        val hours = (text[0] - '0') * 10 + (text[1] - '0')
        val minutes = (text[3] - '0') * 10 + (text[4] - '0')
        return if (hours < 24 && minutes < 60) hours * 60 + minutes else null
    }

    /** "12 s", "38 min", "2 h", "2 h 5 min" in seconds; 0 for anything else. */
    fun parseDuration(duration: String?): Int {
        if (duration.isNullOrBlank()) return 0
        val words = duration.split(' ').filter { it.isNotEmpty() }
        if (words.size % 2 != 0) return 0
        var seconds = 0
        for (i in words.indices step 2) {
            if (words[i].isEmpty() || !words[i].all { it in '0'..'9' }) return 0
            val number = words[i].toIntOrNull() ?: return 0
            seconds += when (words[i + 1]) {
                "s" -> number
                "min" -> number * 60
                "h" -> number * 3600
                else -> return 0
            }
        }
        return seconds
    }

    /** The lines of [from, to) without the empty ones at both ends: where they start and how many they are. */
    internal fun trim(lines: List<String>, from: Int, to: Int): Pair<Int, Int> {
        var first = from
        var last = to
        while (first < last && lines[first].isBlank()) first++
        while (last > first && lines[last - 1].isBlank()) last--
        return first to last - first
    }
}
