package io.github.vlko.wolfmark.core

enum class MarkdownTokenKind {
    /** Delimiter characters (#, **, `, [, ](…), >) – dimmed in the editor. */
    SYNTAX,
    HEADING1,
    HEADING2,
    HEADING3,
    HEADING4,
    HEADING5,
    HEADING6,
    STRONG,
    EMPHASIS,
    STRIKETHROUGH,
    INLINE_CODE,
    LINK_TEXT,
    LINK_URL,
    IMAGE,
    WIKI_LINK,
    AUTO_LINK,
    LIST_MARKER,
    TASK_OPEN,
    TASK_DONE,
    TASK_DONE_TEXT,
    QUOTE,
    CODE_FENCE,
    CODE_BLOCK,
    HORIZONTAL_RULE,

    /** `#slovo` or `#39` in the text: highlighted, but not a tag – a note's tag is only in its file name. */
    HASHTAG,
    FRONT_MATTER,
}

/** A styled range within one line. Tokens may overlap; later tokens refine earlier ones. */
data class MarkdownToken(val start: Int, val length: Int, val kind: MarkdownTokenKind) {
    val end: Int get() = start + length
}

enum class LineStateKind {
    /** First line of the document – front matter may start here. */
    DOCUMENT_START,
    NORMAL,
    FRONT_MATTER,
    FENCED_CODE,
}

/** Lexer state at a line boundary (needed for fenced code blocks and front matter). */
data class LineState(val kind: LineStateKind, val fenceChar: Char = '\u0000', val fenceLength: Int = 0) {
    companion object {
        val DOCUMENT_START = LineState(LineStateKind.DOCUMENT_START)
        val NORMAL = LineState(LineStateKind.NORMAL)
    }
}

/**
 * The desktop's `MarkdownLineLexer`, line for line: a lexer for highlighting, not a full CommonMark parser. It
 * carries only [LineState] between lines. Both are checked against `testdata/markdown-lexer.json` – a change here
 * is a change there and in the vectors.
 */
object MarkdownLineLexer {
    private const val MAX_INLINE_DEPTH = 2

    fun tokenize(line: String, state: LineState, tokens: MutableList<MarkdownToken>): LineState {
        when (state.kind) {
            LineStateKind.FRONT_MATTER -> {
                tokens += MarkdownToken(0, line.length, MarkdownTokenKind.FRONT_MATTER)
                val t = line.trimEnd()
                return if (t == "---" || t == "...") LineState.NORMAL else state
            }

            LineStateKind.FENCED_CODE -> {
                if (isClosingFence(line, state)) {
                    tokens += MarkdownToken(0, line.length, MarkdownTokenKind.CODE_FENCE)
                    return LineState.NORMAL
                }
                tokens += MarkdownToken(0, line.length, MarkdownTokenKind.CODE_BLOCK)
                return state
            }

            LineStateKind.DOCUMENT_START -> if (line.trimEnd() == "---") {
                tokens += MarkdownToken(0, line.length, MarkdownTokenKind.FRONT_MATTER)
                return LineState(LineStateKind.FRONT_MATTER)
            }

            LineStateKind.NORMAL -> Unit
        }
        return tokenizeNormal(line, tokens)
    }

