package io.github.vlko.wolfmark

import android.app.Activity
import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.compose.foundation.text.input.TextFieldState
import androidx.compose.ui.text.TextRange
import androidx.compose.runtime.snapshotFlow
import io.github.vlko.wolfmark.core.CalendarModel
import io.github.vlko.wolfmark.core.DayNote
import io.github.vlko.wolfmark.core.DayPage
import io.github.vlko.wolfmark.core.DayPageLabels
import io.github.vlko.wolfmark.core.DayStrip
import io.github.vlko.wolfmark.core.WorkHours
import io.github.vlko.wolfmark.core.ConflictCopies
import io.github.vlko.wolfmark.core.DiffKind
import io.github.vlko.wolfmark.core.DiffLine
import io.github.vlko.wolfmark.core.EditDelivery
import io.github.vlko.wolfmark.core.EditState
import io.github.vlko.wolfmark.core.LineDiff
import io.github.vlko.wolfmark.core.MirrorNote
import io.github.vlko.wolfmark.core.NewNote
import io.github.vlko.wolfmark.core.EditStore
import io.github.vlko.wolfmark.core.NoteContent
import io.github.vlko.wolfmark.core.NotePath
import io.github.vlko.wolfmark.core.NoteRetag
import io.github.vlko.wolfmark.core.TemplateFill
import io.github.vlko.wolfmark.core.TemplateLanguage
import io.github.vlko.wolfmark.core.NoteText
import io.github.vlko.wolfmark.core.PendingEdit
import io.github.vlko.wolfmark.core.TagColors
import io.github.vlko.wolfmark.core.ShareDelivery
import io.github.vlko.wolfmark.core.TagName
import io.github.vlko.wolfmark.core.TaskLine
import io.github.vlko.wolfmark.core.TaskLines
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.YearMonth
import java.time.ZoneId

enum class Screen { LOADING, SIGN_IN, FOLDER, NOTES, SETTINGS }

/** The calendar above the history: the week band with the open note, or the whole month without it. */
enum class CalendarView { WEEK, MONTH }

/**
 * @param editable the note can be edited on the phone (it is here, and it is not an import that is rewritten)
 * @param pending an edit of this note made on the phone that OneDrive does not have yet: a draft, one waiting to
 * be sent ([markdown] shows it), or one that met another version there
 */
data class OpenNote(val note: MirrorNote, val markdown: String?, val editable: Boolean = false, val pending: EditState? = null)

/**
 * A note being edited (ADR 0018). The text lives in [field] – the text field's own state – and in the edit store
 * as a draft, never in the copy of the notes.
 *
 * @param baseTag the content tag of the version the text started from
 * @param original the note's text in the copy when the edit began (`\n` line ends): the same text again is no edit
 * @param started the text the field began with – [original], or an earlier draft
 */
class EditSession(
    /** Changes when the note's tag is changed while it is edited – the text goes on under the new name. */
    @Volatile var note: NotePath,
    val itemId: String,
    val baseTag: String?,
    val crlf: Boolean,
    val original: String,
    val started: String,
    val field: TextFieldState,
    /** A note written on the phone that OneDrive does not have yet: [itemId] is the phone's own, nothing is based on. */
    val isNew: Boolean = false,
) {
    /**
     * The template a new note started with (M9-05), while nothing else was typed: such a note is still blank – it is
     * not kept as a draft and never becomes a file.
     */
    @Volatile var templateText: String? = null

    /** Nothing of the user's own in it yet: no text, or only the template it started with. */
    val isBlank: Boolean get() = this.field.text.isEmpty() || (isNew && this.field.text.toString() == templateText)
}

/**
 * An edit made on the phone that met another version of the note in OneDrive, laid out for a decision.
 *
 * @param lines what only the phone has, what only OneDrive has, and the unchanged lines around
 * @param remoteMissing the note is no longer in OneDrive at all
 * @param busy a decision is being carried out
 */
data class ConflictView(
    val itemId: String,
    val path: String,
    val lines: List<DiffLine>,
    val remoteMissing: Boolean,
    val busy: Boolean = false,
    val message: String? = null,
)

/** The ways out of a conflict copy. */
enum class CopyChoice {
    /** The copy's text becomes the note's; the copy goes to the trash. */
    USE_COPY,

    /** Both versions in the note's text with the differences marked, opened in the editor. */
    BY_HAND,

    /** The copy becomes a note of its own under an ordinary name. */
    KEEP_BOTH,

    /** The copy goes to the notes' trash; the note stays as it is. */
    TRASH,
}

enum class ConflictChoice {
    /** The phone's text replaces the version in OneDrive that is shown. */
    MINE,

    /** The version in OneDrive stays; the phone's edit is dropped. */
    THEIRS,

    /** The phone's text becomes a note of its own beside the original. */
    BOTH,

    /**
     * Both versions in one text with the differences marked (`<<<<<<<` … `>>>>>>>`), opened in the editor to be put
     * right by hand; what is saved then goes over the version in OneDrive that was shown.
     */
    BY_HAND,
}

/**
 * A note with tasks still to do, for the list of open tasks (M12-09).
 *
 * @param editable its tasks can be ticked here: not an import, no draft or conflict waiting
 */
data class TaskNote(val note: MirrorNote, val tasks: List<TaskLine>, val editable: Boolean)

/**
 * A conflict copy – the version OneDrive on a computer put aside under that computer's name when a note was changed
 * in two places at once – beside the note it is a copy of.
 *
 * @param original the note under the name without the mark; null when the phone does not have it
 * @param lines what only the copy has ([DiffKind.MINE]), what only the note has, and the unchanged lines around;
 * null without [original], empty when the two read the same
 * @param busy the copy is on its way to the trash; [message] why it did not get there
 */
data class CopyConflictView(
    val copy: MirrorNote, val original: MirrorNote?, val marker: String, val originalName: String, val lines: List<DiffLine>?,
    val busy: Boolean = false, val message: String? = null,
    /** An edit of the note or of the copy that waits on the phone and stands in the way; null when there is none. */
    val waiting: WaitingEdit? = null,
)

/**
 * An edit kept on the phone that has to be dealt with before a conflict copy can be.
 *
 * @param onCopy it is the copy's edit, not the note's
 * @param error why it was not sent, when sending it was tried and refused
 */
data class WaitingEdit(val onCopy: Boolean, val state: EditState, val error: String?)

/** What a note waits for. */
enum class WaitingKind {
    /** An edit made here met another version in OneDrive: to be decided. */
    CONFLICT,

    /** A conflict copy: OneDrive on a computer kept two versions of a note. */
    COPY,

    /** An edit finished here that OneDrive does not have yet. */
    UNSENT,

    /** A draft left unfinished. */
    DRAFT,
}

/**
 * Something that waits for the user or for a connection, for the list in Settings.
 *
 * @param error why an unsent edit was refused the last time, when it was
 */
data class WaitingItem(val note: MirrorNote, val kind: WaitingKind, val error: String? = null)

/**
 * The day page (M12-30, ADR 0022): a day as one timeline to read – its notes, where they were changed later and
 * the turns of its Claude Code sessions – with the 24 hours at a glance above it. It has the screen under the date
 * while it is here.
 *
 * @param bodies the Markdown of each event of [page], ready for the reader (pictures as files)
 * @param offHours the stretches of the day outside the working hours, minutes of the day
 * @param previous the nearest day with notes before [day] (of the tag the rail filters by); null: nowhere to go
 * @param loading the day is being read: what is shown is the day before it, or nothing yet
 */
data class DayPageView(
    val day: LocalDate,
    val page: DayPage = DayPage.EMPTY,
    val strip: DayStrip = DayStrip.EMPTY,
    val bodies: List<String> = emptyList(),
    val offHours: List<Pair<Int, Int>> = emptyList(),
    val previous: LocalDate? = null,
    val next: LocalDate? = null,
    val loading: Boolean = true,
)

data class FolderPicker(val path: String, val folders: List<String>?, val loading: Boolean)

/** A computer that receives shares, for Settings. */
data class DeviceLine(val name: String, val address: String)

