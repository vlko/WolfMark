package io.github.vlko.wolfmark

import android.app.Application
import android.net.Uri
import android.provider.OpenableColumns
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import io.github.vlko.wolfmark.core.EditState
import io.github.vlko.wolfmark.core.ExternalFile
import io.github.vlko.wolfmark.core.NewNote
import io.github.vlko.wolfmark.core.NoteContent
import io.github.vlko.wolfmark.core.NoteText
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.LocalDateTime

/** Why a copy among the notes cannot be made right now. */
enum class CopyBlock { SIGN_IN, EMPTY }

/**
 * A Markdown file opened from another app (M12-21, ADR 0021), as its screen shows it.
 *
 * @param name the file's name as the other app gives it – shown, never used as a path
 * @param markdown the text as the reader takes it; null while it is being read
 * @param failure why there is nothing to read (a string resource)
 * @param copyBlock why "copy to my notes" is not offered; null when it is
 */
data class ExternalUi(
    val name: String = "",
    val markdown: String? = null,
    val failure: Int? = null,
    val copyBlock: CopyBlock? = null,
    val copying: Boolean = false,
    val theme: String = "system",
    val textScale: Float = 1f,
)

/**
 * Reads the file once, into memory, while the permission to read it lasts. The file is only shown: it is never
 * written to, and nothing of it reaches the notes until a copy is asked for – then its text becomes a new note of
 * today under the file's own name (cleaned), kept on the phone like any note written here until OneDrive has it.
 */
class OpenFileViewModel(application: Application) : AndroidViewModel(application) {
    private val app = application as WolfMarkApp
    private val _state = MutableStateFlow(ExternalUi(theme = app.theme, textScale = app.textScale))
    val state: StateFlow<ExternalUi> = _state
    private var opened: Uri? = null
    private var text: String? = null

    /** @param claimedType the type the sending app gave; the file's provider is asked first */
    fun open(uri: Uri?, claimedType: String?) {
        if (uri == opened && uri != null) return
        opened = uri
        text = null
        _state.update { ExternalUi(theme = app.theme, textScale = app.textScale) }
        viewModelScope.launch {
            class Read(val name: String, val text: String?, val failure: Int?, val signedIn: Boolean)

            val read = withContext(Dispatchers.IO) {
                // Only what another app hands over through a provider: never a path into this app's own files.
                if (uri == null || uri.scheme != "content") return@withContext Read("", null, R.string.external_unreadable, false)
                val resolver = app.contentResolver
                val name = runCatching {
                    resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                        if (c.moveToFirst() && !c.isNull(0)) c.getString(0) else null
                    }
                }.getOrNull() ?: uri.lastPathSegment.orEmpty()
                val shown = name.substringAfterLast('/').substringAfterLast('\\')
                val type = runCatching { resolver.getType(uri) }.getOrNull() ?: claimedType
                if (!ExternalFile.isMarkdown(name, type)) return@withContext Read(shown, null, R.string.external_not_markdown, false)
                val unreadable = Read(shown, null, R.string.external_unreadable, false)
                val stream = runCatching { resolver.openInputStream(uri) }.getOrNull() ?: return@withContext unreadable
                val content = runCatching { stream.use { ExternalFile.read(it) } }.getOrElse { return@withContext unreadable }
                    ?: return@withContext Read(shown, null, R.string.external_too_large, false)
                val decoded = ExternalFile.decode(content) ?: return@withContext Read(shown, null, R.string.external_not_text, false)
                Read(shown, decoded, null, runCatching { app.auth.isSignedIn() && app.vaultConfirmed }.getOrDefault(false))
            }
            if (opened != uri) return@launch
            text = read.text
            _state.update {
                it.copy(
                    name = read.name,
                    markdown = read.text?.let { t -> ExternalFile.withoutPictures(NoteText.body(t)) } ?: "",
                    failure = read.failure,
                    copyBlock = when {
                        read.text.isNullOrBlank() -> CopyBlock.EMPTY
                        !read.signedIn -> CopyBlock.SIGN_IN
                        else -> null
                    },
                )
            }
        }
    }

    fun setTextScale(scale: Float, save: Boolean) {
        val value = scale.coerceIn(MainViewModel.MIN_TEXT_SCALE, MainViewModel.MAX_TEXT_SCALE)
        if (save) app.textScale = value
        _state.update { it.copy(textScale = value) }
    }

    /**
     * Makes the text a new note of today and calls [done] with its path. Nothing needs a connection: the note waits
     * on the phone like one written here, and is created in OneDrive only under a name that is free there.
     */
    fun copyToNotes(done: (String) -> Unit) {
        val content = text ?: return
        val s = _state.value
        if (s.copying || s.copyBlock != null) return
        _state.update { it.copy(copying = true) }
        viewModelScope.launch {
            val path = withContext(Dispatchers.IO) {
                runCatching {
                    val taken = HashSet<String>()
                    app.mirror.notes().mapTo(taken) { it.path.relativePath.lowercase() }
                    app.edits.all().filter { it.isNew }.mapTo(taken) { it.path.lowercase() }
                    val path = NewNote.copyPath(LocalDateTime.now(), s.name, taken).relativePath
                    app.edits.putNew(path, NoteContent.forEditing(content).text, EditState.READY)
                    DeliveryWorker.schedule(app)
                    path
                }.getOrNull()
            }
            _state.update { it.copy(copying = false, failure = if (path == null) R.string.external_copy_failed else it.failure) }
            path?.let(done)
        }
    }
}
