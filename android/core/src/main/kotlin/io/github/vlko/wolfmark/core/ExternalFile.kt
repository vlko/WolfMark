package io.github.vlko.wolfmark.core

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction

/** A file handed over by another app: is it Markdown, and what is its text. */
object ExternalFile {
    /** More than this is not a note anybody reads on a phone. */
    const val MAX_BYTES = 4 * 1024 * 1024

    private val MARKDOWN_TYPES = setOf("text/markdown", "text/x-markdown")

    /**
     * Markdown by its name (`.md`, `.markdown`) or, when the name says nothing, by its type. A name with another
     * extension is not Markdown whatever type is claimed for it.
     */
    fun isMarkdown(displayName: String?, mime: String?): Boolean {
        val name = displayName?.substringAfterLast('/')?.substringAfterLast('\\')?.trim().orEmpty()
        if (name.endsWith(".md", ignoreCase = true) || name.endsWith(".markdown", ignoreCase = true)) return true
        val type = mime?.substringBefore(';')?.trim()?.lowercase()
        return type in MARKDOWN_TYPES && '.' !in name
    }

    /** At most [limit] bytes of the stream, or null when it holds more. */
    fun read(input: InputStream, limit: Int = MAX_BYTES): ByteArray? {
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(64 * 1024)
        while (true) {
            val n = input.read(buffer)
            if (n < 0) break
            if (out.size() + n > limit) return null
            out.write(buffer, 0, n)
        }
        return out.toByteArray()
    }

    /** The bytes as UTF-8 text without a byte order mark; null when they are not text (a binary file, another encoding). */
    fun decode(bytes: ByteArray): String? {
        val bom = bytes.size >= 3 && bytes[0] == 0xEF.toByte() && bytes[1] == 0xBB.toByte() && bytes[2] == 0xBF.toByte()
        val offset = if (bom) 3 else 0
        val text = try {
            Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT)
                .decode(ByteBuffer.wrap(bytes, offset, bytes.size - offset)).toString()
        } catch (_: CharacterCodingException) {
            return null
        }
        return if (text.indexOf('\u0000') >= 0) null else text
    }

    private val PICTURE = Regex("""!\[([^\]]*)]\(([^)\s]+)[^)]*\)""")

    /**
     * The text to show, with every picture replaced by its description. A file from outside the notes says where
     * its pictures are, and nothing it names is opened: not a file of the phone, not an address on the web.
     */
    fun withoutPictures(markdown: String): String = PICTURE.replace(markdown) { match ->
        val label = match.groupValues[1].ifBlank { match.groupValues[2].substringAfterLast('/') }.replace("`", "").trim()
        "`[$label]`"
    }
}
