package io.github.vlko.wolfmark.core

import java.time.LocalDateTime

/**
 * Where a note written on the phone will be: today's folder, under a name nothing known has yet. This only keeps
 * two notes on the phone apart – whether the name is free in OneDrive is found out when the note is sent
 * (`EditDelivery`, `conflictBehavior=fail`).
 */
object NewNote {
    /** `tag_HHmm.md` of [now]; a second note of the same minute gets the seconds and then a number, as on the desktop. */
    fun path(now: LocalDateTime, tag: String?, taken: Set<String>): NotePath {
        val directory = NotePath.directory(now.toLocalDate())
        var name = NoteName.create(tag, now.hour, now.minute)
        while ("$directory/${name.fileName}".lowercase() in taken) name = name.nextCollisionCandidate(now.second)
        return NotePath.parse("$directory/${name.fileName}")!!
    }

    /**
     * A copy of a file from outside the notes: under the file's own name when [ExternalName] finds one in
     * [displayName] (`Report.md`, then `Report-2.md`, …), otherwise by the time and without a tag.
     */
    fun copyPath(now: LocalDateTime, displayName: String?, taken: Set<String>): NotePath {
        val file = ExternalName.clean(displayName) ?: return path(now, null, taken)
        val directory = NotePath.directory(now.toLocalDate())
        val stem = file.removeSuffix(NoteName.EXTENSION)
        val free = (sequenceOf(file) + generateSequence(2) { it + 1 }.map { "$stem-$it${NoteName.EXTENSION}" })
            .first { "$directory/$it".lowercase() !in taken }
        return NotePath.parse("$directory/$free") ?: path(now, null, taken)
    }
}
