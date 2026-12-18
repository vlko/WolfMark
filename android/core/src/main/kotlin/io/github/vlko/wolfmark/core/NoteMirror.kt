package io.github.vlko.wolfmark.core

import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

/** A note in the phone's copy. */
data class MirrorNote(
    val path: NotePath,
    val title: String,
    val preview: String,
    val modifiedMs: Long,
    val openTasks: Int = 0,
    val doneTasks: Int = 0,
) {
    /** The note's day: from its folder, or (a note outside the day folders) when it was last changed. */
    fun day(zone: ZoneId = ZoneId.systemDefault()): LocalDate =
        path.date ?: Instant.ofEpochMilli(modifiedMs).atZone(zone).toLocalDate()

    fun time(zone: ZoneId = ZoneId.systemDefault()): LocalTime =
        path.name?.let { LocalTime.of(it.hour, it.minute, it.second) }
            ?: Instant.ofEpochMilli(modifiedMs).atZone(zone).toLocalTime()
}

/** The version of a note the copy holds: what an edit made on the phone is based on. */
class NoteVersion(val itemId: String, val contentTag: String?)

/**
 * A copy of the notes on the phone as they are in OneDrive, kept current through OneDrive's change feed: the first run lists
 * everything, later runs only what changed. Notes can then be read without a connection. The copy is only a cache –
 * deleting [root] loses nothing. Text being edited on the phone is never kept here (`EditStore`): the change feed
 * overwrites this copy freely.
 */
class NoteMirror(private val root: File) {
    private class Entry(
        val id: String, var path: String, var tag: String?, var modifiedMs: Long, var title: String, var preview: String,
        /** Negative = not counted yet (a copy made by an older version): counted from the file on first use. */
        var openTasks: Int = -1, var doneTasks: Int = 0,
    )

    private val stateFile = File(root, "mirror.json")
    private val notesDir = File(root, "notes")
    private val tagsFile = File(root, "tags.json")
    private var tagsTag: String? = null
    private var tagsChecked = false
    private val templatesDir = File(root, "templates")
    private val templateTags = HashMap<String, String>() // "tag/name.md" -> the content tag of the copy here
    private val templateIds = HashSet<String>() // the templates, their tags' folders and the folder of them all
    private var templatesChecked = false
    private var vault: String? = null
    private var deltaLink: String? = null
    private val folders = HashMap<String, String>()
    private val entries = HashMap<String, Entry>()
    private val syncLock = Any()

    init {
        load()
    }

    @Synchronized
    fun notes(): List<MirrorNote> =
        entries.values.mapNotNull { e ->
            if (e.openTasks < 0) countTasks(e)
            NotePath.parse(e.path)?.let { MirrorNote(it, e.title, e.preview, e.modifiedMs, e.openTasks, e.doneTasks) }
        }
            .sortedWith(compareByDescending<MirrorNote> { it.day() }.thenByDescending { it.time() }.thenBy { it.path.relativePath })

    private fun countTasks(entry: Entry) {
        val text = runCatching { resolve(entry.path)?.takeIf { it.isFile }?.readBytes()?.let(::decode) }.getOrNull()
        val summary = text?.let(NoteText::summarize)
        entry.openTasks = summary?.openTasks ?: 0
        entry.doneTasks = summary?.doneTasks ?: 0
    }

    /** The text of the notes' `.wolfmark/tags.json` (tag colours chosen on the desktop); null when there is none. */
    fun tagsJson(): String? = runCatching { tagsFile.takeIf { it.isFile }?.readText() }.getOrNull()

    /**
     * The names of the templates the desktop keeps for [tag] (`.wolfmark/templates/<tag>/<name>.md`, M9-05), in
     * alphabetical order. The phone only reads them.
     */
    @Synchronized
    fun templates(tag: String): List<String> =
        templateFolder(tag)?.listFiles()?.filter { it.isFile && it.name.endsWith(".md", ignoreCase = true) }
            ?.map { it.name.dropLast(3) }?.sortedBy { it.lowercase() } ?: emptyList()

