package io.github.vlko.wolfmark.core

import java.io.IOException

/**
 * Writes an edit made on the phone to OneDrive (ADR 0018) – only over the version it started from. When the note
 * changed elsewhere in the meantime nothing is written: the edit becomes a conflict with both texts at hand, and the
 * user picks one of [keepMine], [takeTheirs] and [keepBoth]. Notes are never deleted or renamed from the phone.
 */
class EditDelivery(
    private val store: EditStore,
    private val mirror: NoteMirror,
    private val graph: () -> GraphClient?,
    private val vault: () -> String,
    private val now: () -> Long = System::currentTimeMillis,
) {
    enum class Outcome {
        /** OneDrive has the edit (or already had the very same text); it is no longer pending. */
        SAVED,

        /** The note changed elsewhere; the edit waits for a decision. */
        CONFLICT,

        /** No connection, nobody signed in or the service failed: the edit stays as it is. */
        RETRY_LATER,
    }

    /** Why the last attempt ended in [Outcome.RETRY_LATER]; null after one that did not. */
    @Volatile
    var lastError: String? = null
        private set

    /**
     * Sends a finished edit. A draft or a conflict is not sent – they wait for the user.
     *
     * The app (right after "done") and the background worker may both come with the same edit: one at a time, and
     * each looks at what the store holds now – whoever comes second finds the edit gone and has nothing to do.
     */
    fun deliver(edit: PendingEdit): Outcome = synchronized(lock) {
        val current = store.find(edit.itemId) ?: return Outcome.SAVED
        if (current.state != EditState.READY) return if (current.state == EditState.CONFLICT) Outcome.CONFLICT else Outcome.RETRY_LATER
        if (current.isNew) {
            // A note written on the phone: a new file. One without any text never becomes a file (as on the desktop).
            if (current.text.isBlank()) {
                store.remove(current)
                return Outcome.SAVED
            }
            return attempt { client -> createAnew(client, current) }
        }
        attempt { client ->
            val base = current.baseTag ?: return@attempt compare(client, current)
            write(client, current, base)
        }
    }

    private val lock = Any()

    /** Conflict: the phone's text replaces the version in OneDrive the user was shown. */
    fun keepMine(edit: PendingEdit): Outcome = synchronized(lock) {
        if (edit.state != EditState.CONFLICT) return deliver(edit)
        attempt { client ->
            val seen = edit.remoteTag
            if (edit.remoteMissing || seen == null) return@attempt createAnew(client, edit)
            write(client, edit, seen)
        }
    }

    /** Conflict: the version in OneDrive stays, the phone's text is dropped. */
    fun takeTheirs(edit: PendingEdit) {
        store.remove(edit)
    }

    /** Conflict: the phone's text becomes a note of its own beside the original (same day and tag, the next free name). */
    fun keepBoth(edit: PendingEdit): Outcome = synchronized(lock) { attempt { client -> createAnew(client, edit) } }

    private fun attempt(work: (GraphClient) -> Outcome): Outcome {
        val client = try {
            graph()
        } catch (e: IOException) {
            lastError = e.message
            return Outcome.RETRY_LATER
        }
        if (client == null) {
            lastError = null
            return Outcome.RETRY_LATER
        }
        return try {
            work(client).also { lastError = null }
        } catch (e: IOException) {
            lastError = e.message
            Outcome.RETRY_LATER
        }
    }

    private fun write(client: GraphClient, edit: PendingEdit, overTag: String): Outcome {
        val bytes = NoteContent.toBytes(edit.text, edit.crlf)
        return when (val result = client.replace(edit.itemId, bytes, overTag)) {
            is ReplaceResult.Written -> {
                mirror.adopt(result.item, bytes, now())
                store.remove(edit)
                Outcome.SAVED
            }
            ReplaceResult.Conflict -> compare(client, edit)
            ReplaceResult.Missing -> {
                store.conflict(edit, null, null)
                Outcome.CONFLICT
            }
        }
    }

    /** Looks at what OneDrive has now: the same text is no conflict, anything else is one. */
    private fun compare(client: GraphClient, edit: PendingEdit): Outcome {
        val item = client.item(edit.itemId)
        val bytes = if (item == null) null else client.downloadItem(edit.itemId)
        if (item == null || bytes == null) {
            store.conflict(edit, null, null)
            return Outcome.CONFLICT
        }
        val theirs = NoteContent.normalized(bytes)
        if (theirs == edit.text || (edit.text.isEmpty() && theirs == "\n")) {
            mirror.adopt(item, bytes, now())
            store.remove(edit)
            return Outcome.SAVED
        }
        store.conflict(edit, item.contentTag, theirs)
        return Outcome.CONFLICT
    }

    /** Uploads the text as a new file – never over an existing one (`conflictBehavior=fail`) – and shows it in the copy. */
    private fun createAnew(client: GraphClient, edit: PendingEdit): Outcome {
        val bytes = NoteContent.toBytes(edit.text, edit.crlf)
        val folder = vault().trim('/')
        val directory = edit.path.substringBeforeLast('/', "")
        val prefix = if (directory.isEmpty()) folder else "$folder/$directory"
        for (name in candidates(edit.path)) {
            val item = client.create("$prefix/$name", bytes, "text/markdown") ?: continue
            mirror.adoptNew(item, if (directory.isEmpty()) name else "$directory/$name", bytes, now())
            store.remove(edit)
            return Outcome.SAVED
        }
        throw IOException("No free note name.")
    }

    /** The original name first (free when the note was deleted), then as the desktop names a second note of a moment. */
    private fun candidates(path: String): Sequence<String> {
        val file = path.substringAfterLast('/')
        val parsed = NotePath.parse(path)?.takeIf { it.isStandard }?.name
        if (parsed == null) {
            val stem = file.removeSuffix(NoteName.EXTENSION)
            return sequenceOf(file) + (2..MAX_NAMES).asSequence().map { "$stem-$it${NoteName.EXTENSION}" }
        }
        // A copy of a conflict copy is an ordinary note: the marker is OneDrive's to give.
        val seconds = ((now() / 1000) % 60).toInt()
        return generateSequence(parsed.copy(conflictMarker = null)) { it.nextCollisionCandidate(seconds) }.take(MAX_NAMES).map { it.fileName }
    }

    private companion object {
        const val MAX_NAMES = 500
    }
}
