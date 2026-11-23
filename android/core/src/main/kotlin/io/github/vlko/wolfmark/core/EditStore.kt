package io.github.vlko.wolfmark.core

import org.json.JSONObject
import java.io.File
import java.net.URLEncoder

enum class EditState {
    /** Being written: kept so that nothing typed is lost, not sent yet. */
    DRAFT,

    /** Finished on the phone, waiting to be written to OneDrive. */
    READY,

    /** The note changed elsewhere in the meantime: the user decides which version stays. */
    CONFLICT,
}

/**
 * A change of a note made on the phone.
 *
 * @param path the note's path when the edit began, relative to the notes folder
 * @param itemId the note's id in OneDrive – it stays the same when the note is renamed
 * @param baseTag the content tag of the version the edit started from
 * @param text the edited text, with `\n` line ends
 * @param crlf the file had `\r\n` line ends: they are restored when it is written
 * @param remoteTag in a conflict: the content tag of the version found in OneDrive
 * @param remoteText in a conflict: that version's text (`\n` line ends); null when the note was deleted there
 * @param isNew a note written on the phone that OneDrive does not have at all yet: [itemId] is the phone's own
 * (`new-…`), [path] the name it is to get, and sending it creates a file – never over an existing one
 */
class PendingEdit internal constructor(
    val path: String,
    val itemId: String,
    val baseTag: String?,
    val text: String,
    val crlf: Boolean,
    val state: EditState,
    val remoteTag: String?,
    val remoteText: String?,
    val changedMs: Long,
    internal val directory: File,
    val isNew: Boolean = false,
) {
    /** In a conflict: the note is no longer in OneDrive. */
    val remoteMissing: Boolean get() = state == EditState.CONFLICT && remoteText == null
}

/**
 * Edits kept on the phone until OneDrive has them – one folder per note (by its id), so a note has at most one
 * pending edit, and it survives the app being killed and the phone being offline. As in [ShareQueue] the
 * description (`edit.json`) is written last and atomically. The texts are files of their own beside it.
 */
class EditStore(private val root: File) {

    @Synchronized
    fun all(): List<PendingEdit> =
        root.listFiles { f -> f.isDirectory }.orEmpty().mapNotNull(::read).sortedBy { it.changedMs }

    /** The pending edit of the note with this id, if any. */
    @Synchronized
    fun find(itemId: String): PendingEdit? = read(directory(itemId))

    /** Stores the edit of a note, replacing an earlier one of the same note. */
    @Synchronized
    fun put(
        path: String, itemId: String, baseTag: String?, text: String, crlf: Boolean, state: EditState,
        changedMs: Long = System.currentTimeMillis(),
    ): PendingEdit =
        PendingEdit(path, itemId, baseTag, text, crlf, state, null, null, changedMs, directory(itemId)).also(::write)

    /**
     * Stores a note that is new on the phone – under [itemId] when it is the same new note again (typing goes on),
     * otherwise under an id of its own.
     */
    @Synchronized
    fun putNew(path: String, text: String, state: EditState, itemId: String = newId(), changedMs: Long = System.currentTimeMillis()): PendingEdit =
        PendingEdit(path, itemId, null, text, false, state, null, null, changedMs, directory(itemId), isNew = true).also(::write)

    /** The same edit with another text or state (typing goes on, "done" was pressed, a decision was taken back). */
    @Synchronized
    fun update(edit: PendingEdit, text: String = edit.text, state: EditState = edit.state, changedMs: Long = edit.changedMs): PendingEdit =
        PendingEdit(edit.path, edit.itemId, edit.baseTag, text, edit.crlf, state, edit.remoteTag, edit.remoteText, changedMs, edit.directory, edit.isNew)
            .also(::write)

    /** Marks the edit as conflicting with the version found in OneDrive ([remoteText] null: the note is gone there). */
    @Synchronized
    fun conflict(edit: PendingEdit, remoteTag: String?, remoteText: String?): PendingEdit =
        PendingEdit(edit.path, edit.itemId, edit.baseTag, edit.text, edit.crlf, EditState.CONFLICT, remoteTag, remoteText, edit.changedMs, edit.directory, edit.isNew)
            .also(::write)

    /** The note was renamed (its tag changed): the edit goes with it. */
    @Synchronized
    fun moved(edit: PendingEdit, path: String): PendingEdit =
        PendingEdit(path, edit.itemId, edit.baseTag, edit.text, edit.crlf, edit.state, edit.remoteTag, edit.remoteText, edit.changedMs, edit.directory, edit.isNew)
            .also(::write)

    @Synchronized
    fun remove(edit: PendingEdit) {
        edit.directory.deleteRecursively()
    }

    private fun directory(itemId: String) = File(root, URLEncoder.encode(itemId, "UTF-8").replace("*", "%2A").replace(".", "%2E"))

    private fun write(edit: PendingEdit) {
        val dir = edit.directory.apply { mkdirs() }
        // The description goes last: until it is replaced the old one stands, with the old texts gone only if the
        // new ones are complete.
        replace(File(dir, TEXT), edit.text)
        val remote = File(dir, REMOTE)
        if (edit.remoteText != null) replace(remote, edit.remoteText) else remote.delete()
        val json = JSONObject()
            .put("path", edit.path)
            .put("itemId", edit.itemId)
            .put("baseTag", edit.baseTag ?: "")
            .put("crlf", edit.crlf)
            .put("state", edit.state.name)
            .put("remoteTag", edit.remoteTag ?: "")
            .put("hasRemote", edit.remoteText != null)
            .put("changed", edit.changedMs)
            .put("new", edit.isNew)
        replace(File(dir, DESCRIPTION), json.toString())
    }

    private fun replace(target: File, content: String) {
        val temp = File(target.path + ".tmp")
        temp.writeText(content)
        if (!temp.renameTo(target)) {
            target.delete()
            check(temp.renameTo(target)) { "The edit could not be stored." }
        }
    }

    private fun read(dir: File): PendingEdit? = runCatching {
        val o = JSONObject(File(dir, DESCRIPTION).readText())
        PendingEdit(
            path = o.getString("path"),
            itemId = o.getString("itemId"),
            baseTag = o.optString("baseTag").ifEmpty { null },
            text = File(dir, TEXT).readText(),
            crlf = o.optBoolean("crlf"),
            state = EditState.valueOf(o.getString("state")),
            remoteTag = o.optString("remoteTag").ifEmpty { null },
            remoteText = if (o.optBoolean("hasRemote")) File(dir, REMOTE).readText() else null,
            changedMs = o.optLong("changed"),
            directory = dir,
            isNew = o.optBoolean("new"),
        )
    }.getOrNull()

    companion object {
        /** The id of a note that exists only on the phone so far. */
        fun newId(): String = "new-" + java.util.UUID.randomUUID()

        private const val DESCRIPTION = "edit.json"
        private const val TEXT = "text.md"
        private const val REMOTE = "remote.md"
    }
}