    /** The text of a template of [tag]; null when the copy has none of that name. */
    @Synchronized
    fun template(tag: String, name: String): String? =
        templateFolder(tag)?.listFiles()?.firstOrNull { it.isFile && it.name.equals("$name.md", ignoreCase = true) }
            ?.let { runCatching { decode(it.readBytes()).replace("\r\n", "\n") }.getOrNull() }

    private fun templateFolder(tag: String): File? =
        if (TagName.isValid(tag)) templatesDir.listFiles()?.firstOrNull { it.isDirectory && it.name.equals(tag, ignoreCase = true) } else null

    /**
     * Templates are few and small, so they are not followed change by change: when the change feed mentions
     * anything under their folder (or the copy has never looked), the folder is listed again and what is new or
     * changed is fetched; what is gone from OneDrive goes from the copy.
     */
    private fun refreshTemplates(graph: GraphClient, folder: String) {
        val listed = HashMap<String, DriveItem>()
        val ids = HashSet<String>()
        val tags = graph.children("$folder/$TEMPLATES") ?: emptyList()
        graph.itemAt("$folder/$TEMPLATES")?.let { ids += it.id }
        for (tag in tags) {
            if (!tag.isFolder || !TagName.isValid(tag.name)) continue
            ids += tag.id
            for (file in graph.children("$folder/$TEMPLATES/${tag.name}") ?: emptyList()) {
                if (file.isFolder || !file.name.endsWith(".md", ignoreCase = true) || file.name.startsWith(".")) continue
                if (ExternalName.clean(file.name)?.equals(file.name, ignoreCase = true) != true) continue // not a name the desktop gives
                listed["${tag.name}/${file.name}"] = file
                ids += file.id
            }
        }

        val fetched = HashMap<String, ByteArray>()
        for ((path, item) in listed) {
            val known = synchronized(this) { templateTags[path] }
            if (known != null && known == item.contentTag && File(templatesDir, path).isFile) continue
            graph.downloadItem(item.id)?.let { fetched[path] = it }
        }

        synchronized(this) {
            for ((path, bytes) in fetched) {
                writeAtomically(File(templatesDir, path), bytes)
                listed[path]?.contentTag?.let { templateTags[path] = it }
            }
            templatesDir.listFiles()?.forEach { tagDir ->
                tagDir.listFiles()?.forEach { file ->
                    if ("${tagDir.name}/${file.name}" !in listed) file.delete()
                }
                if (tagDir.isDirectory && tagDir.listFiles().isNullOrEmpty()) tagDir.delete()
            }
            templateTags.keys.retainAll(listed.keys)
            templateIds.clear()
            templateIds += ids
            templatesChecked = true
            save()
        }
    }

    /** The note's text from the copy, without a byte order mark; null when it is not there. */
    fun read(note: NotePath): String? =
        resolve(note.relativePath)?.takeIf { it.isFile }?.readBytes()?.let(::decode)

    /** Which version of the note the copy holds; null for a note the copy does not have. */
    @Synchronized
    fun version(note: NotePath): NoteVersion? =
        entries.values.firstOrNull { it.path.equals(note.relativePath, ignoreCase = true) }
            ?.takeIf { resolve(it.path)?.isFile == true }
            ?.let { NoteVersion(it.id, it.tag) }

