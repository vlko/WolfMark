package io.github.vlko.wolfmark.core

import java.io.IOException
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter

/**
 * What the phone can do about a conflict copy – a note OneDrive on a computer named after that computer when the
 * note was changed in two places at once (ADR 0018). Each way is taken only on the user's word, only for a conflict
 * copy, only with a connection, and only while the files are the versions the phone shows; no file is ever
 * written over by another one, and nothing is deleted:
 *  - [trash] moves the copy to the notes' trash `.wolfmark/trash` under the name the desktop gives a trashed note
 *    (`praca_1403-PC.20261214-190000.md`, ADR 0016) – Settings → Trash on the desktop lists it and puts it back;
 *  - [useCopy] makes the copy's text the note's (an edit like any other, over the version shown) and then trashes
 *    the copy;
 *  - [mergeDraft] leaves a draft of the note with both versions marked, to be put right in the editor;
 *  - [keepAsNote] gives the copy an ordinary note's name, so the two stay as two notes.
 */
class ConflictCopies(
    private val mirror: NoteMirror,
    private val store: EditStore,
    private val graph: () -> GraphClient?,
    private val vault: () -> String,
    private val now: () -> Long = System::currentTimeMillis,
) {
    sealed interface Result {
        /** The copy is in the trash, at this path in OneDrive. */
        class Moved(val trashPath: String) : Result

        /** The copy is an ordinary note now, at this path among the notes. */
        class Kept(val path: String) : Result

        /** OneDrive cannot be reached now; nothing was changed. */
        data object Offline : Result

        /** Not a conflict copy the phone has, or one with an edit waiting. */
        data object NotPossible : Result

        /** The note has an edit of its own waiting on the phone – a draft, a change not sent yet, a conflict. */
        data object Waiting : Result

        /** It is no longer the version shown – changed or removed elsewhere. Nothing was moved. */
        data object Changed : Result

        class Failed(val message: String) : Result
    }

    fun trash(note: NotePath): Result {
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
            if (current == null || current.deleted) return Result.Changed
            if (current.contentTag == null || current.contentTag != version.contentTag) {
                // OneDrive's list of changes does not always give a version tag: then the text itself is compared.
                val theirs = client.downloadItem(version.itemId)?.let(NoteContent::normalized)
                if (theirs == null || theirs != mirror.read(note)?.replace("\r\n", "\n")) return Result.Changed
            }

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

    /**
     * The copy's text becomes the note's, and the copy goes to the trash. The note is written like any edit – over
     * the version the phone shows; when it changed elsewhere meanwhile nothing is written and nothing is moved.
     */
    fun useCopy(copy: NotePath, original: NotePath, delivery: EditDelivery): Result {
        if (copy.name?.takeIf { copy.isStandard }?.isConflictCopy != true) return Result.NotPossible
        val copyVersion = mirror.version(copy) ?: return Result.NotPossible
        val noteVersion = mirror.version(original) ?: return Result.NotPossible
        if (store.find(copyVersion.itemId) != null) return Result.NotPossible
        store.find(noteVersion.itemId)?.let { waiting ->
            // A merge by hand left unfinished is given up by this choice: the copy's version is taken whole.
            if (!isUnfinishedMerge(waiting)) return Result.Waiting
            store.remove(waiting)
        }
        val copyText = mirror.read(copy)?.let { NoteContent.forEditing(it).text } ?: return Result.NotPossible
        val note = mirror.read(original)?.let(NoteContent::forEditing) ?: return Result.NotPossible
        try {
            graph() ?: return Result.Offline
        } catch (_: IOException) {
            return Result.Offline
        }
        if (copyText != note.text) {
            val edit = store.put(original.relativePath, noteVersion.itemId, noteVersion.contentTag, copyText, note.crlf, EditState.READY, now())
            when (delivery.deliver(edit)) {
                EditDelivery.Outcome.SAVED -> Unit
                EditDelivery.Outcome.CONFLICT -> {
                    // The note is not what was shown any more: this is not the moment to replace it.
                    store.find(noteVersion.itemId)?.let(store::remove)
                    return Result.Changed
                }
                EditDelivery.Outcome.RETRY_LATER -> {
                    store.find(noteVersion.itemId)?.let(store::remove)
                    return delivery.lastError?.let { Result.Failed(it) } ?: Result.Offline
                }
            }
        }
        return trash(copy)
    }

    /**
     * Leaves a draft of the note that holds both versions, the differences marked (`<<<<<<<` … `>>>>>>>`), for the
     * editor. Nothing is sent: a text with the marks in it never is. The copy stays where it is.
     * A merge left unfinished – a draft with the marks still in it – is gone on with as it is.
     * @return false when there is nothing to merge or the note has another edit waiting
     */
    fun mergeDraft(copy: NotePath, original: NotePath, noteLabel: String, copyLabel: String): Boolean {
        if (copy.name?.takeIf { copy.isStandard }?.isConflictCopy != true) return false
        val noteVersion = mirror.version(original) ?: return false
        store.find(noteVersion.itemId)?.let { return isUnfinishedMerge(it) }
        val copyText = mirror.read(copy)?.let { NoteContent.forEditing(it).text } ?: return false
        val note = mirror.read(original)?.let(NoteContent::forEditing) ?: return false
        if (copyText == note.text) return false
        store.put(original.relativePath, noteVersion.itemId, noteVersion.contentTag, LineDiff.merged(note.text, copyText, noteLabel, copyLabel), note.crlf, EditState.DRAFT, now())
        return true
    }

    /**
     * The copy becomes a note of its own: its name loses the computer's mark and gets what tells two notes of one
     * moment apart (`praca_0927-DESKTOP.md` → `praca_092700.md`, then `-2`, …), as the desktop names them. A rename
     * in place; a taken name is never taken over.
     */
    fun keepAsNote(copy: NotePath): Result {
        val name = copy.name?.takeIf { copy.isStandard && it.isConflictCopy } ?: return Result.NotPossible
        val version = mirror.version(copy) ?: return Result.NotPossible
        val client = try {
            graph()
        } catch (_: IOException) {
            null
        } ?: return Result.Offline

        val directory = copy.relativePath.substringBeforeLast('/')
        val folder = "${vault().trim('/')}/$directory"
        return try {
            val seconds = ((now() / 1000) % 60).toInt()
            var candidate = name.copy(conflictMarker = null)
            repeat(MAX_NAMES) {
                // Graph does not say what a rename onto a taken name does: the name is looked at first.
                if (client.itemAt("$folder/${candidate.fileName}") == null) {
                    val renamed = client.rename(version.itemId, candidate.fileName)
                    if (renamed != null) {
                        val path = "$directory/${renamed.name}"
                        mirror.renamed(version.itemId, path)
                        store.find(version.itemId)?.let { store.moved(it, path) }
                        return Result.Kept(path)
                    }
                    if (client.item(version.itemId) == null) return Result.Changed
                }
                candidate = candidate.nextCollisionCandidate(seconds)
            }
            Result.Failed("No free note name.")
        } catch (e: IOException) {
            Result.Failed(e.message ?: e.javaClass.simpleName)
        }
    }

    private fun isUnfinishedMerge(edit: PendingEdit): Boolean = edit.state == EditState.DRAFT && LineDiff.hasMarkers(edit.text)

    companion object {
        /** The notes' trash, relative to the notes folder – the desktop's `NoteTrash`. */
        const val TRASH = ".wolfmark/trash"
        private const val MAX_NAMES = 50
        private val STAMP = DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")
    }
}
