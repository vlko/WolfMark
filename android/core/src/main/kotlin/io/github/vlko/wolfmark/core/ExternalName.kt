package io.github.vlko.wolfmark.core

import java.text.Normalizer

/**
 * The name a copy of a file from outside the notes gets among them (ADR 0021): the file's own name, cleaned. The
 * name comes from another app or from whoever sent the file, so nothing in it is trusted – it must not leave the
 * day's folder, hide what it is, be a name Windows or OneDrive refuse, or read as a note's own name (a file called
 * `2024.md` would become a note written at 20:24). The desktop's `ExternalName` is the same rule; both are checked
 * against `testdata/external-names.json`.
 */
object ExternalName {
    /** The longest name kept, in characters (code points), without the extension. */
    const val MAX_STEM = 100

    private const val FORBIDDEN = "\\/:*?\"<>|"
    private val EXTENSIONS = listOf(".markdown", ".md")
    private val RESERVED = setOf("CON", "PRN", "AUX", "NUL") +
        (1..9).map { "COM$it" } + (1..9).map { "LPT$it" }

    /** The file name of the copy, ending in `.md`; null when nothing usable is left – the copy is then named by the time. */
    fun clean(displayName: String?): String? {
        if (displayName == null) return null
        // Only the last segment: no folders, no way up.
        val last = displayName.substring(displayName.lastIndexOfAny(charArrayOf('/', '\\')) + 1)

        val kept = StringBuilder(last.length)
        var i = 0
        while (i < last.length) {
            val cp = last.codePointAt(i)
            i += Character.charCount(cp)
            when {
                // Tab and line ends separate words; every other control character just goes.
                cp in 0x09..0x0D -> space(kept)
                else -> when (Character.getType(cp).toByte()) {
                    Character.SPACE_SEPARATOR, Character.LINE_SEPARATOR, Character.PARAGRAPH_SEPARATOR -> space(kept)
                    // Invisible characters, among them the ones that turn the direction of the text around.
                    Character.CONTROL, Character.FORMAT, Character.SURROGATE -> Unit
                    else -> if (cp > 0x7F || FORBIDDEN.indexOf(cp.toChar()) < 0) kept.appendCodePoint(cp)
                }
            }
        }

        var stem = Normalizer.normalize(kept, Normalizer.Form.NFC)
        // The extension first: ".md" is a file without a name, not a file called "md".
        while (true) {
            stem = stem.trimEnd(' ', '.')
            val extension = EXTENSIONS.firstOrNull { stem.endsWith(it, ignoreCase = true) } ?: break
            stem = stem.dropLast(extension.length)
        }
        stem = stem.trimStart(' ', '.', '~')
        if (stem.codePointCount(0, stem.length) > MAX_STEM) {
            stem = stem.substring(0, stem.offsetByCodePoints(0, MAX_STEM)).trimEnd(' ', '.')
        }

        if (stem.isEmpty()) return null
        if (stem.substringBefore('.').trimEnd(' ').uppercase() in RESERVED) return null
        if (stem.startsWith("_vti_", ignoreCase = true)) return null
        val name = stem + NoteName.EXTENSION
        // A name of the notes' own grammar would give the copy a time, and maybe a tag, it never had.
        return if (NoteName.parse(name) != null) null else name
    }

    private fun space(to: StringBuilder) {
        if (to.isNotEmpty() && to[to.length - 1] != ' ') to.append(' ')
    }
}