data class UiState(
    /** The templates the tag of the note being typed offers right now (M9-05) – the strip above the editor. */
    val templateOffer: List<String> = emptyList(),
    val screen: Screen = Screen.LOADING,
    val configured: Boolean = true,
    val account: String? = null,
    val vault: String = WolfMarkApp.DEFAULT_VAULT,
    val notes: List<MirrorNote> = emptyList(),
    val calendar: CalendarModel = CalendarModel(emptyList()),
    val colors: TagColors = TagColors(),
    /** Tags that have notes, most used first (the rail). */
    val tags: List<String> = emptyList(),
    /** The key of the tag the rail filters by; null = all. */
    val tagFilter: String? = null,
    val today: LocalDate = LocalDate.now(),
    val selectedDay: LocalDate = LocalDate.now(),
    /** The history shows only [selectedDay]. */
    val dayFilter: Boolean = false,
    val view: CalendarView = CalendarView.WEEK,
    /** Monday of the week in the band. */
    val week: LocalDate = CalendarModel.monday(LocalDate.now()),
    val month: YearMonth = YearMonth.now(),
    /** The history shows what is to be done instead of the notes: the desktop's "Open tasks" (M9-01). */
    val tasksOnly: Boolean = false,
    /** Every note with open tasks, read when [tasksOnly] is on. */
    val taskNotes: List<TaskNote> = emptyList(),
    /** Only the note: calendar, history and rail are hidden. */
    val fullNote: Boolean = false,
    /** The day page is shown instead of the calendar, the note and the history. */
    val dayPage: DayPageView? = null,
    /** The working hours the day page marks the time outside of. */
    val workHours: WorkHours = WorkHours(),
    val open: OpenNote? = null,
    /** The open note is being edited. */
    val edit: EditSession? = null,
    /**
     * FORMATTED while editing: the typed text rendered as it will read (ready for the reader – no front matter,
     * images as files); null = RAW, the editor itself.
     */
    val editPreview: String? = null,
    /** Edits finished on the phone that OneDrive does not have yet. */
    val pendingEdits: Int = 0,
    /** Edits that met another version in OneDrive and wait for a decision. */
    val editConflicts: Int = 0,
    /** Paths (lower case) of notes written on the phone that OneDrive does not have yet. */
    val unsent: Set<String> = emptySet(),
    /** The picture of a note shown whole, over everything: its link as the reader has it. */
    val image: String? = null,
    /** The list of tags to pick another one for the open note is shown. */
    val tagPicker: Boolean = false,
    /** A tag change is on its way to OneDrive. */
    val tagBusy: Boolean = false,
    /** Why the tag was not changed – said in the list of tags itself, where the tap was. */
    val tagMessage: String? = null,
    /** Everything that waits – conflicts first, then conflict copies, unsent edits and drafts (Settings → Waiting). */
    val waiting: List<WaitingItem> = emptyList(),
    /** A conflict copy laid beside the note it is a copy of; it has the screen while it is here. */
    val copyConflict: CopyConflictView? = null,
    /** The conflict being decided; it has the screen while it is here. */
    val conflict: ConflictView? = null,
    val syncing: Boolean = false,
    val syncProgress: Int = 0,
    val lastSync: LocalTime? = null,
    val error: String? = null,
    val pendingShares: Int = 0,
    val picker: FolderPicker = FolderPicker("", null, false),
    val theme: String = "system",
    val textScale: Float = 1f,
    val split: Float = 0.55f,
    val devices: List<DeviceLine> = emptyList(),
    val version: String = "",
) {
    /** The history: newest change first, narrowed by the tag of the rail and, when asked, to the selected day. */
    val history: List<MirrorNote>
        get() = notes.asSequence()
            .filter { tagFilter == null || it.path.tag?.let(TagName::key) == tagFilter }
            .filter { !dayFilter || it.day() == selectedDay }
            .sortedByDescending { it.modifiedMs }
            .toList()

    /** The open tasks, by the day their note was written (ticking one does not move it), narrowed like the history. */
    val taskList: List<TaskNote>
        get() = taskNotes.asSequence()
            .filter { tagFilter == null || it.note.path.tag?.let(TagName::key) == tagFilter }
            .filter { !dayFilter || it.note.day() == selectedDay }
            .sortedWith(compareByDescending<TaskNote> { it.note.day() }.thenByDescending { it.note.time() })
            .toList()
}

/**
 * A note picked to read (from the history, in either view): the week view with the note, on the note's week, its
 * day selected – the same on the desktop (M6-08).
 */
fun UiState.opened(note: MirrorNote): UiState {
    val day = note.day()
    return copy(
        open = open?.takeIf { it.note.path == note.path }?.copy(note = note) ?: OpenNote(note, null),
        view = CalendarView.WEEK,
        selectedDay = day,
        week = CalendarModel.monday(day),
    )
}

/**
 * "Today": how the app starts – today selected, its week and month shown, no tag or day filter. Only the calendar
 * stays as it is, week or month.
 */
fun UiState.atToday(today: LocalDate): UiState = copy(
    today = today,
    selectedDay = today,
    week = CalendarModel.monday(today),
    month = YearMonth.from(today),
    tagFilter = null,
    dayFilter = false,
)

/** What the screens can ask for – the view model in the app, nothing in a screenshot test. */
interface Actions {
    fun signIn() {}
    fun signOut() {}
    fun refresh() {}
    fun sendPending() {}
    fun openSettings() {}
    fun closeSettings() {}
    fun setTheme(theme: String) {}
    fun setTextScale(scale: Float, save: Boolean) {}
    fun setSplit(split: Float, save: Boolean) {}
    fun selectTag(tag: String?) {}
    fun selectDay(day: LocalDate) {}
    fun clearDayFilter() {}
    fun step(forward: Boolean) {}
    fun goToday() {}
    fun setView(view: CalendarView) {}
    fun setFullNote(full: Boolean) {}

    /** Opens the day page on the selected day, or closes it. */
    fun toggleDayPage() {}

    /** The notes changed while the day page is shown: its day is read again. */
    fun reloadDayPage() {}

    /** An event of the day page was picked: the note it came from opens. */
    fun openDayEvent(index: Int) {}
    fun setWorkHours(hours: WorkHours) {}
    fun open(note: MirrorNote) {}
    fun newNote() {}
    fun startEdit() {}
    fun finishEdit() {}
    fun setEditPreview(formatted: Boolean) {}
    fun toggleTask(note: MirrorNote, key: String, occurrence: Int) {}
    fun setTasksOnly(on: Boolean) {}
    fun insertPicture(uri: android.net.Uri) {}

    /** Where the camera is to put a photo for the note being edited; null when there is nowhere. */
    fun cameraTarget(): android.net.Uri? = null
    fun shareNote(asFile: Boolean) {}
    fun explainConflictCopy(note: MirrorNote) {}
    fun closeCopyConflict() {}
    fun resolveCopyConflict(choice: CopyChoice) {}
    fun openWaitingEdit() {}
    fun openWaiting(item: WaitingItem) {}
    fun insertTask() {}
    fun openImage(link: String) {}
    fun closeImage() {}
    fun openTagPicker() {}
    fun closeTagPicker() {}
    fun changeTag(tag: String?) {}
    fun applyTemplate(name: String) {}
    fun dismissTemplates() {}
    fun openConflict() {}
    fun resolveConflict(choice: ConflictChoice) {}
    fun closeConflict() {}
    fun chooseFolder() {}
    fun browse(path: String) {}
    fun useFolder(path: String) {}
    fun cancelFolder() {}
}

/** State of the one window. All I/O runs off the main thread. */
class MainViewModel(application: Application) : AndroidViewModel(application), Actions {
    private val app = application as WolfMarkApp
    private val _state = MutableStateFlow(
        UiState(
            configured = app.auth.isConfigured,
            theme = app.theme,
            textScale = app.textScale,
            split = app.split,
            workHours = app.workHours,
            version = BuildConfig.VERSION_NAME,
        ),
    )
    val state: StateFlow<UiState> = _state
    private var syncJob: Job? = null
    private var draftJob: Job? = null
    private var wanted: String? = null
    private var wantsNew = false

    /** The conflict copy whose merge by hand is in the editor: put away once the note is saved. */
    private var mergedCopy: MirrorNote? = null

    init {
        start()
        // A share that has just been sent: show it, and take it off the "waiting" count.
        viewModelScope.launch {
            var running = false
            WorkManager.getInstance(app).getWorkInfosForUniqueWorkFlow(DeliveryWorker.WORK).collect { infos ->
                val now = infos.any { it.state == WorkInfo.State.RUNNING }
                if (running && !now) onForeground()
                running = now
            }
        }
    }

    private fun start() = viewModelScope.launch {
        val signedIn = withContext(Dispatchers.IO) { app.auth.isSignedIn() }
        if (!signedIn) {
            _state.update { it.copy(screen = Screen.SIGN_IN, pendingShares = pendingCount()) }
            return@launch
        }
        val account = withContext(Dispatchers.IO) { app.auth.accountName() }
        _state.update { it.copy(account = account, vault = app.vault) }
        if (app.vaultConfirmed) {
            showNotes()
        } else {
            // The desktop's default folder, if it is there; otherwise the user says where the notes are.
            val found = withContext(Dispatchers.IO) { runCatching { app.graph().children(app.vault) != null }.getOrDefault(false) }
            if (found) {
                app.vault = app.vault
                showNotes()
            } else {
                _state.update { it.copy(screen = Screen.FOLDER) }
                browse("")
            }
        }
    }

    private suspend fun showNotes() {
        loadNotes()
        _state.update { it.copy(screen = Screen.NOTES) }
        if (wantsNew) {
            wantsNew = false
            newNote()
        }
        refresh()
    }

    private suspend fun pendingCount(): Int = withContext(Dispatchers.IO) { app.queue.pending().size }

