package io.github.vlko.wolfmark.core

/** Block type of a line, changed from the editor's menu. */
enum class BlockKind { PARAGRAPH, HEADING1, HEADING2, HEADING3, QUOTE, BULLET, NUMBERED, TASK }

/** What the editor's menu on a selection can do to it. */
enum class FormatCommand { BOLD, ITALIC, STRIKETHROUGH, CODE, LINK, HEADING1, HEADING2, HEADING3, BULLET, TASK, QUOTE }

/**
 * A replacement of [length] characters at [start] with [insert], followed by a new selection.
 */
data class TextEdit(val start: Int, val length: Int, val insert: String, val selectionStart: Int, val selectionLength: Int) {
    fun applyTo(text: String): String = text.substring(0, start) + insert + text.substring(start + length)
}

/**
 * The desktop's `MarkdownEditing`, function for function: the editor's formatting commands as pure text
 * operations. Offsets assume `\n` line breaks. Both are checked against `testdata/markdown-editing.json` – a change
 * here is a change there and in the vectors.
 */
object MarkdownEditing {
    const val INDENT_UNIT = "  "

    /**
     * A command of the menu on the selection: marks around it (or off again), or the kind of block of every line
     * it touches (or back to plain paragraphs when they all are that kind already).
     */
    fun apply(command: FormatCommand, text: String, selStart: Int, selLength: Int): TextEdit = when (command) {
        FormatCommand.BOLD -> toggleWrap(text, selStart, selLength, "**")
        FormatCommand.ITALIC -> toggleWrap(text, selStart, selLength, "*")
        FormatCommand.STRIKETHROUGH -> toggleWrap(text, selStart, selLength, "~~")
        FormatCommand.CODE -> toggleCode(text, selStart, selLength)
        FormatCommand.LINK -> insertLink(text, selStart, selLength)
        FormatCommand.HEADING1 -> toggleBlock(text, selStart, selLength, BlockKind.HEADING1)
        FormatCommand.HEADING2 -> toggleBlock(text, selStart, selLength, BlockKind.HEADING2)
        FormatCommand.HEADING3 -> toggleBlock(text, selStart, selLength, BlockKind.HEADING3)
        FormatCommand.BULLET -> toggleBlock(text, selStart, selLength, BlockKind.BULLET)
        FormatCommand.TASK -> toggleBlock(text, selStart, selLength, BlockKind.TASK)
        FormatCommand.QUOTE -> toggleBlock(text, selStart, selLength, BlockKind.QUOTE)
    }

    /** Bold / italic / strikethrough: wrap the selection in [marker], or unwrap it. */
    fun toggleWrap(text: String, selStart: Int, selLength: Int, marker: String): TextEdit {
        val m = marker.length
        val selected = text.substring(selStart, selStart + selLength)

        // Selection includes the markers: **x** → x
        if (selLength >= 2 * m && selected.startsWith(marker) && selected.endsWith(marker)) {
            val inner = selected.substring(m, selected.length - m)
            return TextEdit(selStart, selLength, inner, selStart, inner.length)
        }

        // Markers right outside the selection: **[x]** → x
        if (selStart >= m && selStart + selLength + m <= text.length &&
            text.startsWith(marker, selStart - m) && text.startsWith(marker, selStart + selLength) &&
            !(marker == "*" && isDoubled(text, selStart - m, selStart + selLength, '*'))
        ) {
            return TextEdit(selStart - m, selLength + 2 * m, selected, selStart - m, selLength)
        }

        if (selLength == 0) {
            // Empty selection: wrap the word under the caret, or insert a marker pair.
            val (ws, we) = wordAt(text, selStart)
            if (we > ws) {
                val word = text.substring(ws, we)
                return TextEdit(ws, we - ws, marker + word + marker, selStart + m, 0)
            }
            return TextEdit(selStart, 0, marker + marker, selStart + m, 0)
        }

        return TextEdit(selStart, selLength, marker + selected + marker, selStart + m, selLength)
    }

    /** `[selection](url)` with the url part selected. */
    fun insertLink(text: String, selStart: Int, selLength: Int): TextEdit {
        val label = text.substring(selStart, selStart + selLength)
        val url = "https://"
        if (label.startsWith("http://", ignoreCase = true) || label.startsWith("https://", ignoreCase = true)) {
            return TextEdit(selStart, selLength, "[]($label)", selStart + 1, 0)
        }
        val insert = "[$label]($url)"
        return TextEdit(selStart, selLength, insert, selStart + label.length + 3, url.length)
    }

