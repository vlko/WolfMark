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
            return attempt { client -> createAnew(client, withPictures(client, current)) }
        }
        attempt { client ->
            val sent = withPictures(client, current)
            val base = sent.baseTag ?: return@attempt compare(client, sent)
            write(client, sent, base)
        }
    }

    /**
     * Ticks a task of [note] off, or back on, without the editor (M12-22): the change is an edit like any other –
     * kept on the phone, sent over the version it was made on. Done under the same lock as sending, so a tap during
     * a delivery waits for it and builds on what was sent: two quick taps never meet each other as a conflict.
     *
     * @param key how the task's line reads ([TaskLines.key]); [occurrence] which of the tasks reading so
     * @return false when nothing was changed: no such task, a note that is not edited by hand, a conflict or a
     * draft waiting for the user
     */
    fun toggleTask(note: NotePath, key: String, occurrence: Int): Boolean = synchronized(lock) {
        val version = mirror.version(note)
        if (version == null) {
            // Written on the phone and not sent yet: its text is the one in the store.
            val unsent = store.all().firstOrNull { it.isNew && it.path.equals(note.relativePath, ignoreCase = true) } ?: return false
            if (unsent.state == EditState.CONFLICT) return false
            val changed = TaskLines.toggle(unsent.text, key, occurrence) ?: return false
            store.update(unsent, text = changed, changedMs = now())
            return true
        }
        val file = mirror.read(note) ?: return false
        if (NoteContent.isReadOnly(note, file)) return false
        val pending = store.find(version.itemId)
        // A draft is what the editor left unfinished and a conflict waits for a decision: neither is built upon.
        if (pending != null && pending.state != EditState.READY) return false
        val editable = NoteContent.forEditing(file)
        val changed = TaskLines.toggle(pending?.text ?: editable.text, key, occurrence) ?: return false
        if (pending != null) store.update(pending, text = changed, changedMs = now())
        else store.put(note.relativePath, version.itemId, version.contentTag, changed, editable.crlf, EditState.READY, now())
        true
    }

    /**
     * Uploads the pictures put into the note while editing – before the note, like a share's, so the note never
     * links to a picture that is not there. Each goes to `assets` beside the note under the name the text links
     * to; a name taken there (`conflictBehavior=fail`) gets the next number and the link in the text follows.
     * A picture the text no longer links to is dropped.
     */
    private fun withPictures(client: GraphClient, pending: PendingEdit): PendingEdit {
        var edit = pending
        val directory = edit.path.substringBeforeLast('/', "")
        val assets = listOf(vault().trim('/'), directory, NotePath.ASSETS).filter { it.isNotEmpty() }.joinToString("/")
        // The highest number first: a picture that has to move up never takes the name another one of this note
        // is still linked by.
        for (file in store.pictures(edit).asReversed()) {
            val link = "${NotePath.ASSETS}/${file.name}"
            if (link !in edit.text) {
                file.delete()
                continue
            }
            val extension = file.name.substringAfterLast('.', "")
            val stem = file.name.substringBeforeLast('.').substringBeforeLast('-')
            val first = file.name.substringBeforeLast('.').substringAfterLast('-').toIntOrNull() ?: 1
            val data = file.readBytes()
            val name = (first..999).asSequence().map { "%s-%02d.%s".format(stem, it, extension) }
                .firstOrNull { client.upload("$assets/$it", data, ShareDelivery.mimeType(extension)) }
                ?: throw IOException("No free image name.")
            if (name != file.name) edit = store.update(edit, text = edit.text.replace(link, "${NotePath.ASSETS}/$name"))
            file.delete()
        }
        return edit
    }

    private val lock = Any()

    /** Conflict: the phone's text replaces the version in OneDrive the user was shown. */
    fun keepMine(edit: PendingEdit): Outcome = synchronized(lock) {
        if (edit.state != EditState.CONFLICT) return deliver(edit)
        attempt { client ->
            val seen = edit.remoteTag
            val sent = withPictures(client, edit)
            if (sent.remoteMissing || seen == null) return@attempt createAnew(client, sent)
            write(client, sent, seen)
        }
    }

    /** Conflict: the version in OneDrive stays, the phone's text is dropped. */
    fun takeTheirs(edit: PendingEdit) {
        store.remove(edit)
    }

    /** Conflict: the phone's text becomes a note of its own beside the original (same day and tag, the next free name). */
    fun keepBoth(edit: PendingEdit): Outcome = synchronized(lock) { attempt { client -> createAnew(client, withPictures(client, edit)) } }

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
