package io.github.vlko.wolfmark.core

import java.time.LocalDateTime

/**
 * Fills a template of a tag in for a note started on the phone (M9-05; the desktop's `TemplateFiller`): the
 * template and – only when it asks for them – the older notes of the tag, all from the phone's copy of the notes.
 */
object TemplateFill {
    /**
     * Null when the copy has no such template.
     * @param now when the note is started: its day, and the notes of the tag older than it are "previous"
     */
    fun fill(mirror: NoteMirror, tag: String, name: String, now: LocalDateTime, language: TemplateLanguage): ExpandedTemplate? {
        val template = mirror.template(tag, name) ?: return null
        var context = TemplateContext(now.toLocalDate(), now.toLocalTime(), tag, language)
        val needs = NoteTemplate.needs(template)
        if (needs.isNotEmpty()) {
            val limit = if (TemplateNeed.NUMBER in needs) NoteTemplate.MAX_OLDER_NOTES else 1
            val older = mirror.notes().asSequence()
                .filter { it.path.tag.equals(tag, ignoreCase = true) && it.path.name?.conflictMarker == null }
                .filter { LocalDateTime.of(it.day(), it.time()).isBefore(now) }
                .take(limit).toList()
            if (older.isNotEmpty()) {
                val texts = older.map { mirror.read(it.path) ?: "" }
                context = context.copy(
                    previous = older[0].path.relativePath.removeSuffix(NoteName.EXTENSION),
                    openTasks = texts[0],
                    olderNotes = if (TemplateNeed.NUMBER in needs) texts else emptyList(),
                )
            }
        }
        return NoteTemplate.expand(template, context)
    }
}