    /** None → "- [ ] ", list item → task, open task → done → open. */
    fun toggleTask(text: String, caret: Int): TextEdit {
        val (lineStart, lineEnd) = lineAt(text, caret)
        val line = text.substring(lineStart, lineEnd)
        val indent = countIndent(line)
        val markerLength = MarkdownLineLexer.listMarkerLength(line, indent)

        if (markerLength > 0) {
            val afterMarker = lineStart + indent + markerLength
            val rest = text.substring(afterMarker, lineEnd)
            if (rest.startsWith("[ ]")) return TextEdit(afterMarker + 1, 1, "x", caret, 0)
            if (rest.startsWith("[x]") || rest.startsWith("[X]")) return TextEdit(afterMarker + 1, 1, " ", caret, 0)
            return TextEdit(afterMarker, 0, "[ ] ", caret + 4, 0)
        }

        return TextEdit(lineStart + indent, 0, "- [ ] ", caret + 6, 0)
    }

    /** Enter inside a list item continues the list; Enter on an empty item ends it. Null: a plain line break. */
    fun continueList(text: String, caret: Int): TextEdit? {
        val (lineStart, lineEnd) = lineAt(text, caret)
        val line = text.substring(lineStart, lineEnd)
        val indent = countIndent(line)
        var markerLength = MarkdownLineLexer.listMarkerLength(line, indent)
        val isQuote = markerLength == 0 && indent < line.length && line[indent] == '>'

        if (markerLength == 0 && !isQuote) return null
        if (caret < lineStart + indent + maxOf(markerLength, 1)) return null // caret inside the marker – plain Enter

        var marker: String
        if (isQuote) {
            marker = "> "
            markerLength = if (line.startsWith("> ", indent)) 2 else 1
        } else {
            val raw = line.substring(indent, indent + markerLength)
            marker = raw
            if (raw[0] in '0'..'9') {
                val digits = raw.trimEnd(' ', '.', ')')
                marker = (digits.toInt() + 1).toString() + raw.substring(digits.length)
            }
        }

        val contentStart = lineStart + indent + markerLength
        val content = text.substring(contentStart, lineEnd)
        val isTask = content.startsWith("[ ] ") || content.startsWith("[x] ") || content.startsWith("[X] ") ||
            content == "[ ]" || content == "[x]" || content == "[X]"
        val body = if (isTask) content.substring(minOf(4, content.length)) else content

        if (body.isBlank() && caret == lineEnd) {
            // Empty item: remove the marker and end the list.
            return TextEdit(lineStart, lineEnd - lineStart, "", lineStart, 0)
        }

        val insert = "\n" + " ".repeat(indent) + marker + if (isTask) "[ ] " else ""
        return TextEdit(caret, 0, insert, caret + insert.length, 0)
    }

    /** Indents or outdents all selected lines when any of them is a list line; null otherwise. */
    fun indent(text: String, selStart: Int, selLength: Int, outdent: Boolean): TextEdit? {
        val blockStart = lineAt(text, selStart).first
        val blockEnd = lineAt(text, selStart + selLength).second
        val block = text.substring(blockStart, blockEnd)
        val lines = block.split('\n').toMutableList()

        if (lines.none { MarkdownLineLexer.listMarkerLength(it, countIndent(it)) > 0 }) return null

        var firstDelta = 0
        var totalDelta = 0
        for (i in lines.indices) {
            val before = lines[i].length
            if (outdent) {
                lines[i] = lines[i].substring(minOf(INDENT_UNIT.length, countIndent(lines[i])))
            } else if (lines[i].isNotEmpty()) {
                lines[i] = INDENT_UNIT + lines[i]
            }
            val delta = lines[i].length - before
            if (i == 0) firstDelta = delta
            totalDelta += delta
        }

        val newBlock = lines.joinToString("\n")
        val newSelStart = maxOf(blockStart, selStart + firstDelta)
        val newSelLength = maxOf(0, selLength + totalDelta - firstDelta)
        return TextEdit(blockStart, block.length, newBlock, newSelStart, if (selLength == 0) 0 else newSelLength)
    }

    /** Current block type of the line containing [caret]. */
    fun getBlock(text: String, caret: Int): BlockKind {
        val (lineStart, lineEnd) = lineAt(text, caret)
        return parsePrefix(text.substring(lineStart, lineEnd)).kind
    }