    private suspend fun loadNotes() {
        class Loaded(
            val notes: List<MirrorNote>, val colors: TagColors, val pending: Int, val devices: List<DeviceLine>,
            val edits: Map<String, EditState>, val unsent: Set<String>, val tasks: List<TaskNote>, val waiting: List<WaitingItem>,
        )

        val wantTasks = _state.value.tasksOnly

        val loaded = withContext(Dispatchers.IO) {
            val edits = app.edits.all()
            // An edit finished on the phone is how the note reads here, also in the lists and the counts.
            val ready = edits.filter { !it.isNew && it.state == EditState.READY }.associateBy { it.path.lowercase() }
            val copied = app.mirror.notes().map { note ->
                val edit = ready[note.path.relativePath.lowercase()] ?: return@map note
                val summary = NoteText.summarize(edit.text)
                note.copy(title = summary.title.ifEmpty { note.title }, preview = summary.preview, openTasks = summary.openTasks, doneTasks = summary.doneTasks)
            }
            // Notes written on the phone that OneDrive does not have yet are notes all the same: they are in the
            // history and the calendar from the moment they are written.
            val known = copied.mapTo(HashSet()) { it.path.relativePath.lowercase() }
            val written = edits.filter { it.isNew && it.path.lowercase() !in known }.mapNotNull(::unsent)
            val all = copied + written
            val waiting = edits.associateBy { it.path.lowercase() }
            val tasks = if (!wantTasks) emptyList() else all.filter { it.openTasks > 0 }.mapNotNull { note ->
                val edit = waiting[note.path.relativePath.lowercase()]
                val file = if (edit?.isNew == true) null else app.mirror.read(note.path)
                val text = when {
                    edit != null && (edit.isNew || edit.state == EditState.READY) -> edit.text
                    else -> file?.let { NoteContent.forEditing(it).text }
                } ?: return@mapNotNull null
                val open = TaskLines.open(text).takeIf { it.isNotEmpty() } ?: return@mapNotNull null
                val editable = (edit == null || edit.state == EditState.READY) && (file == null || !NoteContent.isReadOnly(note.path, file))
                TaskNote(note, open, editable)
            }
            // Everything that waits, for one list: edits by their state, and the conflict copies among the notes.
            val byPath = all.associateBy { it.path.relativePath.lowercase() }
            val refused = runCatching { app.editDelivery.lastError }.getOrNull()
            val waitingItems = edits.mapNotNull { edit ->
                val note = byPath[edit.path.lowercase()] ?: return@mapNotNull null
                when (edit.state) {
                    EditState.CONFLICT -> WaitingItem(note, WaitingKind.CONFLICT)
                    EditState.READY -> WaitingItem(note, WaitingKind.UNSENT, refused)
                    EditState.DRAFT -> WaitingItem(note, WaitingKind.DRAFT)
                }
            } + all.filter { it.path.name?.isConflictCopy == true }.map { WaitingItem(it, WaitingKind.COPY) }
            Loaded(
                all.sortedWith(compareByDescending<MirrorNote> { it.day() }.thenByDescending { it.time() }.thenBy { it.path.relativePath }),
                TagColors.parse(app.mirror.tagsJson()),
                app.queue.pending().size,
                app.devices.load().map { DeviceLine(it.name, it.addresses.joinToString(", ") + ":" + it.port) },
                edits.associate { it.path.lowercase() to it.state },
                written.mapTo(HashSet()) { it.path.relativePath.lowercase() },
                tasks,
                waitingItems.sortedWith(compareBy<WaitingItem> { it.kind.ordinal }.thenByDescending { it.note.modifiedMs }),
            )
        }
        val calendar = withContext(Dispatchers.Default) { CalendarModel(loaded.notes) }
        val tags = loaded.notes.mapNotNull { it.path.tag }.groupBy(TagName::key)
            .map { (_, names) -> names.min() to names.size }
            .sortedWith(compareByDescending<Pair<String, Int>> { it.second }.thenBy { it.first })
            .map { it.first }
        _state.update { s ->
            s.copy(
                notes = loaded.notes,
                calendar = calendar,
                colors = loaded.colors,
                tags = tags,
                tagFilter = s.tagFilter?.takeIf { key -> tags.any { TagName.key(it) == key } },
                pendingShares = loaded.pending,
                unsent = loaded.unsent,
                taskNotes = loaded.tasks,
                waiting = loaded.waiting,
                pendingEdits = loaded.edits.values.count { it == EditState.READY },
                editConflicts = loaded.edits.values.count { it == EditState.CONFLICT },
                devices = loaded.devices,
                today = LocalDate.now(),
            )
        }
        // The note another screen asked for (a copy just made of a file from outside): shown as if picked.
        wanted?.let { path ->
            wanted = null
            loaded.notes.firstOrNull { it.path.relativePath.equals(path, ignoreCase = true) }?.let { open(it) }
        }
        // Something is always open, as on the desktop: the note changed last.
        val s = _state.value
        val open = s.open
        when {
            // Shown without moving the calendar: this is a refresh, not the user picking a note.
            open == null -> loaded.notes.maxByOrNull { it.modifiedMs }?.let { latest ->
                _state.update { it.copy(open = OpenNote(latest, null)) }
                load(latest)
            }
            // A note that is being edited stays, whatever the copy says: the text in the editor must not vanish.
            loaded.notes.none { it.path == open.note.path } -> if (s.edit == null) _state.update { it.copy(open = null) }
            else -> loaded.notes.first { it.path == open.note.path }.let { changed ->
                // Also when only its edit moved on (sent, or found in conflict): the bar and the text follow.
                val pending = loaded.edits[changed.path.relativePath.lowercase()]
                if (changed != open.note || (pending != open.pending && s.edit == null)) {
                    _state.update { it.copy(open = open.copy(note = changed)) }
                    load(changed)
                }
            }
        }
    }

    /**
     * Shows the note at [relativePath] as soon as the notes are listed – now, when they already are. Asked for by
     * the screen of a file from outside the notes after copying it among them (M12-21).
     */
    fun show(relativePath: String) {
        wanted = relativePath
        if (_state.value.screen == Screen.NOTES) viewModelScope.launch { loadNotes() }
    }

    /** A new note as soon as the notes are shown – asked for by the launcher's shortcut and the quick-settings tile. */
    fun newNoteWhenShown() {
        if (_state.value.screen == Screen.NOTES) newNote() else wantsNew = true
    }

    /** A note that so far exists only on the phone, as the lists show it. */
    private fun unsent(edit: PendingEdit): MirrorNote? {
        val path = NotePath.parse(edit.path) ?: return null
        val summary = NoteText.summarize(edit.text)
        return MirrorNote(path, summary.title.ifEmpty { path.fileName.removeSuffix(".md") }, summary.preview, edit.changedMs, summary.openTasks, summary.doneTasks)
    }

    /** Opens the Microsoft sign-in page from [from]. (The plain [Actions.signIn] cannot: it has no window.) */
    fun signIn(from: Activity) {
        _state.update { it.copy(error = null) }
        app.auth.signIn(from) { error ->
            when {
                error == null -> {
                    DeliveryWorker.schedule(app) // shares made before signing in
                    start()
                }
                error.isNotEmpty() -> _state.update { it.copy(error = app.getString(R.string.sign_in_failed, error)) }
            }
        }
    }

    override fun signOut() {
        finishEdit()
        viewModelScope.launch {
            syncJob?.cancel()
            withContext(Dispatchers.IO) { app.auth.signOut() }
            _state.update {
                UiState(
                    screen = Screen.SIGN_IN, configured = app.auth.isConfigured, pendingShares = it.pendingShares,
                    theme = it.theme, textScale = it.textScale, split = it.split, version = it.version,
                )
            }
        }
    }

    /** The app goes to the background: what is typed is put away at once – Android may end the app from here. */
    fun onBackground() {
        val session = _state.value.edit ?: return
        val text = session.field.text.toString()
        viewModelScope.launch { withContext(Dispatchers.IO) { runCatching { keep(session, text, EditState.DRAFT) } } }
    }

    /** The window is in front again, or a delivery finished: the waiting shares are counted and the notes refreshed. */
    fun onForeground() {
        if (_state.value.screen != Screen.NOTES && _state.value.screen != Screen.SETTINGS) return
        viewModelScope.launch { _state.update { it.copy(pendingShares = pendingCount(), today = LocalDate.now()) } }
        refresh()
    }

    /** Brings the phone's copy up to date and looks for computers that receive shares. */
    override fun refresh() {
        if (syncJob?.isActive == true) return
        syncJob = viewModelScope.launch {
            _state.update { it.copy(syncing = true, syncProgress = 0, error = null) }
            // The list fills while the notes arrive – the first run of a large notebook takes minutes.
            val filling = launch {
                while (true) {
                    delay(2000)
                    loadNotes()
                }
            }
            val error = withContext(Dispatchers.IO) {
                runCatching {
                    val graph = app.graph()
                    app.mirror.sync(graph, app.vault) { n -> _state.update { it.copy(syncProgress = n) } }
                    runCatching {
                        app.devices.refresh(graph, app.vault)
                        app.devicesRefreshedAt = System.currentTimeMillis()
                    }
                }.exceptionOrNull()
            }
            filling.cancel()
            loadNotes()
            _state.update {
                it.copy(
                    syncing = false,
                    lastSync = if (error == null) LocalTime.now() else it.lastSync,
                    error = error?.let { e -> app.getString(R.string.sync_failed, e.message ?: e.javaClass.simpleName) },
                )
            }
        }
    }

    override fun sendPending() {
        DeliveryWorker.schedule(app)
        viewModelScope.launch {
            if (sendEdits()) openConflict()
            delay(3000)
            _state.update { it.copy(pendingShares = pendingCount()) }
        }
    }