    private fun tokenizeNormal(line: String, tokens: MutableList<MarkdownToken>): LineState {
        var indent = 0
        while (indent < line.length && line[indent] == ' ') indent++
        if (indent >= line.length) return LineState.NORMAL

        val c = line[indent]

        // Fenced code
        if (indent <= 3 && (c == '`' || c == '~')) {
            val run = countRun(line, indent, c, line.length)
            if (run >= 3 && (c == '~' || line.indexOf('`', indent + run) < 0)) {
                tokens += MarkdownToken(0, line.length, MarkdownTokenKind.CODE_FENCE)
                return LineState(LineStateKind.FENCED_CODE, c, run)
            }
        }

        // ATX heading
        if (indent <= 3 && c == '#') {
            val level = countRun(line, indent, '#', line.length)
            val after = indent + level
            if (level <= 6 && (after == line.length || line[after] == ' ' || line[after] == '\t')) {
                var markerEnd = after
                while (markerEnd < line.length && (line[markerEnd] == ' ' || line[markerEnd] == '\t')) markerEnd++
                tokens += MarkdownToken(0, line.length, MarkdownTokenKind.entries[MarkdownTokenKind.HEADING1.ordinal + level - 1])
                tokens += MarkdownToken(0, markerEnd, MarkdownTokenKind.SYNTAX)
                tokenizeInline(line, markerEnd, line.length, tokens, 0)
                return LineState.NORMAL
            }
        }

        // Horizontal rule
        if (indent <= 3 && (c == '-' || c == '*' || c == '_') && isHorizontalRule(line, indent, c)) {
            tokens += MarkdownToken(0, line.length, MarkdownTokenKind.HORIZONTAL_RULE)
            return LineState.NORMAL
        }

        var pos = indent

        // Block quote(s)
        if (c == '>') {
            tokens += MarkdownToken(0, line.length, MarkdownTokenKind.QUOTE)
            while (pos < line.length && line[pos] == '>') {
                val start = pos
                pos++
                if (pos < line.length && line[pos] == ' ') pos++
                tokens += MarkdownToken(start, pos - start, MarkdownTokenKind.SYNTAX)
                while (pos < line.length && line[pos] == ' ') pos++
            }
        }

        // List item and task
        if (pos < line.length) {
            val markerLength = listMarkerLength(line, pos)
            if (markerLength > 0) {
                tokens += MarkdownToken(pos, markerLength, MarkdownTokenKind.LIST_MARKER)
                pos += markerLength

                if (pos + 3 <= line.length && line[pos] == '[' && line[pos + 2] == ']' &&
                    (pos + 3 == line.length || line[pos + 3] == ' ')
                ) {
                    val mark = line[pos + 1]
                    if (mark == ' ') {
                        tokens += MarkdownToken(pos, 3, MarkdownTokenKind.TASK_OPEN)
                        pos += 3
                    } else if (mark == 'x' || mark == 'X') {
                        tokens += MarkdownToken(pos, 3, MarkdownTokenKind.TASK_DONE)
                        pos += 3
                        if (pos < line.length) tokens += MarkdownToken(pos, line.length - pos, MarkdownTokenKind.TASK_DONE_TEXT)
                    }
                }
            }
        }

        tokenizeInline(line, pos, line.length, tokens, 0)
        return LineState.NORMAL
    }

    /** The length of a list marker including the following space, or 0. */
    fun listMarkerLength(line: CharSequence, pos: Int): Int {
        if (pos >= line.length) return 0
        val c = line[pos]
        if (c == '-' || c == '*' || c == '+') {
            return if (pos + 1 < line.length && line[pos + 1] == ' ') 2 else 0
        }

        var i = pos
        while (i < line.length && i - pos < 9 && line[i] in '0'..'9') i++
        if (i > pos && i + 1 < line.length && (line[i] == '.' || line[i] == ')') && line[i + 1] == ' ') {
            return i - pos + 2
        }
        return 0
    }