    /** Replaces the line's block prefix (heading, quote, list, task) with the one of [kind]. */
    fun setBlock(text: String, caret: Int, kind: BlockKind): TextEdit {
        val (lineStart, lineEnd) = lineAt(text, caret)
        val prefix = parsePrefix(text.substring(lineStart, lineEnd))

        // Lists keep their indentation; headings, quotes and paragraphs start at the margin.
        val keepIndent = kind == BlockKind.BULLET || kind == BlockKind.NUMBERED || kind == BlockKind.TASK
        val newPrefix = (if (keepIndent) " ".repeat(prefix.indent) else "") + when (kind) {
            BlockKind.HEADING1 -> "# "
            BlockKind.HEADING2 -> "## "
            BlockKind.HEADING3 -> "### "
            BlockKind.QUOTE -> "> "
            BlockKind.BULLET -> "- "
            BlockKind.NUMBERED -> "1. "
            BlockKind.TASK -> "- [ ] "
            BlockKind.PARAGRAPH -> ""
        }

        val newCaret = maxOf(lineStart + newPrefix.length, caret - prefix.length + newPrefix.length)
        return TextEdit(lineStart, prefix.length, newPrefix, newCaret, 0)
    }

    /**
     * Quote, lists, task, heading and paragraph on every selected line. When all of them already are [kind] they go
     * back to paragraphs, otherwise they all become [kind] (lines that already are keep their prefix – a done task
     * stays done). Blank lines between are left alone, a numbered list counts 1, 2, 3 per indentation level. Within
     * one line it is [setBlock].
     */
    fun toggleBlock(text: String, selStart: Int, selLength: Int, kind: BlockKind): TextEdit {
        val (blockStart, blockEnd) = selectedLines(text, selStart, selLength)
        if (blockEnd == lineAt(text, selStart).second) {
            val single = if (getBlock(text, selStart) == kind && kind != BlockKind.PARAGRAPH) BlockKind.PARAGRAPH else kind
            return setBlock(text, selStart, single)
        }

        val lines = text.substring(blockStart, blockEnd).split('\n')
        val prefixes = lines.map(::parsePrefix)
        val content = lines.indices.filter { lines[it].isNotBlank() }
        val target = if (content.isNotEmpty() && content.all { prefixes[it].kind == kind }) BlockKind.PARAGRAPH else kind

        val numbers = ArrayList<IntArray>() // indent, next number
        val sb = StringBuilder(blockEnd - blockStart + lines.size * 6)
        for (i in lines.indices) {
            if (i > 0) sb.append('\n')
            val line = lines[i]
            val prefix = prefixes[i]
            if (line.isBlank()) {
                sb.append(line)
                continue
            }

            if (target == BlockKind.NUMBERED) {
                while (numbers.isNotEmpty() && numbers.last()[0] > prefix.indent) numbers.removeAt(numbers.lastIndex)
                if (numbers.isEmpty() || numbers.last()[0] < prefix.indent) numbers += intArrayOf(prefix.indent, 1)
                val n = numbers.last()[1]
                numbers.last()[1] = n + 1
                sb.append(" ".repeat(prefix.indent)).append(n).append(". ").append(line, prefix.length, line.length)
                continue
            }

            if (prefix.kind == target && target != BlockKind.PARAGRAPH) {
                sb.append(line)
                continue
            }

            sb.append(setBlock(line, 0, target).applyTo(line))
        }

        val replaced = sb.toString()
        return TextEdit(blockStart, blockEnd - blockStart, replaced, blockStart, replaced.length)
    }

    /**
     * Code: inline `` `code` `` within one line; over more lines a fenced block around the selected lines. Fences
     * right around the lines – or selected as their first and last line – are removed instead.
     */
    fun toggleCode(text: String, selStart: Int, selLength: Int): TextEdit {
        if (!spansLines(text, selStart, selLength)) return toggleWrap(text, selStart, selLength, "`")

        val (start, end) = selectedLines(text, selStart, selLength)
        val firstEnd = lineAt(text, start).second
        val lastStart = lineAt(text, end).first
        if (isFence(text.substring(start, firstEnd), opening = true) && isFence(text.substring(lastStart, end), opening = false)) {
            val inner = text.substring(firstEnd + 1, maxOf(firstEnd + 1, lastStart - 1))
            return TextEdit(start, end - start, inner, start, inner.length)
        }

        if (start > 0 && end < text.length) {
            val (aboveStart, aboveEnd) = lineAt(text, start - 1)
            val (belowStart, belowEnd) = lineAt(text, end + 1)
            if (isFence(text.substring(aboveStart, aboveEnd), opening = true) && isFence(text.substring(belowStart, belowEnd), opening = false)) {
                val lines = text.substring(start, end)
                return TextEdit(aboveStart, belowEnd - aboveStart, lines, aboveStart, lines.length)
            }
        }

        val block = text.substring(start, end)
        return TextEdit(start, end - start, "```\n$block\n```", start + 4, block.length)
    }