    /**
     * Sends the finished edits now, from the open app – "done" must mean OneDrive has it a moment later, not
     * whenever the system lets a background job run. Only what cannot be sent now (no connection, a failing
     * service) is left to [DeliveryWorker].
     * @return true when an edit met another version in OneDrive
     */
    private suspend fun sendEdits(): Boolean {
        class Sent(val later: Boolean, val conflict: Boolean, val error: String?)

        val sent = withContext(Dispatchers.IO) {
            var later = false
            var conflict = false
            for (edit in app.edits.all().filter { it.state == EditState.READY }) {
                when (runCatching { app.editDelivery.deliver(edit) }.getOrDefault(EditDelivery.Outcome.RETRY_LATER)) {
                    EditDelivery.Outcome.SAVED -> Unit
                    EditDelivery.Outcome.CONFLICT -> conflict = true
                    EditDelivery.Outcome.RETRY_LATER -> later = true
                }
            }
            Sent(later, conflict, if (later) app.editDelivery.lastError else null)
        }
        if (sent.later) DeliveryWorker.schedule(app)
        // Without a connection there is nothing to say – the status line counts the waiting edit. A refusal is said.
        sent.error?.let { reason -> _state.update { it.copy(error = app.getString(R.string.edit_not_sent, reason)) } }
        loadNotes()
        _state.value.open?.let { load(it.note) }
        return sent.conflict
    }

    // Settings.
    override fun openSettings() {
        finishEdit()
        _state.update { if (it.screen == Screen.NOTES) it.copy(screen = Screen.SETTINGS) else it }
    }

    override fun closeSettings() = _state.update { if (it.screen == Screen.SETTINGS) it.copy(screen = Screen.NOTES) else it }

    override fun setTheme(theme: String) {
        app.theme = theme
        _state.update { it.copy(theme = theme) }
    }

    override fun setTextScale(scale: Float, save: Boolean) {
        val value = scale.coerceIn(MIN_TEXT_SCALE, MAX_TEXT_SCALE)
        if (save) app.textScale = value
        _state.update { it.copy(textScale = value) }
    }

    override fun setSplit(split: Float, save: Boolean) {
        val value = split.coerceIn(0.2f, 0.85f)
        if (save) app.split = value
        _state.update { it.copy(split = value) }
    }

    // Calendar and tags.
    override fun selectTag(tag: String?) {
        _state.update { s ->
            val key = tag?.let(TagName::key)
            s.copy(tagFilter = if (key == s.tagFilter) null else key)
        }
        reloadDayPage()
    }

    /** A day of the calendar: the history narrows to it and its newest note opens. Tapped again, the history widens. */
    override fun selectDay(day: LocalDate) {
        finishEdit()
        val s = _state.value
        if (s.dayFilter && s.selectedDay == day) return clearDayFilter()
        _state.update { it.copy(selectedDay = day, dayFilter = true, week = CalendarModel.monday(day)) }
        if (s.view == CalendarView.WEEK) {
            s.notes.filter { it.day() == day }.maxByOrNull { it.modifiedMs }?.let(::open)
        }
    }

    override fun clearDayFilter() = _state.update { it.copy(dayFilter = false) }

    /** A week on in the week view, a month in the month view; on the day page the nearest day that has notes. */
    override fun step(forward: Boolean) {
        _state.value.dayPage?.let { page ->
            (if (forward) page.next else page.previous)?.let(::showDayPage)
            return
        }
        _state.update { s ->
            val n = if (forward) 1L else -1L
            if (s.view == CalendarView.WEEK) s.copy(week = s.week.plusWeeks(n)) else s.copy(month = s.month.plusMonths(n))
        }
    }

    // The day page (M12-30).
    private var dayJob: Job? = null

    override fun toggleDayPage() {
        if (_state.value.dayPage != null) {
            dayJob?.cancel()
            _state.update { it.copy(dayPage = null) }
            return
        }
        finishEdit()
        showDayPage(_state.value.selectedDay)
    }

    override fun reloadDayPage() {
        _state.value.dayPage?.let { showDayPage(it.day) }
    }

    override fun openDayEvent(index: Int) {
        val s = _state.value
        val event = s.dayPage?.page?.events?.getOrNull(index) ?: return
        s.notes.firstOrNull { it.path.relativePath == event.path }?.let(::open)
    }

    override fun setWorkHours(hours: WorkHours) {
        // Hours that make no sense (the end not after the start) keep what was there.
        val checked = if (hours.from < hours.to) hours else hours.copy(from = _state.value.workHours.from, to = _state.value.workHours.to)
        app.workHours = checked
        _state.update { s -> s.copy(workHours = checked, dayPage = s.dayPage?.let { it.copy(offHours = checked.offSpans(it.day.dayOfWeek)) }) }
    }

    /** Shows the day page of a day: at once what is there (the same day read again keeps its page), then what was read. */
    private fun showDayPage(day: LocalDate) {
        _state.update { s ->
            s.copy(
                selectedDay = day,
                week = CalendarModel.monday(day),
                fullNote = false,
                dayPage = s.dayPage?.takeIf { it.day == day } ?: DayPageView(day, offHours = s.workHours.offSpans(day.dayOfWeek)),
            )
        }
        dayJob?.cancel()
        dayJob = viewModelScope.launch {
            val s = _state.value
            val labels = DayPageLabels(
                app.getString(R.string.day_untagged), app.getString(R.string.day_unfinished),
                app.getString(R.string.day_finished), app.getString(R.string.day_edited),
            )
            val view = withContext(Dispatchers.IO) { readDayPage(day, s.notes, s.tagFilter, s.workHours, labels) }
            _state.update { if (it.dayPage?.day == day) it.copy(dayPage = view) else it }
        }
    }

    /** Reads the notes of a day and composes its page. Blocking: the files, and a picture not fetched yet. */
    private fun readDayPage(day: LocalDate, notes: List<MirrorNote>, tagFilter: String?, hours: WorkHours, labels: DayPageLabels): DayPageView {
        val zone = ZoneId.systemDefault()
        fun minutes(time: LocalTime) = time.hour * 60 + time.minute
        fun changedOn(note: MirrorNote) = Instant.ofEpochMilli(note.modifiedMs).atZone(zone).let { if (it.toLocalDate() == day) minutes(it.toLocalTime()) else null }
        val session = TagName.key(NoteContent.CLAUDE_CODE_TAG)
        val wanted = notes.filter { tagFilter == null || it.path.tag?.let(TagName::key) == tagFilter }

        val own = wanted.filter { it.day(zone) == day }.sortedWith(compareBy({ it.time(zone) }, { it.path.relativePath }))
        // Notes of other days changed on this one: where the reader came back to an older note. A bulk change (a
        // sync, a renamed tag) is not a day's work – the newest few.
        val elsewhere = wanted
            .filter { it.day(zone) != day && it.path.tag?.let(TagName::key) != session && changedOn(it) != null }
            .sortedByDescending { it.modifiedMs }
            .take(MAX_CHANGED_ELSEWHERE)
        val dayNotes = own.map { note ->
            val text = runCatching {
                // An edit finished on the phone is how the note reads here, also before OneDrive has it.
                app.mirror.version(note.path)?.let { app.edits.find(it.itemId) }?.takeIf { it.state == EditState.READY }?.text
                    ?: app.mirror.read(note.path)
            }.getOrNull()
            DayNote(
                note.path.relativePath, minutes(note.time(zone)), note.path.tag, note.title.ifEmpty { note.path.fileName },
                note.path.tag?.let(TagName::key) == session, text, changedOn(note),
            )
        } + elsewhere.map { note ->
            DayNote(note.path.relativePath, minutes(note.time(zone)), note.path.tag, note.title.ifEmpty { note.path.fileName }, false, null, changedOn(note), createdToday = false)
        }

        val page = DayPage.compose(dayNotes, labels)
        val now = java.time.LocalDateTime.now()
        val strip = DayStrip.from(page, if (now.toLocalDate() == day) minutes(now.toLocalTime()) else null)
        val bodies = page.events.map { event ->
            val markdown = event.body.joinToString("\n")
            NotePath.parse(event.path)?.let { path -> runCatching { prepare(path, markdown) }.getOrNull() } ?: markdown
        }
        val days = wanted.mapTo(HashSet()) { it.day(zone) }
        return DayPageView(
            day, page, strip, bodies, hours.offSpans(day.dayOfWeek),
            previous = days.filter { it < day }.maxOrNull(), next = days.filter { it > day }.minOrNull(), loading = false,
        )
    }

    override fun goToday() {
        finishEdit()
        _state.update { it.atToday(LocalDate.now()) }
        // As after a start: the note changed last – shown without leaving the month view, if that is where we are.
        _state.value.notes.maxByOrNull { it.modifiedMs }?.let { latest ->
            if (_state.value.open?.note?.path != latest.path) {
                _state.update { it.copy(open = OpenNote(latest, null)) }
                load(latest)
            }
        }
        if (_state.value.dayPage != null) showDayPage(LocalDate.now())
    }

    override fun setView(view: CalendarView) {
        if (view == CalendarView.MONTH) finishEdit() // the month view has no note
        _state.update { s ->
            // Each view opens where the other one was looking.
            if (view == CalendarView.MONTH) s.copy(view = view, month = CalendarModel.monthOfWeek(s.week), fullNote = false)
            else s.copy(view = view, week = CalendarModel.monday(if (YearMonth.from(s.selectedDay) == s.month) s.selectedDay else s.month.atDay(1)))
        }
    }

    override fun setFullNote(full: Boolean) = _state.update { it.copy(fullNote = full) }

    override fun open(note: MirrorNote) {
        if (_state.value.edit?.note != note.path) finishEdit()
        dayJob?.cancel()
        _state.update { it.opened(note).copy(copyConflict = null, dayPage = null) }
        load(note)
    }