    /**
     * Takes over a version this phone has just written to OneDrive (or found there to be the same as its own): the
     * copy shows it at once, and the change feed, which reports it again, has nothing to download.
     */
    @Synchronized
    fun adopt(item: DriveItem, bytes: ByteArray, nowMs: Long = System.currentTimeMillis()) {
        val entry = entries[item.id] ?: return // not a note of this copy (any more): the change feed will tell
        val target = resolve(entry.path) ?: return
        writeAtomically(target, bytes)
        val summary = NoteText.summarize(decode(bytes))
        entry.tag = item.contentTag
        entry.modifiedMs = item.modified?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() } ?: nowMs
        entry.title = summary.title.ifEmpty { entry.path.substringAfterLast('/').removeSuffix(".md") }
        entry.preview = summary.preview
        entry.openTasks = summary.openTasks
        entry.doneTasks = summary.doneTasks
        save()
    }

    /**
     * Brings the copy up to date with [vaultPath] in OneDrive. Notes are downloaded a few at a time, the newest
     * first, and [notes] can be read meanwhile – it shows what has arrived so far.
     * @param progress called with the number of notes added, changed or removed so far
     * @return how many notes were added, changed or removed
     */
    fun sync(graph: GraphClient, vaultPath: String, progress: (Int) -> Unit = {}): Int = synchronized(syncLock) {
        val folder = vaultPath.trim('/')
        synchronized(this) { if (!folder.equals(vault, ignoreCase = true)) reset(folder) }
        if (!tagsChecked) {
            // A copy that is already up to date never hears of tags.json through the change feed: ask once.
            val bytes = runCatching { graph.download("$folder/$TAGS") }.getOrNull()
            synchronized(this) {
                if (bytes != null) writeAtomically(tagsFile, bytes)
                tagsChecked = true
                save()
            }
        }
        val changed = try {
            run(graph, folder, progress)
        } catch (_: DeltaExpiredException) {
            synchronized(this) { reset(folder) }
            run(graph, folder, progress)
        }
        // After the notes: a new note must not wait for templates, and the feed has just said whether they changed.
        if (!synchronized(this) { templatesChecked }) runCatching { refreshTemplates(graph, folder) }
        changed
    }

    /**
     * One run over the change feed, in two steps. First the whole feed is read – that is only listing, a few
     * requests – and what needs no download (deletions, moves, folders) is written down at once. Then the notes are
     * fetched **newest first** (by the note's day and time), a few side by side, and written down group by group:
     * the notes of today are there after the first seconds, not after everything older. The feed's link is kept
     * only when all of it arrived; an interrupted run repeats the listing, and what is already here is not fetched
     * again ([downloadPath]).
     */
    private fun run(graph: GraphClient, folder: String, progress: (Int) -> Unit): Int {
        var changed = 0
        var link = synchronized(this) { deltaLink }
        val waiting = LinkedHashMap<String, DriveItem>() // by id: the feed may report an item more than once, the last word counts
        var newLink: String?
        while (true) {
            val page = graph.delta(folder, link)
            synchronized(this) {
                for (item in page.items) {
                    if (downloadPath(folder, item) != null) {
                        waiting[item.id] = item
                    } else {
                        waiting.remove(item.id)
                        if (apply(folder, item) { null }) changed++
                    }
                }
                save()
            }
            progress(changed)
            newLink = page.deltaLink
            link = page.nextLink ?: break
        }

        val order = synchronized(this) { waiting.values.sortedWith(compareByDescending { sortKey(folder, it) }) }
        val pool = Executors.newFixedThreadPool(DOWNLOADS)
        try {
            for (group in order.chunked(DOWNLOADS * 2)) {
                // Fetched side by side and only then written down – so the list stays readable while the network is busy.
                val fetched = HashMap<String, ByteArray?>()
                val failure = AtomicReference<Exception?>()
                val arrived = AtomicInteger()
                val before = changed
                group.map { item ->
                    pool.submit {
                        if (failure.get() != null) return@submit
                        try {
                            val relative = synchronized(this) { downloadPath(folder, item) } ?: return@submit
                            val bytes = graph.download("$folder/$relative")
                            synchronized(fetched) { fetched[item.id] = bytes }
                            progress(before + arrived.incrementAndGet())
                        } catch (e: Exception) {
                            failure.compareAndSet(null, e)
                        }
                    }
                }.forEach { it.get() }

                synchronized(this) {
                    for (item in group) {
                        // After a failure the notes that did arrive are still kept; the rest come next time.
                        if (failure.get() != null && item.id !in fetched && downloadPath(folder, item) != null) continue
                        if (apply(folder, item) { fetched[item.id] }) changed++
                    }
                    save()
                }
                failure.get()?.let { throw it }
                progress(changed)
            }
        } finally {
            pool.shutdownNow()
        }

        synchronized(this) {
            // Without a new delta link the old one stays: the next run repeats this stretch, which is harmless.
            newLink?.let { deltaLink = it }
            save()
        }
        return changed
    }

    /**
     * What is fetched first: the tag colours (one small file the whole list is drawn with), then the notes from the
     * newest – by the day and time in a note's path, as the list is ordered, or by its last change for a note
     * outside the day folders.
     */
    private fun sortKey(folder: String, item: DriveItem): Long {
        val relative = relativePath(folder, item) ?: return 0
        if (relative.equals(TAGS, ignoreCase = true)) return Long.MAX_VALUE
        val path = NotePath.parse(relative)
        val date = path?.date
        if (date != null) {
            val name = path.name
            return date.toEpochDay() * 86_400 + (name?.let { it.hour * 3600L + it.minute * 60 + it.second } ?: 0)
        }
        return item.modified?.let { runCatching { Instant.parse(it).epochSecond }.getOrNull() } ?: 0
    }

    /** Where the item sits under the notes folder; null for the folder itself and for what is outside it. */
    private fun relativePath(folder: String, item: DriveItem): String? {
        val parent = item.parentPath ?: return null
        return when {
            parent.equals(folder, ignoreCase = true) -> item.name
            parent.length > folder.length && parent.startsWith("$folder/", ignoreCase = true) ->
                parent.substring(folder.length + 1) + "/" + item.name
            else -> null
        }
    }

    /** The path to download for this change, or null when nothing has to be fetched for it. */
    private fun downloadPath(folder: String, item: DriveItem): String? {
        if (item.deleted || item.isFolder) return null
        val relative = relativePath(folder, item) ?: return null
        if (relative.equals(TAGS, ignoreCase = true)) return relative.takeIf { tagsTag == null || tagsTag != item.contentTag || !tagsFile.isFile }
        if (NotePath.parse(relative) == null) return null
        val target = resolve(relative) ?: return null
        val known = entries[item.id]
        if (known != null && known.tag != null && known.tag == item.contentTag) {
            // Unchanged, or only moved (a tag change on the desktop is a rename): the text is already here.
            if ((known.path == relative && target.isFile) || resolve(known.path)?.isFile == true) return null
        }
        return relative
    }

    private fun apply(folder: String, item: DriveItem, fetched: () -> ByteArray?): Boolean {
        if (item.id in templateIds) templatesChecked = false // a template or its folder changed, moved or went
        if (item.deleted) {
            folders.remove(item.id)?.let { gone ->
                var any = false
                entries.values.filter { it.path.startsWith("$gone/") }.forEach { any = remove(it) || any }
                return any
            }
            return entries[item.id]?.let(::remove) ?: false
        }

        val relative = relativePath(folder, item) ?: return false
        if (relative.equals(TEMPLATES, ignoreCase = true) || relative.startsWith("$TEMPLATES/", ignoreCase = true)) {
            templatesChecked = false // listed again after this run (refreshTemplates)
            if (!item.isFolder) return false
        }
        if (item.isFolder) {
            folders[item.id] = relative
            return false
        }

        if (relative.equals(TAGS, ignoreCase = true)) {
            fetched()?.let { bytes ->
                writeAtomically(tagsFile, bytes)
                tagsTag = item.contentTag
            }
            return false
        }

        val known = entries[item.id]
        if (NotePath.parse(relative) == null) {
            return known?.let(::remove) ?: false // e.g. renamed to something that is not a note
        }

        val target = resolve(relative) ?: return false
        val modified = item.modified?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() } ?: 0L
        if (known != null && known.tag != null && known.tag == item.contentTag) {
            if (known.path == relative && target.isFile) return false
            val old = resolve(known.path)
            if (old != null && old.isFile) {
                target.parentFile?.mkdirs()
                if (old.renameTo(target)) {
                    known.path = relative
                    known.modifiedMs = modified
                    return true
                }
            }
        }

        // Listed but gone by the time it was fetched: deleted in between.
        val bytes = fetched() ?: return known?.let(::remove) ?: false
        target.parentFile?.mkdirs()
        val temp = File(target.path + ".tmp")
        temp.writeBytes(bytes)
        if (!temp.renameTo(target)) {
            target.delete()
            temp.renameTo(target)
        }
        if (known != null && known.path != relative) resolve(known.path)?.delete()
        val summary = NoteText.summarize(decode(bytes))
        entries[item.id] = Entry(
            item.id, relative, item.contentTag, modified, summary.title.ifEmpty { item.name.removeSuffix(".md") }, summary.preview,
            summary.openTasks, summary.doneTasks,
        )
        return true
    }

    /**
     * This phone has just created a note in OneDrive: it is in the copy at once, and the change feed, which reports
     * it again, has nothing to download.
     * @param relativePath the note's path under the notes folder
     */
    @Synchronized
    fun adoptNew(item: DriveItem, relativePath: String, bytes: ByteArray, nowMs: Long = System.currentTimeMillis()) {
        if (item.id.isEmpty() || NotePath.parse(relativePath) == null) return
        val target = resolve(relativePath) ?: return
        writeAtomically(target, bytes)
        val summary = NoteText.summarize(decode(bytes))
        val modified = item.modified?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() } ?: nowMs
        entries[item.id] = Entry(
            item.id, relativePath, item.contentTag, modified, summary.title.ifEmpty { relativePath.substringAfterLast('/').removeSuffix(".md") },
            summary.preview, summary.openTasks, summary.doneTasks,
        )
        save()
    }

    /**
     * This phone has just renamed a note in OneDrive (its tag was changed): the copy follows at once, and the change
     * feed, which reports the rename again, finds it done.
     * @param relativePath the note's new path under the notes folder
     */
    @Synchronized
    fun renamed(itemId: String, relativePath: String) {
        val entry = entries[itemId] ?: return
        if (entry.path == relativePath || NotePath.parse(relativePath) == null) return
        val old = resolve(entry.path)
        val target = resolve(relativePath) ?: return
        if (old != null && old.isFile) {
            target.parentFile?.mkdirs()
            if (!old.renameTo(target)) return // the change feed will bring it
        }
        entry.path = relativePath
        save()
    }

    /** The note with this id is no longer among the notes (a conflict copy moved to the trash): the copy forgets it. */
    @Synchronized
    fun removed(itemId: String) {
        val entry = entries[itemId] ?: return
        if (remove(entry)) save()
    }

    private fun remove(entry: Entry): Boolean {
        resolve(entry.path)?.delete()
        return entries.remove(entry.id) != null
    }

    /**
     * The local file of an image a note links to (`assets/1403-01.png`), downloaded on first use; null for links
     * that are not files beside the notes (web addresses, paths leading out of the notes folder) or are missing.
     */
    fun asset(graph: GraphClient?, note: NotePath, link: String): File? {
        if (link.contains("://") || link.startsWith("/") || link.startsWith("\\") || link.contains(':')) return null
        val relative = normalize(note.relativePath.substringBeforeLast('/', "") + "/" + link.substringBefore('?').substringBefore('#')) ?: return null
        val file = resolve(relative) ?: return null
        if (file.isFile) return file
        val folder = vault ?: return null
        val bytes = runCatching { graph?.download("$folder/$relative") }.getOrNull() ?: return null
        file.parentFile?.mkdirs()
        val temp = File(file.path + ".tmp")
        temp.writeBytes(bytes)
        temp.renameTo(file)
        return file.takeIf { it.isFile }
    }

    private fun normalize(path: String): String? {
        val parts = ArrayList<String>()
        for (segment in path.replace('\\', '/').split('/')) {
            when (segment) {
                "", "." -> Unit
                ".." -> if (parts.isEmpty()) return null else parts.removeAt(parts.lastIndex)
                else -> parts += segment
            }
        }
        return parts.joinToString("/").takeIf { it.isNotEmpty() }
    }

    /** The file for a path inside the copy; null when the path would leave it. */
    private fun resolve(relative: String): File? {
        val clean = normalize(relative) ?: return null
        val file = File(notesDir, clean)
        return file.takeIf { it.canonicalPath.startsWith(notesDir.canonicalPath + File.separator) }
    }

    private companion object {
        /** Notes fetched at the same time: enough to be several times faster, few enough not to be throttled. */
        const val DOWNLOADS = 4
        const val TAGS = ".wolfmark/tags.json"
        const val TEMPLATES = ".wolfmark/templates"
    }

    private fun writeAtomically(file: File, bytes: ByteArray) {
        file.parentFile?.mkdirs()
        val temp = File(file.path + ".tmp")
        temp.writeBytes(bytes)
        if (!temp.renameTo(file)) {
            file.delete()
            temp.renameTo(file)
        }
    }

    private fun decode(bytes: ByteArray): String {
        val bom = bytes.size >= 3 && bytes[0] == 0xEF.toByte() && bytes[1] == 0xBB.toByte() && bytes[2] == 0xBF.toByte()
        return String(bytes, if (bom) 3 else 0, bytes.size - if (bom) 3 else 0, Charsets.UTF_8)
    }

    private fun reset(folder: String) {
        notesDir.deleteRecursively()
        entries.clear()
        folders.clear()
        deltaLink = null
        tagsFile.delete()
        tagsTag = null
        tagsChecked = false
        templatesDir.deleteRecursively()
        templateTags.clear()
        templateIds.clear()
        templatesChecked = false
        vault = folder
        save()
    }

    private fun load() {
        try {
            val o = JSONObject(stateFile.readText())
            vault = o.optString("vault").ifEmpty { null }
            deltaLink = o.optString("deltaLink").ifEmpty { null }
            tagsTag = o.optString("tagsTag").ifEmpty { null }
            tagsChecked = o.optBoolean("tagsChecked")
            templatesChecked = o.optBoolean("templatesChecked")
            o.optJSONObject("templates")?.let { t -> t.keys().forEach { templateTags[it] = t.getString(it) } }
            o.optJSONArray("templateIds")?.let { a -> for (i in 0 until a.length()) templateIds += a.getString(i) }
            o.optJSONObject("folders")?.let { f -> f.keys().forEach { folders[it] = f.getString(it) } }
            val notes = o.optJSONArray("notes") ?: JSONArray()
            for (i in 0 until notes.length()) {
                val n = notes.getJSONObject(i)
                entries[n.getString("id")] = Entry(
                    n.getString("id"), n.getString("path"), n.optString("tag").ifEmpty { null },
                    n.optLong("modified"), n.optString("title"), n.optString("preview"),
                    n.optInt("open", -1), n.optInt("done"),
                )
            }
        } catch (_: Exception) {
            // No state or a damaged one: start over, the notes are downloaded again.
            entries.clear()
            folders.clear()
            deltaLink = null
        }
    }

    private fun save() {
        val o = JSONObject().put("vault", vault ?: "").put("deltaLink", deltaLink ?: "").put("folders", JSONObject(folders as Map<*, *>))
            .put("tagsTag", tagsTag ?: "").put("tagsChecked", tagsChecked)
            .put("templatesChecked", templatesChecked).put("templates", JSONObject(templateTags as Map<*, *>)).put("templateIds", JSONArray(templateIds))
        val notes = JSONArray()
        entries.values.forEach { e ->
            notes.put(
                JSONObject().put("id", e.id).put("path", e.path).put("tag", e.tag ?: "")
                    .put("modified", e.modifiedMs).put("title", e.title).put("preview", e.preview)
                    .put("open", e.openTasks).put("done", e.doneTasks),
            )
        }
        o.put("notes", notes)
        root.mkdirs()
        val temp = File(stateFile.path + ".tmp")
        temp.writeText(o.toString())
        if (!temp.renameTo(stateFile)) {
            stateFile.delete()
            temp.renameTo(stateFile)
        }
    }
}