    /** A code fence line: ` ```lang ` opening, a bare ` ``` ` closing (or `~~~`). */
    private fun isFence(line: String, opening: Boolean): Boolean {
        val t = line.trim()
        if (t.length < 3 || (t[0] != '`' && t[0] != '~')) return false
        var run = 0
        while (run < t.length && t[run] == t[0]) run++
        return run >= 3 && (opening || run == t.length)
    }

    /** The selection covers more than one line (then line commands work on all of them). */
    fun spansLines(text: String, selStart: Int, selLength: Int): Boolean =
        selectedLines(text, selStart, selLength).second != lineAt(text, selStart).second

    /** From the start of the selection's first line to the end of its last one. */
    private fun selectedLines(text: String, selStart: Int, selLength: Int): Pair<Int, Int> {
        val (start, firstEnd) = lineAt(text, selStart)
        var selEnd = minOf(selStart + selLength, text.length)
        // Lines selected whole end at the start of the next line – that line is not part of it.
        if (selLength > 0 && selEnd > firstEnd && text[selEnd - 1] == '\n') selEnd--
        return start to lineAt(text, selEnd).second
    }

    /** Heading of [level] 1–3, or back to a paragraph if the line already is that level. */
    fun toggleHeading(text: String, caret: Int, level: Int): TextEdit {
        require(level in 1..3) { "Heading level 1 to 3." }
        val kind = BlockKind.entries[BlockKind.HEADING1.ordinal + level - 1]
        return setBlock(text, caret, if (getBlock(text, caret) == kind) BlockKind.PARAGRAPH else kind)
    }

    private class Prefix(val kind: BlockKind, val indent: Int, val length: Int)

    private fun parsePrefix(line: String): Prefix {
        val indent = countIndent(line)
        var i = indent

        var hashes = 0
        while (i + hashes < line.length && line[i + hashes] == '#') hashes++
        if (hashes in 1..6 && (i + hashes == line.length || line[i + hashes] == ' ')) {
            var end = i + hashes
            while (end < line.length && line[end] == ' ') end++
            val kind = when (hashes) {
                1 -> BlockKind.HEADING1
                2 -> BlockKind.HEADING2
                else -> BlockKind.HEADING3
            }
            return Prefix(kind, indent, end)
        }

        if (i < line.length && line[i] == '>') {
            while (i < line.length && (line[i] == '>' || line[i] == ' ')) i++
            return Prefix(BlockKind.QUOTE, indent, i)
        }

        val marker = MarkdownLineLexer.listMarkerLength(line, i)
        if (marker > 0) {
            val numbered = line[i] in '0'..'9'
            i += marker
            if (i + 3 <= line.length && line[i] == '[' && line[i + 2] == ']' && (line[i + 1] == ' ' || line[i + 1] == 'x' || line[i + 1] == 'X')) {
                i += 3
                if (i < line.length && line[i] == ' ') i++
                return Prefix(BlockKind.TASK, indent, i)
            }
            return Prefix(if (numbered) BlockKind.NUMBERED else BlockKind.BULLET, indent, i)
        }

        return Prefix(BlockKind.PARAGRAPH, indent, 0)
    }

    /** Start and end (without the line break) of the line containing [offset]. */
    fun lineAt(text: String, offset: Int): Pair<Int, Int> {
        val at = offset.coerceIn(0, text.length)
        val start = if (at == 0) 0 else text.lastIndexOf('\n', at - 1) + 1
        val end = text.indexOf('\n', at)
        return start to if (end < 0) text.length else end
    }

    private fun wordAt(text: String, offset: Int): Pair<Int, Int> {
        var s = offset
        while (s > 0 && text[s - 1].isLetterOrDigit()) s--
        var e = offset
        while (e < text.length && text[e].isLetterOrDigit()) e++
        return s to e
    }

    private fun isDoubled(text: String, before: Int, after: Int, c: Char): Boolean =
        (before > 0 && text[before - 1] == c) || (after + 1 < text.length && text[after + 1] == c)

    private fun countIndent(line: CharSequence): Int {
        var i = 0
        while (i < line.length && line[i] == ' ') i++
        return i
    }
}