    /** Reads the note's text into the open note (if it is still the open one when the text is there). */
    private fun load(note: MirrorNote) {
        viewModelScope.launch {
            class Shown(val markdown: String?, val editable: Boolean, val pending: EditState?)

            val shown = withContext(Dispatchers.IO) {
                val file = app.mirror.read(note.path)
                val unsent = if (file == null) unsentAt(note.path) else null
                if (unsent != null) {
                    // Written on the phone, not in OneDrive yet: its text is the one kept here.
                    return@withContext Shown(prepare(note.path, NoteText.body(unsent.text)), true, unsent.state)
                }
                val pending = app.mirror.version(note.path)?.let { app.edits.find(it.itemId) }
                // An edit finished on the phone is how the note reads here, also before OneDrive has it.
                val text = if (pending?.state == EditState.READY) pending.text else file
                Shown(
                    text?.let { prepare(note.path, NoteText.body(it)) },
                    file != null && !NoteContent.isReadOnly(note.path, file),
                    pending?.state,
                )
            }
            _state.update {
                if (it.open?.note?.path == note.path) it.copy(open = OpenNote(note, shown.markdown ?: "", shown.editable, shown.pending)) else it
            }
        }
    }

    /** The note written on the phone and not sent yet that has this path, if there is one. */
    private fun unsentAt(path: NotePath): PendingEdit? =
        app.edits.all().firstOrNull { it.isNew && it.path.equals(path.relativePath, ignoreCase = true) }

    // A new note (M12-18).

    /**
     * A new note for today, now: the editor opens empty and the note gets the tag the list is narrowed to (none
     * otherwise) – changed, like any tag, by tapping it. Nothing is created until something is typed, and nothing
     * needs a connection: the note waits on the phone like an edit.
     */
    override fun newNote() {
        finishEdit()
        val s = _state.value
        if (s.screen != Screen.NOTES) return
        val now = java.time.LocalDateTime.now()
        val tag = s.tagFilter?.let { key -> s.tags.firstOrNull { TagName.key(it) == key } }
            ?.takeIf { TagName.key(it) != TagName.key(NoteContent.CLAUDE_CODE_TAG) }
        // A second note of the same minute is told apart at once, as the desktop does it.
        val path = NewNote.path(now, tag, s.notes.mapTo(HashSet()) { it.path.relativePath.lowercase() })
        val note = MirrorNote(path, "", "", System.currentTimeMillis())
        val session = EditSession(path, EditStore.newId(), null, false, "", "", TextFieldState(""), isNew = true)
        _state.update { it.opened(note).copy(open = OpenNote(note, "", editable = true, pending = EditState.DRAFT), edit = session, editPreview = null, error = null) }
        watchDraft(session)
        offerTemplates(session)
    }

    // Templates (M9-05, ADR 0024): written on the desktop, only read here.

    private fun templateLanguage(): TemplateLanguage =
        if (app.resources.configuration.locales[0].language == "sk") TemplateLanguage.SLOVAK else TemplateLanguage.ENGLISH

    /**
     * After a new note or a change of the tag while typing: a blank note takes the tag's only template at once,
     * otherwise the templates are offered above the editor. A note with text is never changed without a choice.
     */
    private fun offerTemplates(session: EditSession) {
        val tag = session.note.tag
        viewModelScope.launch {
            val names = if (tag == null) emptyList() else withContext(Dispatchers.IO) { runCatching { app.mirror.templates(tag) }.getOrDefault(emptyList()) }
            if (_state.value.edit !== session || session.note.tag != tag) return@launch
            when {
                names.size == 1 && session.isBlank -> putTemplate(session, tag!!, names[0])
                names.isNotEmpty() -> _state.update { it.copy(templateOffer = names) }
                else -> {
                    // The template of the tag the note had before, untouched: the new tag has none, the note is empty again.
                    if (session.templateText != null && session.isBlank) session.field.edit { replace(0, length, "") }
                    session.templateText = null
                    _state.update { it.copy(templateOffer = emptyList()) }
                }
            }
        }
    }

    override fun applyTemplate(name: String) {
        val session = _state.value.edit ?: return
        val tag = session.note.tag ?: return
        viewModelScope.launch { putTemplate(session, tag, name) }
    }

    override fun dismissTemplates() = _state.update { it.copy(templateOffer = emptyList()) }

    /** Fills the template in and puts it into the editor: as the note's text when it is blank, at the caret otherwise. */
    private suspend fun putTemplate(session: EditSession, tag: String, name: String) {
        _state.update { it.copy(templateOffer = emptyList()) }
        val language = templateLanguage()
        val now = java.time.LocalDateTime.now()
        val filled = withContext(Dispatchers.IO) { runCatching { TemplateFill.fill(app.mirror, tag, name, now, language) }.getOrNull() } ?: return
        if (_state.value.edit !== session || session.note.tag != tag) return
        if (session.isBlank) {
            session.templateText = filled.text
            session.field.edit {
                replace(0, length, filled.text)
                selection = TextRange(filled.caret.coerceIn(0, length))
            }
        } else {
            session.field.edit {
                val start = selection.min
                replace(start, selection.max, filled.text)
                selection = TextRange((start + filled.caret).coerceIn(0, length))
            }
        }
    }

    private fun watchDraft(session: EditSession) {
        draftJob?.cancel()
        draftJob = viewModelScope.launch {
            // What is typed is put away a moment after the last key – not on every key.
            snapshotFlow { session.field.text.toString() }.drop(1).collectLatest { text ->
                if (text == session.templateText) return@collectLatest // only its template: nothing of the user's to keep yet
                delay(DRAFT_DELAY_MS)
                withContext(Dispatchers.IO) { runCatching { keep(session, text, EditState.DRAFT) } }
            }
        }
    }

    // Editing (ADR 0018).

    /** Opens the editor on the open note: on its text in the copy, or on a draft left from before. */
    override fun startEdit() {
        val open = _state.value.open ?: return
        if (_state.value.edit != null || !open.editable) return
        viewModelScope.launch {
            val session = withContext(Dispatchers.IO) {
                val version = app.mirror.version(open.note.path)
                if (version == null) {
                    // Not in the copy: a note written on the phone and not sent yet goes on from its own text.
                    var unsent = unsentAt(open.note.path) ?: return@withContext null
                    if (unsent.state == EditState.READY) unsent = app.edits.update(unsent, state = EditState.DRAFT)
                    return@withContext EditSession(open.note.path, unsent.itemId, null, false, "", unsent.text, TextFieldState(unsent.text), isNew = true)
                }
                val file = app.mirror.read(open.note.path) ?: return@withContext null
                var pending = app.edits.find(version.itemId)
                // A conflict is decided first; it is not written over by typing on.
                if (pending?.state == EditState.CONFLICT) return@withContext null
                // An edit not sent yet goes on as a draft: the worker must not send half of what is being typed.
                if (pending?.state == EditState.READY) pending = app.edits.update(pending, state = EditState.DRAFT)
                val editable = NoteContent.forEditing(file)
                val text = pending?.text ?: editable.text
                EditSession(
                    open.note.path, version.itemId, pending?.baseTag ?: version.contentTag, pending?.crlf ?: editable.crlf,
                    editable.text, text, TextFieldState(text),
                )
            } ?: return@launch
            _state.update { if (it.open?.note?.path == session.note && it.edit == null) it.copy(edit = session) else it }
            if (_state.value.edit !== session) return@launch
            watchDraft(session)
        }
    }

    /**
     * RAW | FORMATTED while editing, as on the desktop – only that FORMATTED here is to look at: the typed text as
     * it will read. The editor, its caret and the draft stay as they are, and nothing is sent.
     */
    override fun setEditPreview(formatted: Boolean) {
        val session = _state.value.edit ?: return
        if (!formatted) return _state.update { it.copy(editPreview = null) }
        val text = session.field.text.toString()
        viewModelScope.launch {
            val markdown = withContext(Dispatchers.IO) { prepare(session.note, NoteText.body(text)) }
            _state.update { if (it.edit === session) it.copy(editPreview = markdown) else it }
        }
    }

    // A picture of the note, whole (M12-19).

    /**
     * What the mark on a conflict copy means, and what the two versions differ in: OneDrive on a computer kept two
     * versions of a note that was changed in two places before they met, and named one of them after that
     * computer. Only shown – the phone removes no note; that is done on the computer.
     */
    override fun explainConflictCopy(note: MirrorNote) = showCopy(note, null)

    private fun showCopy(note: MirrorNote, message: String?) {
        val name = note.path.name ?: return
        val marker = name.conflictMarker ?: return
        val originalName = name.copy(conflictMarker = null).fileName
        val originalPath = note.path.relativePath.substringBeforeLast('/', "").let { if (it.isEmpty()) originalName else "$it/$originalName" }
        val original = _state.value.notes.firstOrNull { it.path.relativePath.equals(originalPath, ignoreCase = true) }
        viewModelScope.launch {
            val lines = if (original == null) null else withContext(Dispatchers.IO) {
                runCatching {
                    val copy = app.mirror.read(note.path)?.let { NoteContent.forEditing(it).text } ?: return@runCatching null
                    val other = app.mirror.read(original.path)?.let { NoteContent.forEditing(it).text } ?: return@runCatching null
                    if (copy == other) emptyList() else LineDiff.compact(LineDiff.diff(copy, other))
                }.getOrNull()
            }
            // An edit of either file waiting on the phone stands in the way of every way out: it is named here,
            // with the way to it – an unfinished merge excepted, which the ways out deal with themselves.
            val waiting = withContext(Dispatchers.IO) {
                runCatching {
                    fun edit(of: MirrorNote?) = of?.let { app.mirror.version(it.path) }?.let { app.edits.find(it.itemId) }
                    val ofNote = edit(original)?.takeIf { !(it.state == EditState.DRAFT && LineDiff.hasMarkers(it.text)) }
                    val found = ofNote ?: edit(note)
                    found?.let { WaitingEdit(onCopy = ofNote == null, it.state, if (it.state == EditState.READY) app.editDelivery.lastError else null) }
                }.getOrNull()
            }
            _state.update { it.copy(copyConflict = CopyConflictView(note, original, marker, originalName, lines, message = message, waiting = waiting)) }
        }
    }

