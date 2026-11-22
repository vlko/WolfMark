package io.github.vlko.wolfmark.core

/**
 * A note's text as the editor holds it and as it is written back – the desktop's rules (`NoteEditorViewModel`):
 * line ends are `\n` while editing and what the file had when saved, the file is UTF-8 without a byte order mark.
 */
object NoteContent {
    /** The tag of notes imported from Claude Code; the import rewrites them, so they are not edited by hand. */
    const val CLAUDE_CODE_TAG = "ClaudeCode"

    class Editable(val text: String, val crlf: Boolean)

    /** The file's text (already without a byte order mark) for the editor. */
    fun forEditing(fileText: String): Editable {
        val crlf = fileText.contains("\r\n")
        return Editable(if (crlf) fileText.replace("\r\n", "\n") else fileText, crlf)
    }

    /**
     * The bytes to write. A file cannot be emptied through an upload session, and a note without any text is of no
     * use: an empty text is written as one line end.
     */
    fun toBytes(text: String, crlf: Boolean): ByteArray {
        val content = text.ifEmpty { "\n" }
        return (if (crlf) content.replace("\n", "\r\n") else content).toByteArray(Charsets.UTF_8)
    }

    /** The bytes of a file as text, without a byte order mark and with `\n` line ends – what two versions are compared by. */
    fun normalized(bytes: ByteArray): String {
        val bom = bytes.size >= 3 && bytes[0] == 0xEF.toByte() && bytes[1] == 0xBB.toByte() && bytes[2] == 0xBF.toByte()
        return String(bytes, if (bom) 3 else 0, bytes.size - if (bom) 3 else 0, Charsets.UTF_8).replace("\r\n", "\n")
    }

    /**
     * Notes the phone only shows: imports from Claude Code – by their tag, or `source: claudecode` in the front
     * matter – as on the desktop.
     */
    fun isReadOnly(path: NotePath, fileText: String): Boolean {
        if (path.tag?.let { TagName.key(it) == TagName.key(CLAUDE_CODE_TAG) } == true) return true
        val lines = fileText.replace("\r\n", "\n").split('\n', limit = 13)
        if (lines.firstOrNull()?.trimEnd() != "---") return false
        for (line in lines.drop(1)) {
            val trimmed = line.trim()
            if (trimmed == "---" || trimmed == "...") return false
            val colon = trimmed.indexOf(':')
            if (colon > 0 && trimmed.substring(0, colon).trim().equals("source", ignoreCase = true)) {
                return trimmed.substring(colon + 1).trim().trim('"', '\'').equals("claudecode", ignoreCase = true)
            }
        }
        return false
    }
}