    private fun tokenizeInline(line: String, start: Int, end: Int, tokens: MutableList<MarkdownToken>, depth: Int) {
        var i = start
        while (i < end) {
            val c = line[i]
            val next = if (i + 1 < end) line[i + 1] else '\u0000'
            val hasNext = i + 1 < end
            when {
                c == '\\' && hasNext && !isAsciiLetterOrDigit(next) -> {
                    tokens += MarkdownToken(i, 1, MarkdownTokenKind.SYNTAX)
                    i += 2
                    continue
                }

                c == '`' -> {
                    val run = countRun(line, i, '`', end)
                    val close = findBacktickClose(line, i + run, end, run)
                    if (close >= 0) {
                        tokens += MarkdownToken(i, run, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(i + run, close - (i + run), MarkdownTokenKind.INLINE_CODE)
                        tokens += MarkdownToken(close, run, MarkdownTokenKind.SYNTAX)
                        i = close + run
                    } else {
                        i += run
                    }
                    continue
                }

                c == '[' && hasNext && next == '[' -> {
                    val close = indexOfIn(line, "]]", i + 2, end)
                    if (close > 0) {
                        val closeAbs = i + 2 + close
                        tokens += MarkdownToken(i, 2, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(i + 2, close, MarkdownTokenKind.WIKI_LINK)
                        tokens += MarkdownToken(closeAbs, 2, MarkdownTokenKind.SYNTAX)
                        i = closeAbs + 2
                        continue
                    }
                }

                c == '!' && hasNext && next == '[' -> {
                    val link = tryLink(line, i + 1, end)
                    if (link != null) {
                        val (textEnd, linkEnd) = link
                        tokens += MarkdownToken(i, linkEnd - i, MarkdownTokenKind.IMAGE)
                        tokens += MarkdownToken(i, 2, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(textEnd, linkEnd - textEnd, MarkdownTokenKind.SYNTAX)
                        i = linkEnd
                        continue
                    }
                }

                c == '[' -> {
                    val link = tryLink(line, i, end)
                    if (link != null) {
                        val (textEnd, linkEnd) = link
                        tokens += MarkdownToken(i, 1, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(i + 1, textEnd - (i + 1), MarkdownTokenKind.LINK_TEXT)
                        tokens += MarkdownToken(textEnd, 2, MarkdownTokenKind.SYNTAX) // "]("
                        tokens += MarkdownToken(textEnd + 2, linkEnd - 1 - (textEnd + 2), MarkdownTokenKind.LINK_URL)
                        tokens += MarkdownToken(linkEnd - 1, 1, MarkdownTokenKind.SYNTAX) // ")"
                        if (depth < MAX_INLINE_DEPTH) tokenizeInline(line, i + 1, textEnd, tokens, depth + 1)
                        i = linkEnd
                        continue
                    }
                }

                c == '*' || c == '_' -> {
                    val run = countRun(line, i, c, end)
                    val emphasis = tryEmphasis(line, i, end, c, run)
                    if (emphasis != null) {
                        val (used, closeAt) = emphasis
                        val contentStart = i + used
                        val kind = if (used == 1) MarkdownTokenKind.EMPHASIS else MarkdownTokenKind.STRONG
                        tokens += MarkdownToken(contentStart, closeAt - contentStart, kind)
                        if (used == 3) tokens += MarkdownToken(contentStart, closeAt - contentStart, MarkdownTokenKind.EMPHASIS)
                        tokens += MarkdownToken(i, used, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(closeAt, used, MarkdownTokenKind.SYNTAX)
                        if (depth < MAX_INLINE_DEPTH) tokenizeInline(line, contentStart, closeAt, tokens, depth + 1)
                        i = closeAt + used
                    } else {
                        i += run
                    }
                    continue
                }

                c == '~' && hasNext && next == '~' -> {
                    val close = indexOfIn(line, "~~", i + 2, end)
                    if (close > 0) {
                        val closeAbs = i + 2 + close
                        tokens += MarkdownToken(i + 2, close, MarkdownTokenKind.STRIKETHROUGH)
                        tokens += MarkdownToken(i, 2, MarkdownTokenKind.SYNTAX)
                        tokens += MarkdownToken(closeAbs, 2, MarkdownTokenKind.SYNTAX)
                        i = closeAbs + 2
                        continue
                    }
                }

                c == '#' && isWordBoundaryBefore(line, i, start) && hasNext && TagName.isAllowedChar(next) && next != '-' -> {
                    var j = i + 1
                    while (j < end && TagName.isAllowedChar(line[j])) j++
                    tokens += MarkdownToken(i, j - i, MarkdownTokenKind.HASHTAG)
                    i = j
                    continue
                }

                c == 'h' && isWordBoundaryBefore(line, i, start) && startsWithUrlScheme(line, i, end) -> {
                    var j = i
                    while (j < end && !line[j].isWhitespace() && line[j] != '<' && line[j] != '>') j++
                    while (j > i && line[j - 1] in ".,;:!?)\"'") j--
                    tokens += MarkdownToken(i, j - i, MarkdownTokenKind.AUTO_LINK)
                    i = j
                    continue
                }
            }
            i++
        }
    }

    private fun isAsciiLetterOrDigit(c: Char) = c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9'

    private fun startsWithUrlScheme(line: String, from: Int, end: Int): Boolean =
        (from + 8 <= end && line.regionMatches(from, "https://", 0, 8, ignoreCase = true)) ||
            (from + 7 <= end && line.regionMatches(from, "http://", 0, 7, ignoreCase = true))

    private fun isWordBoundaryBefore(line: String, i: Int, start: Int): Boolean =
        i == start || i == 0 || line[i - 1].isWhitespace() || line[i - 1] in "([,;"

    /** The index of [needle] in `line[from, end)`, relative to [from]; -1 when it is not there. */
    private fun indexOfIn(line: String, needle: String, from: Int, end: Int): Int {
        var j = from
        while (j + needle.length <= end) {
            if (line.startsWith(needle, j)) return j - from
            j++
        }
        return -1
    }

    /** For a `[` at [open]: where the text ends (`]`) and where the whole link ends (after `)`); null when it is no link. */
    private fun tryLink(line: String, open: Int, end: Int): Pair<Int, Int>? {
        var depth = 0
        var j = open + 1
        while (j < end) {
            val ch = line[j]
            if (ch == '\\') {
                j += 2
                continue
            }
            if (ch == '[') {
                depth++
            } else if (ch == ']') {
                if (depth > 0) {
                    depth--
                    j++
                    continue
                }
                if (j + 1 < end && line[j + 1] == '(') {
                    val close = line.indexOf(')', j + 2)
                    if (close in 0 until end) return j to close + 1
                }
                return null
            }
            j++
        }
        return null
    }

    /** How many delimiter characters are used and where the closing run starts; null when nothing closes it. */
    private fun tryEmphasis(line: String, i: Int, end: Int, c: Char, run: Int): Pair<Int, Int>? {
        val used = minOf(run, 3)
        val contentStart = i + run
        if (contentStart >= end || line[contentStart].isWhitespace()) return null

        // Intra-word underscores are not emphasis (snake_case).
        if (c == '_' && i > 0 && line[i - 1].isLetterOrDigit()) return null

        for (size in used downTo 1) {
            var j = i + size
            while (j < end) {
                if (line[j] == '`') {
                    // Do not close inside a code span.
                    val r = countRun(line, j, '`', end)
                    val close = findBacktickClose(line, j + r, end, r)
                    j = if (close >= 0) close + r else j + r
                    continue
                }

                if (line[j] == c) {
                    val r = countRun(line, j, c, end)
                    if (r >= size && !line[j - 1].isWhitespace() && j > i + size) {
                        val after = j + size
                        if (c == '_' && after < end && line[after].isLetterOrDigit()) {
                            j += r
                            continue
                        }
                        return size to j
                    }
                    j += r
                    continue
                }
                j++
            }
        }
        return null
    }

    private fun findBacktickClose(line: String, from: Int, end: Int, run: Int): Int {
        var j = from
        while (j < end) {
            if (line[j] == '`') {
                val r = countRun(line, j, '`', end)
                if (r == run) return j
                j += r
            } else {
                j++
            }
        }
        return -1
    }

    private fun countRun(line: CharSequence, start: Int, c: Char, end: Int): Int {
        var i = start
        while (i < end && line[i] == c) i++
        return i - start
    }

    private fun isClosingFence(line: String, state: LineState): Boolean {
        val trimmed = line.trimStart(' ')
        if (line.length - trimmed.length > 3) return false
        val run = countRun(trimmed, 0, state.fenceChar, trimmed.length)
        return run >= state.fenceLength && trimmed.substring(run).isBlank()
    }

    private fun isHorizontalRule(line: String, from: Int, c: Char): Boolean {
        var count = 0
        for (k in from until line.length) {
            val ch = line[k]
            if (ch == c) count++ else if (ch != ' ' && ch != '\t') return false
        }
        return count >= 3
    }
}