    override fun closeCopyConflict() = _state.update { it.copy(copyConflict = null) }

    /**
     * Goes to the edit that stands in the way of the conflict copy shown: a conflict of that edit is laid out to be
     * decided, a draft opens in the editor, and an edit that only was not sent yet is sent now – what refuses it is
     * then said.
     */
    override fun openWaitingEdit() {
        val shown = _state.value.copyConflict ?: return
        val waiting = shown.waiting ?: return
        val target = (if (waiting.onCopy) shown.copy else shown.original) ?: return
        goToEdit(target, waiting.state)
    }

    /** From the list in Settings: goes to what waits – an edit as [goToEdit] does, a conflict copy to its screen. */
    override fun openWaiting(item: WaitingItem) {
        _state.update { if (it.screen == Screen.SETTINGS) it.copy(screen = Screen.NOTES) else it }
        when (item.kind) {
            WaitingKind.COPY -> explainConflictCopy(item.note)
            WaitingKind.CONFLICT -> goToEdit(item.note, EditState.CONFLICT)
            WaitingKind.UNSENT -> goToEdit(item.note, EditState.READY)
            WaitingKind.DRAFT -> goToEdit(item.note, EditState.DRAFT)
        }
    }

    private fun goToEdit(target: MirrorNote, edit: EditState) {
        _state.update { it.opened(target).copy(copyConflict = null, fullNote = true) }
        load(target)
        when (edit) {
            EditState.CONFLICT -> openConflict()
            EditState.DRAFT -> viewModelScope.launch {
                // The note's text has to be there before the editor opens on it.
                withTimeoutOrNull(3_000) { state.first { it.open?.note?.path == target.path && it.open.markdown != null } }
                startEdit()
            }
            EditState.READY -> viewModelScope.launch { if (sendEdits()) openConflict() }
        }
    }

    /**
     * The merge by hand is finished – the note holds what was made of the two versions – so the copy it was merged
     * from has done its part: it goes to the notes' trash, which is what "merge" was chosen for. Only once OneDrive
     * has the merged note; while it waits on the phone, or when the copy cannot be moved, the copy is shown with
     * the reason instead and stays where it is.
     */
    private suspend fun putAwayMerged(copy: MirrorNote, note: NotePath) {
        val result = withContext(Dispatchers.IO) {
            runCatching {
                if (app.edits.all().any { it.path.equals(note.relativePath, ignoreCase = true) }) null else app.conflictCopies.trash(copy.path)
            }.getOrElse { ConflictCopies.Result.Failed(it.message ?: it.javaClass.simpleName) }
        }
        loadNotes()
        if (result is ConflictCopies.Result.Moved) return
        val why = when (result) {
            null -> app.getString(R.string.conflict_copy_merge_waiting)
            ConflictCopies.Result.Offline -> app.getString(R.string.conflict_copy_offline)
            ConflictCopies.Result.Changed -> app.getString(R.string.conflict_copy_changed)
            ConflictCopies.Result.Waiting -> app.getString(R.string.conflict_copy_waiting)
            is ConflictCopies.Result.Failed -> app.getString(R.string.conflict_copy_failed, result.message)
            else -> app.getString(R.string.conflict_copy_not_possible)
        }
        _state.value.notes.firstOrNull { it.path == copy.path }?.let { showCopy(it, why) }
    }

