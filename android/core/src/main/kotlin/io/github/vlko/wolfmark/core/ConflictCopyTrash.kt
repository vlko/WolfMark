package io.github.vlko.wolfmark.core

import java.io.IOException
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter

/**
 * Moves a conflict copy to the notes' trash – the one thing the phone removes, and it does not delete it: the file
 * goes to `.wolfmark/trash` in the notes folder under the name the desktop gives a trashed note
 * (`praca_1403-PC.20261214-190000.md`, ADR 0016), and the desktop's Settings → Trash lists it and puts it back.
 *
 * Only a conflict copy – a note OneDrive named after a computer – can be moved, only on the user's word, only with
 * a connection, and only while it is the version the phone shows: a copy changed elsewhere since is left alone.
 * A file is never written over: a taken name in the trash gets a number.
 */
class ConflictCopyTrash(
    private val mirror: NoteMirror,
    private val store: EditStore,
    private val graph: () -> GraphClient?,
    private val vault: () -> String,
    private val now: () -> Long = System::currentTimeMillis,
) {
    sealed interface Result {
        /** The copy is in the trash, at this path in OneDrive. */
        class Moved(val trashPath: String) : Result

        /** OneDrive cannot be reached now; nothing was changed. */
        data object Offline : Result

        /** Not a conflict copy the phone has, or one with an edit waiting. */
        data object NotPossible : Result

        /** It is no longer the version shown – changed or removed elsewhere. Nothing was moved. */
        data object Changed : Result

        class Failed(val message: String) : Result
    }

    fun move(note: NotePath): Result {
        val name = note.name?.takeIf { note.isStandard && it.isConflictCopy } ?: return Result.NotPossible
        val version = mirror.version(note) ?: return Result.NotPossible
        if (store.find(version.itemId) != null) return Result.NotPossible

        val client = try {
            graph()
        } catch (_: IOException) {
            null
        } ?: return Result.Offline

        return try {
            val current = client.item(version.itemId)
            if (current == null || current.deleted || current.contentTag != version.contentTag) return Result.Changed

            val directory = note.relativePath.substringBeforeLast('/')
            val trash = "${vault().trim('/')}/$TRASH/$directory"
            client.createFolders(trash)
            val folder = client.itemAt(trash) ?: return Result.Failed("The trash folder could not be created.")
            val stamp = STAMP.format(Instant.ofEpochMilli(now()).atZone(ZoneOffset.UTC))
            val stem = name.fileName.removeSuffix(NoteName.EXTENSION)
            for (n in 1..MAX_NAMES) {
                val trashed = "$stem.$stamp${if (n == 1) "" else "-$n"}${NoteName.EXTENSION}"
                // A move onto a taken name must not replace it: the name is looked at first, and refused by OneDrive too.
                if (client.itemAt("$trash/$trashed") != null) continue
                val moved = client.move(version.itemId, folder.id, trashed) ?: continue
                mirror.removed(version.itemId)
                return Result.Moved("$trash/${moved.name}")
            }
            Result.Failed("No free name in the trash.")
        } catch (e: IOException) {
            Result.Failed(e.message ?: e.javaClass.simpleName)
        }
    }

    companion object {
        /** The notes' trash, relative to the notes folder – the desktop's `NoteTrash`. */
        const val TRASH = ".wolfmark/trash"
        private const val MAX_NAMES = 50
        private val STAMP = DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")
    }
}