    /**
     * One of the ways out of the conflict copy that is shown ([ConflictCopies]): its text into the note, both
     * versions into the editor, the copy as a note of its own, or the copy into the notes' trash. Each on this
     * explicit word only; what could not be done is said on the screen and nothing is changed.
     */
    override fun resolveCopyConflict(choice: CopyChoice) {
        val shown = _state.value.copyConflict ?: return
        if (shown.busy) return
        val original = shown.original
        if (original == null && (choice == CopyChoice.USE_COPY || choice == CopyChoice.BY_HAND)) return
        _state.update { it.copy(copyConflict = shown.copy(busy = true, message = null)) }
        viewModelScope.launch {
            if (choice == CopyChoice.BY_HAND) {
                val ready = withContext(Dispatchers.IO) {
                    runCatching {
                        app.conflictCopies.mergeDraft(shown.copy.path, original!!.path, app.getString(R.string.conflict_copy_marker_note), app.getString(R.string.conflict_copy_marker_copy))
                    }.getOrDefault(false)
                }
                if (!ready) {
                    _state.update { s -> s.copy(copyConflict = shown.copy(busy = false, message = app.getString(R.string.conflict_copy_waiting))) }
                    return@launch
                }
                // The editor opens on the note with both versions in it; once it is saved the copy is shown again,
                // to be moved to the trash.
                mergedCopy = shown.copy
                _state.update { s -> s.opened(original!!).copy(open = OpenNote(original, null, editable = true, pending = EditState.DRAFT), copyConflict = null, error = null) }
                loadNotes()
                startEdit()
                return@launch
            }
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    when (choice) {
                        CopyChoice.USE_COPY -> app.conflictCopies.useCopy(shown.copy.path, original!!.path, app.editDelivery)
                        CopyChoice.KEEP_BOTH -> app.conflictCopies.keepAsNote(shown.copy.path)
                        else -> app.conflictCopies.trash(shown.copy.path)
                    }
                }.getOrElse { ConflictCopies.Result.Failed(it.message ?: it.javaClass.simpleName) }
            }
            val message = when (result) {
                is ConflictCopies.Result.Moved, is ConflictCopies.Result.Kept -> null
                ConflictCopies.Result.Offline -> app.getString(R.string.conflict_copy_offline)
                ConflictCopies.Result.Changed -> app.getString(R.string.conflict_copy_changed)
                ConflictCopies.Result.NotPossible -> app.getString(R.string.conflict_copy_not_possible)
                ConflictCopies.Result.Waiting -> app.getString(R.string.conflict_copy_waiting)
                is ConflictCopies.Result.Failed -> app.getString(R.string.conflict_copy_failed, result.message)
            }
            if (message != null) {
                // A note written while the copy was not moved is still written: the lists show what is there now.
                loadNotes()
                _state.update { s -> if (s.copyConflict?.copy?.path == shown.copy.path) s.copy(copyConflict = shown.copy(busy = false, message = message)) else s }
                return@launch
            }
            _state.update { it.copy(copyConflict = null, open = it.open?.takeIf { o -> o.note.path != shown.copy.path }) }
            loadNotes()
            // What is shown next: the copy under its new name when it was kept, otherwise the note.
            val next = (result as? ConflictCopies.Result.Kept)?.path ?: original?.path?.relativePath
            _state.value.notes.firstOrNull { it.path.relativePath.equals(next, ignoreCase = true) }?.let { note ->
                _state.update { it.opened(note) }
                load(note)
            }
        }
    }

    /** The task button of the editor: the caret's line becomes a task – or, being one, is ticked and unticked. */
    override fun insertTask() {
        val field = _state.value.edit?.field ?: return
        val edit = io.github.vlko.wolfmark.core.MarkdownEditing.toggleTask(field.text.toString(), field.selection.min)
        field.edit {
            replace(edit.start, edit.start + edit.length, edit.insert)
            selection = androidx.compose.ui.text.TextRange(edit.selectionStart, edit.selectionStart + edit.selectionLength)
        }
    }

    // Tasks (M12-22, M12-09).

    /**
     * A task ticked, or unticked, by a tap – in the reader or in the list of open tasks. The note reads so at once;
     * OneDrive gets it like any edit, now or when there is a connection.
     */
    override fun toggleTask(note: MirrorNote, key: String, occurrence: Int) {
        if (_state.value.edit != null) return
        viewModelScope.launch {
            val changed = withContext(Dispatchers.IO) { runCatching { app.editDelivery.toggleTask(note.path, key, occurrence) }.getOrDefault(false) }
            if (!changed) return@launch
            loadNotes()
            _state.value.open?.takeIf { it.note.path == note.path }?.let { load(it.note) }
            sendEdits()
        }
    }

    override fun setTasksOnly(on: Boolean) {
        _state.update { it.copy(tasksOnly = on) }
        if (on) viewModelScope.launch { loadNotes() }
    }

    // Pictures while editing (M12-23).

    override fun cameraTarget(): android.net.Uri? = runCatching {
        val file = java.io.File(app.cacheDir, "camera/photo.jpg")
        file.parentFile?.mkdirs()
        file.delete()
        androidx.core.content.FileProvider.getUriForFile(app, app.packageName + FILES_AUTHORITY, file)
    }.getOrNull()

    /**
     * Puts a picture – from the gallery or just taken – into the note being edited: the file waits beside the edit
     * until OneDrive has it (`EditDelivery`), the text gets its link on a line of its own where the caret is.
     */
    override fun insertPicture(uri: android.net.Uri) {
        val session = _state.value.edit ?: return
        viewModelScope.launch {
            val name = withContext(Dispatchers.IO) {
                runCatching {
                    val known = ShareDelivery.extensionFor(app.contentResolver.getType(uri))
                    val now = java.time.LocalTime.now()
                    val target = app.edits.newPicture(session.itemId, now.hour, now.minute, known ?: "jpg")
                    if (Pictures.copy(app.contentResolver, uri, known != null, target)) target.name else null.also { target.delete() }
                }.getOrNull()
            }
            if (name == null) {
                _state.update { it.copy(error = app.getString(R.string.picture_failed)) }
                return@launch
            }
            if (_state.value.edit !== session) return@launch
            session.field.edit {
                val at = selection.max
                val before = if (at > 0 && asCharSequence()[at - 1] != '\n') "\n" else ""
                val after = if (at < length && asCharSequence()[at] == '\n') "" else "\n"
                replace(selection.min, at, "$before![](${NotePath.ASSETS}/$name)$after")
            }
        }
    }

    /** Hands the open note to another app: its text, or the `.md` file itself. Nothing of the notes changes. */
    override fun shareNote(asFile: Boolean) {
        val open = _state.value.open ?: return
        viewModelScope.launch {
            val send = withContext(Dispatchers.IO) {
                runCatching {
                    val path = open.note.path
                    val pending = app.mirror.version(path)?.let { app.edits.find(it.itemId) }?.takeIf { it.state == EditState.READY }
                    val text = unsentAt(path)?.text ?: pending?.text ?: app.mirror.read(path) ?: return@runCatching null
                    val intent = android.content.Intent(android.content.Intent.ACTION_SEND).putExtra(android.content.Intent.EXTRA_SUBJECT, open.note.title)
                    if (asFile) {
                        val file = java.io.File(app.cacheDir, "shared/${path.fileName}")
                        file.parentFile?.mkdirs()
                        file.writeText(text)
                        val shared = androidx.core.content.FileProvider.getUriForFile(app, app.packageName + FILES_AUTHORITY, file)
                        intent.setType("text/markdown").putExtra(android.content.Intent.EXTRA_STREAM, shared)
                            .addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION)
                        intent.clipData = android.content.ClipData.newRawUri(null, shared)
                    } else {
                        intent.setType("text/plain").putExtra(android.content.Intent.EXTRA_TEXT, NoteText.body(text))
                    }
                    intent
                }.getOrNull()
            } ?: return@launch
            runCatching { app.startActivity(android.content.Intent.createChooser(send, null).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)) }
        }
    }

    override fun openImage(link: String) = _state.update { it.copy(image = link) }

    override fun closeImage() = _state.update { it.copy(image = null) }

    // The tag of the open note (M12-17).

    override fun openTagPicker() = _state.update { s ->
        if (s.open?.let { it.editable && it.note.path.isStandard } == true) s.copy(tagPicker = true, tagMessage = null, error = null) else s
    }

    override fun closeTagPicker() = _state.update { if (it.tagBusy) it else it.copy(tagPicker = false, tagMessage = null) }

    /**
     * Another tag for the open note: its file is renamed in OneDrive, now – there is no waiting list for this, so
     * without a connection it says so and changes nothing. What is being typed stays in the editor and goes on
     * under the new name.
     */
    override fun changeTag(tag: String?) {
        val open = _state.value.open ?: return
        if (_state.value.tagBusy) return
        val before = open.note.path
        val session = _state.value.edit?.takeIf { it.note == before }
        if (session?.isNew == true || before.relativePath.lowercase() in _state.value.unsent) {
            retagUnsent(before, tag, session)
            return
        }
        if (!Net.of(app).internet) {
            // Said where the tap was: the list stays, with the reason in it.
            _state.update { it.copy(tagMessage = app.getString(R.string.tag_needs_connection)) }
            return
        }
        _state.update { it.copy(tagBusy = true, tagMessage = null, error = null) }
        viewModelScope.launch {
            val result = withContext(Dispatchers.IO) { runCatching { app.retag.retag(before, tag) }.getOrElse { NoteRetag.Result.Failed(it.message ?: it.javaClass.simpleName) } }
            val problem = when (result) {
                is NoteRetag.Result.Renamed -> {
                    _state.value.edit?.takeIf { it.note == before }?.let {
                        it.note = result.path
                        if (!before.tag.equals(result.path.tag, ignoreCase = true)) offerTemplates(it) // typing: the new tag's templates
                    }
                    _state.update { s ->
                        s.copy(open = s.open?.takeIf { it.note.path == before }?.let { it.copy(note = it.note.copy(path = result.path)) } ?: s.open)
                    }
                    null
                }
                NoteRetag.Result.Unchanged -> null
                NoteRetag.Result.Offline -> app.getString(R.string.tag_needs_connection)
                NoteRetag.Result.NotPossible -> app.getString(R.string.tag_not_possible)
                is NoteRetag.Result.Failed -> app.getString(R.string.tag_failed, result.message)
            }
            // Changed: the list closes. Not changed: it stays and says why.
            _state.update { it.copy(tagBusy = false, tagPicker = problem != null, tagMessage = problem) }
            if (result is NoteRetag.Result.Renamed) loadNotes()
        }
    }

    /**
     * A note that OneDrive does not have yet has no file to rename: its tag is only the name it will get, so it is
     * changed here, with or without a connection.
     */
    private fun retagUnsent(before: NotePath, tag: String?, session: EditSession?) {
        val name = before.name ?: return
        val target = runCatching { name.withTag(tag) }.getOrNull() ?: return
        val path = NotePath.parse(before.relativePath.substringBeforeLast('/') + "/" + target.fileName) ?: return
        session?.note = path
        _state.update { s ->
            s.copy(tagPicker = false, tagMessage = null, open = s.open?.takeIf { it.note.path == before }?.let { it.copy(note = it.note.copy(path = path)) } ?: s.open)
        }
        viewModelScope.launch {
            withContext(Dispatchers.IO) { runCatching { unsentAt(before)?.let { app.edits.moved(it, path.relativePath) } } }
            if (session == null) loadNotes() else if (!before.tag.equals(path.tag, ignoreCase = true)) offerTemplates(session)
        }
    }

    // Conflicts (M12-15).

    /** Shows the conflict of the open note, or the oldest one waiting. */
    override fun openConflict() {
        finishEdit()
        val openPath = _state.value.open?.note?.path?.relativePath
        viewModelScope.launch {
            val view = withContext(Dispatchers.IO) {
                val waiting = app.edits.all().filter { it.state == EditState.CONFLICT }
                (waiting.firstOrNull { it.path.equals(openPath, ignoreCase = true) } ?: waiting.firstOrNull())?.let(::conflictView)
            }
            _state.update { it.copy(conflict = view, error = null) }
        }
    }

    private fun conflictView(edit: PendingEdit, message: String? = null): ConflictView {
        val theirs = edit.remoteText
        val lines = if (theirs == null) edit.text.split('\n').map { DiffLine(DiffKind.MINE, it) } else LineDiff.compact(LineDiff.diff(edit.text, theirs))
        return ConflictView(edit.itemId, edit.path, lines, theirs == null, message = message)
    }

    /** Later: the edit stays on the phone as it is. */
    override fun closeConflict() = _state.update { it.copy(conflict = null) }

    override fun resolveConflict(choice: ConflictChoice) {
        val shown = _state.value.conflict ?: return
        if (shown.busy) return
        if (choice == ConflictChoice.BY_HAND) return mergeByHand(shown)
        _state.update { it.copy(conflict = shown.copy(busy = true, message = null)) }
        viewModelScope.launch {
            val next = withContext(Dispatchers.IO) {
                val edit = app.edits.find(shown.itemId)?.takeIf { it.state == EditState.CONFLICT } ?: return@withContext null
                val outcome = runCatching {
                    when (choice) {
                        ConflictChoice.MINE -> app.editDelivery.keepMine(edit)
                        ConflictChoice.BOTH -> app.editDelivery.keepBoth(edit)
                        ConflictChoice.THEIRS -> EditDelivery.Outcome.SAVED.also { app.editDelivery.takeTheirs(edit) }
                    }
                }.getOrDefault(EditDelivery.Outcome.RETRY_LATER)
                when (outcome) {
                    EditDelivery.Outcome.SAVED -> null
                    // It changed again while the first difference was being read: the new one is shown.
                    EditDelivery.Outcome.CONFLICT -> app.edits.find(shown.itemId)?.let { conflictView(it, app.getString(R.string.conflict_changed_again)) }
                    EditDelivery.Outcome.RETRY_LATER ->
                        shown.copy(busy = false, message = app.getString(R.string.conflict_offline, app.editDelivery.lastError ?: app.getString(R.string.conflict_no_connection)))
                }
            }
            _state.update { it.copy(conflict = next) }
            if (next == null) {
                loadNotes()
                _state.value.open?.let { load(it.note) }
                // "Both" made a new note: it comes with the next look at OneDrive.
                if (choice == ConflictChoice.BOTH) refresh()
            }
        }
    }

    /**
     * The conflict is put right by hand: the edit becomes a draft that holds both versions, based on the version of
     * OneDrive that was shown, and the editor opens on it. Nothing is sent while the markers are in the text.
     */
    private fun mergeByHand(shown: ConflictView) {
        if (shown.remoteMissing) return
        viewModelScope.launch {
            val ready = withContext(Dispatchers.IO) {
                runCatching {
                    val edit = app.edits.find(shown.itemId)?.takeIf { it.state == EditState.CONFLICT } ?: return@runCatching false
                    val theirs = edit.remoteText ?: return@runCatching false
                    val merged = LineDiff.merged(edit.text, theirs, app.getString(R.string.conflict_marker_mine), app.getString(R.string.conflict_marker_theirs))
                    app.edits.put(edit.path, edit.itemId, edit.remoteTag, merged, edit.crlf, EditState.DRAFT)
                    true
                }.getOrDefault(false)
            }
            if (!ready) {
                _state.update { it.copy(conflict = it.conflict?.copy(message = app.getString(R.string.conflict_gone))) }
                return@launch
            }
            val note = _state.value.notes.firstOrNull { it.path.relativePath.equals(shown.path, ignoreCase = true) }
            _state.update { s ->
                val opened = if (note != null) s.opened(note).copy(open = OpenNote(note, s.open?.takeIf { it.note.path == note.path }?.markdown, editable = true, pending = EditState.DRAFT)) else s
                opened.copy(conflict = null, error = null)
            }
            loadNotes()
            if (note != null) startEdit()
        }
    }

    /** True when [note] is the note the conflict copy [copy] belongs to – the one its merge was opened on. */
    private fun mergedInto(copy: MirrorNote, note: NotePath): Boolean {
        val name = copy.path.name ?: return false
        val original = copy.path.relativePath.substringBeforeLast('/') + "/" + name.copy(conflictMarker = null).fileName
        return note.relativePath.equals(original, ignoreCase = true)
    }

    private fun keep(session: EditSession, text: String, state: EditState, baseTag: String? = session.baseTag) =
        if (session.isNew) app.edits.putNew(session.note.relativePath, text, state, session.itemId)
        else app.edits.put(session.note.relativePath, session.itemId, baseTag, text, session.crlf, state)

    /**
     * Leaves the editor: the text is kept as an edit to be sent and the note reads as edited at once. The same text
     * as before is no edit at all. Called by "done", by Back, and whenever the app moves to another note or screen.
     */
    override fun finishEdit() {
        val session = _state.value.edit ?: return
        draftJob?.cancel()
        val text = session.field.text.toString()
        _state.update { it.copy(edit = null, editPreview = null, templateOffer = emptyList()) }
        viewModelScope.launch {
            var unfinished = false
            val send = withContext(Dispatchers.IO) {
                runCatching {
                    if (session.isNew) {
                        // A note nothing was typed into never becomes a file – its template alone is nothing typed.
                        if (text.isBlank() || text == session.templateText) {
                            app.edits.find(session.itemId)?.let(app.edits::remove)
                            return@runCatching false
                        }
                        keep(session, text, EditState.READY)
                        return@runCatching true
                    }
                    if (text == session.original) {
                        app.edits.find(session.itemId)?.let(app.edits::remove)
                        return@runCatching false
                    }
                    // A conflict being put right by hand that still has its markers is not finished: it stays a
                    // draft – a note with "<<<<<<<" in it must not reach OneDrive by leaving the editor.
                    if (LineDiff.hasMarkers(text)) {
                        keep(session, text, EditState.DRAFT)
                        unfinished = true
                        return@runCatching false
                    }
                    // The copy may hold the very text this edit began with under a newer tag (the earlier edit of
                    // this note was sent meanwhile): then that version is the base.
                    val now = app.mirror.read(session.note)?.let { NoteContent.forEditing(it).text }
                    val base = if (now == session.started) app.mirror.version(session.note)?.contentTag ?: session.baseTag else session.baseTag
                    keep(session, text, EditState.READY, base)
                    true
                }.getOrDefault(false)
            }
            if (send) {
                // The note reads as edited at once; then OneDrive gets it, and a conflict is shown right away.
                if (session.isNew) loadNotes() // it joins the lists before it is sent
                _state.value.open?.takeIf { it.note.path == session.note }?.let { load(it.note) }
                val conflict = sendEdits()
                val copy = mergedCopy
                if (conflict) openConflict()
                else if (copy != null && mergedInto(copy, session.note)) {
                    mergedCopy = null
                    putAwayMerged(copy, session.note)
                }
            } else {
                // A new note left empty was never a note: whatever was open last is shown again.
                if (session.isNew) _state.update { if (it.open?.note?.path == session.note) it.copy(open = null) else it }
                if (unfinished) _state.update { it.copy(error = app.getString(R.string.conflict_markers_left)) }
                loadNotes()
                _state.value.open?.takeIf { it.note.path == session.note }?.let { load(it.note) }
                // A merge that ended with the note as it was is a merge all the same: the note's version was chosen.
                val copy = mergedCopy
                if (copy != null && mergedInto(copy, session.note)) {
                    mergedCopy = null
                    // Left with the marks still in: said on the copy's screen, where the merge can be gone on with
                    // or another way taken – the line at the bottom is easy to miss.
                    if (unfinished) _state.value.notes.firstOrNull { it.path == copy.path }?.let { showCopy(it, app.getString(R.string.conflict_copy_merge_unfinished)) }
                    else putAwayMerged(copy, session.note)
                }
            }
        }
    }

    /**
     * Images of the note are files in OneDrive, not web addresses: each is fetched into the copy (once) and the
     * link is pointed at that file. Links to the web are left alone – the renderer loads nothing from them.
     */
    private fun prepare(note: NotePath, markdown: String): String {
        val links = IMAGE.findAll(markdown).map { it.groupValues[2] }.distinct().toList()
        if (links.isEmpty()) return markdown
        val graph = runCatching { app.graphOrNull() }.getOrNull()
        val files = java.util.concurrent.ConcurrentHashMap<String, java.io.File>()
        // Each picture is found (fetched, the first time) and measured – a note with several, several at a time:
        // the reader then knows every picture's size before it draws the first one.
        val work = { link: String ->
            // A picture put in on the phone and not sent yet is shown from where it waits.
            val file = runCatching { app.edits.picture(note.relativePath, link) ?: app.mirror.asset(graph, note, link) }.getOrNull()
            if (file != null) {
                files[link] = file
                PictureSizes.measure(android.net.Uri.fromFile(file).toString())
            }
        }
        if (links.size == 1) {
            work(links[0])
        } else {
            val pool = java.util.concurrent.Executors.newFixedThreadPool(minOf(PICTURES_AT_A_TIME, links.size))
            try {
                pool.invokeAll(links.map { link -> java.util.concurrent.Callable { work(link) } })
            } finally {
                pool.shutdown()
            }
        }
        return IMAGE.replace(markdown) { match ->
            val file = files[match.groupValues[2]]
            if (file == null) match.value else "![${match.groupValues[1]}](${android.net.Uri.fromFile(file)})"
        }
    }

    // The notes folder.
    override fun chooseFolder() {
        finishEdit()
        _state.update { it.copy(screen = Screen.FOLDER) }
        browse(app.vault.substringBeforeLast('/', ""))
    }

    override fun browse(path: String) {
        viewModelScope.launch {
            _state.update { it.copy(picker = FolderPicker(path, null, true), error = null) }
            val result = withContext(Dispatchers.IO) {
                runCatching { app.graph().children(path).orEmpty().filter { it.isFolder && !it.name.startsWith(".") }.map { it.name }.sorted() }
            }
            _state.update {
                it.copy(
                    picker = FolderPicker(path, result.getOrNull(), false),
                    error = result.exceptionOrNull()?.let { e -> app.getString(R.string.sync_failed, e.message ?: e.javaClass.simpleName) },
                )
            }
        }
    }

    override fun useFolder(path: String) {
        if (path.isEmpty()) return
        finishEdit()
        viewModelScope.launch {
            syncJob?.cancel()
            app.vault = path
            app.devicesRefreshedAt = 0
            _state.update { it.copy(vault = app.vault, notes = emptyList(), tags = emptyList(), tagFilter = null, open = null, calendar = CalendarModel(emptyList())) }
            showNotes()
        }
    }

    override fun cancelFolder() {
        if (app.vaultConfirmed) _state.update { it.copy(screen = Screen.NOTES) }
    }

    companion object {
        /** After the package name: the authority of the provider that lends out a camera target and a shared note. */
        const val FILES_AUTHORITY = ".files"
        /** Notes of other days changed on the shown one that get an event on the day page. */
        const val MAX_CHANGED_ELSEWHERE = 20
        const val MIN_TEXT_SCALE = 0.7f
        const val MAX_TEXT_SCALE = 2.5f
        private const val DRAFT_DELAY_MS = 1000L
        private const val PICTURES_AT_A_TIME = 4
        private val IMAGE = Regex("""!\[([^\]]*)]\(([^)\s]+)[^)]*\)""")

        /** When a note was last changed, on this phone's clock. */
        fun MirrorNote.modifiedTime(): LocalTime = Instant.ofEpochMilli(modifiedMs).atZone(ZoneId.systemDefault()).toLocalTime()

        fun MirrorNote.modifiedDay(): LocalDate = Instant.ofEpochMilli(modifiedMs).atZone(ZoneId.systemDefault()).toLocalDate()
    }
}
