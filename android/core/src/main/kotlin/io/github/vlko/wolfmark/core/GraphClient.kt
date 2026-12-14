package io.github.vlko.wolfmark.core

import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.net.URLDecoder
import java.net.URLEncoder

/** Microsoft Graph answered with an error; [status] is the HTTP status. */
class GraphException(val status: Int, message: String) : IOException(message)

/** The saved place in the change feed is too old: the local copy must be listed anew. */
class DeltaExpiredException : IOException("The delta link expired.")

/** A file or folder as OneDrive lists it. [parentPath] is relative to the drive root, without a leading slash. */
data class DriveItem(
    val id: String,
    val name: String,
    val parentPath: String?,
    val isFolder: Boolean,
    val deleted: Boolean,
    val size: Long,
    val modified: String?,
    val contentTag: String?,
)

/** What became of an attempt to write a new version of an existing file ([GraphClient.replace]). */
sealed interface ReplaceResult {
    /** Written; [item] is the file as it is now – its content tag is the base of the next change. */
    class Written(val item: DriveItem) : ReplaceResult

    /** Someone changed the file since the version the caller knew. Nothing was written. */
    data object Conflict : ReplaceResult

    /** The file is no longer there. Nothing was written. */
    data object Missing : ReplaceResult
}

class DeltaPage(val items: List<DriveItem>, val nextLink: String?, val deltaLink: String?)

/**
 * The few OneDrive calls the app needs, over `HttpURLConnection` (no HTTP library). Paths are relative to the root
 * of the user's OneDrive. Blocking – call from a worker thread.
 *
 * @param token returns a valid access token (`Files.ReadWrite`), or throws [IOException].
 */
class GraphClient(private val token: () -> String, private val baseUrl: String = "https://graph.microsoft.com/v1.0") {

    /**
     * Creates the file. Missing folders are created on the way.
     * @return false when a file of that name already exists – nothing was written.
     */
    fun upload(path: String, data: ByteArray, contentType: String = "application/octet-stream"): Boolean =
        create(path, data, contentType, wantItem = false) != null

    /**
     * Creates the file like [upload] and tells what was created – for a note the phone wants to show at once.
     * @return null when a file of that name already exists – nothing was written
     */
    fun create(path: String, data: ByteArray, contentType: String = "application/octet-stream"): DriveItem? =
        create(path, data, contentType, wantItem = true)

    private fun create(path: String, data: ByteArray, contentType: String, wantItem: Boolean): DriveItem? {
        val url = "${byPath(path)}:/content?@microsoft.graph.conflictBehavior=fail"
        var answer = put(url, data, contentType)
        if (answer.first == 404) {
            createFolders(path.substringBeforeLast('/', ""))
            answer = put(url, data, contentType)
        }
        return when (val status = answer.first) {
            200, 201 -> {
                val item = runCatching { parseItem(JSONObject(answer.second)) }.getOrNull()?.takeIf { it.id.isNotEmpty() && it.name.isNotEmpty() }
                // The answer need not say enough; then the file is asked for – but only by a caller that needs it.
                item ?: if (wantItem) itemAt(path) ?: throw GraphException(status, "The created file cannot be read back.") else PLACEHOLDER
            }
            409, 412 -> null
            else -> throw GraphException(status, "Upload of $path failed ($status).")
        }
    }

    /**
     * Writes a new version of an existing file, but only over the version the caller read ([ifMatch] is its content
     * tag): what was changed elsewhere in the meantime is never overwritten unseen.
     *
     * The tag is compared first, and the write itself goes through an upload session opened with `If-Match` – the
     * one call for which Graph documents the precondition (412 when the file changed). The simple upload has none.
     */
    fun replace(itemId: String, data: ByteArray, ifMatch: String): ReplaceResult {
        require(data.isNotEmpty()) { "An upload session cannot carry an empty file." }
        val current = item(itemId) ?: return ReplaceResult.Missing
        if (current.contentTag != ifMatch) return ReplaceResult.Conflict

        val uploadUrl = when (val session = createUploadSession(itemId, ifMatch)) {
            is Session.Open -> session.uploadUrl
            Session.Missing -> return ReplaceResult.Missing
            Session.Refused -> {
                // Changed between the two calls – or the service does not take the tag as a precondition at all.
                // The second must not look like a conflict on every save: then it is an error to be seen.
                if (item(itemId)?.contentTag == ifMatch) throw GraphException(412, "OneDrive refused the version tag of an unchanged file.")
                return ReplaceResult.Conflict
            }
        }

        // The session's address is pre-signed: our token must not go there.
        val c = URI(uploadUrl).toURL().openConnection() as HttpURLConnection
        try {
            c.requestMethod = "PUT"
            c.connectTimeout = TIMEOUT_MS
            c.readTimeout = TIMEOUT_MS
            c.doOutput = true
            c.setRequestProperty("Content-Range", "bytes 0-${data.size - 1}/${data.size}")
            c.setFixedLengthStreamingMode(data.size)
            c.outputStream.use { it.write(data) }
            return when (val status = c.responseCode) {
                200, 201 -> {
                    val written = runCatching { parseItem(JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8))) }.getOrNull()
                    // The answer need not carry the tag; without it the next change would have no base.
                    ReplaceResult.Written(written?.takeIf { it.contentTag != null } ?: item(itemId) ?: throw GraphException(status, "The written file cannot be read back."))
                }
                409, 412 -> ReplaceResult.Conflict.also { drain(c) }
                else -> throw GraphException(status, "Writing the file failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    private sealed interface Session {
        class Open(val uploadUrl: String) : Session
        data object Refused : Session
        data object Missing : Session
    }

    private fun createUploadSession(itemId: String, ifMatch: String): Session {
        val body = JSONObject().put("item", JSONObject().put("@microsoft.graph.conflictBehavior", "replace")).toString().toByteArray()
        val c = open("${byId(itemId)}/createUploadSession", "POST")
        try {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.setRequestProperty("If-Match", ifMatch)
            c.outputStream.use { it.write(body) }
            return when (val status = c.responseCode) {
                200, 201 -> {
                    val url = JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8)).optString("uploadUrl")
                    if (url.isEmpty()) throw GraphException(status, "The upload session has no address.")
                    Session.Open(url)
                }
                404 -> Session.Missing.also { drain(c) }
                409, 412 -> Session.Refused.also { drain(c) }
                else -> throw GraphException(status, "Opening the upload failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    /** The file or folder with this id, wherever it is now (a rename keeps the id); null when it is gone. */
    fun item(itemId: String): DriveItem? =
        getJson("${byId(itemId)}?\$select=id,name,parentReference,file,folder,deleted,size,lastModifiedDateTime,cTag")
            ?.let(::parseItem)?.takeIf { !it.deleted }

    /** The file or folder at this path; null when there is none. */
    fun itemAt(path: String): DriveItem? =
        getJson("${byPath(path)}?\$select=id,name,parentReference,file,folder,deleted,size,lastModifiedDateTime,cTag")
            ?.let(::parseItem)?.takeIf { !it.deleted }

    /**
     * Gives the file another name in its folder – the only renaming the app does: a note's tag is in its name.
     * The content is not touched, so no version is asked for.
     * @return the item under its new name; null when that name is taken or the file is gone – nothing was renamed
     */
    fun rename(itemId: String, newName: String): DriveItem? {
        val body = JSONObject().put("name", newName).toString().toByteArray()
        val c = open(byId(itemId), "PATCH")
        try {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.outputStream.use { it.write(body) }
            return when (val status = c.responseCode) {
                200 -> {
                    val renamed = runCatching { parseItem(JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8))) }.getOrNull()
                    renamed?.takeIf { it.name.isNotEmpty() } ?: item(itemId)
                }
                404, 409 -> null.also { drain(c) }
                else -> throw GraphException(status, "Renaming failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    /**
     * Moves the file into another folder under a new name – only a conflict copy on its way to the notes' trash
     * (`ConflictCopies.trash`). The content is not touched. A name taken there is refused, never replaced.
     * @return the item where it is now; null when the name is taken or the file is gone – nothing was moved
     */
    fun move(itemId: String, folderId: String, newName: String): DriveItem? {
        val body = JSONObject()
            .put("parentReference", JSONObject().put("id", folderId))
            .put("name", newName)
            .put("@microsoft.graph.conflictBehavior", "fail")
            .toString().toByteArray()
        val c = open(byId(itemId), "PATCH")
        try {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.outputStream.use { it.write(body) }
            return when (val status = c.responseCode) {
                200 -> {
                    val moved = runCatching { parseItem(JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8))) }.getOrNull()
                    moved?.takeIf { it.name.isNotEmpty() } ?: item(itemId)
                }
                404, 409 -> null.also { drain(c) }
                else -> throw GraphException(status, "Moving failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    /** The bytes of the file with this id; null when it is gone. */
    fun downloadItem(itemId: String): ByteArray? = fetch("${byId(itemId)}/content", "the file")

    /** The status and, for a success, the body of the answer. */
    private fun put(url: String, data: ByteArray, contentType: String): Pair<Int, String> {
        val c = open(url, "PUT")
        try {
            c.doOutput = true
            c.setRequestProperty("Content-Type", contentType)
            c.setFixedLengthStreamingMode(data.size)
            c.outputStream.use { it.write(data) }
            val status = c.responseCode
            if (status == 200 || status == 201) {
                return status to runCatching { c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8) }.getOrDefault("")
            }
            drain(c)
            return status to ""
        } finally {
            c.disconnect()
        }
    }

    fun createFolders(path: String) {
        var parent = ""
        for (segment in path.split('/').filter { it.isNotEmpty() }) {
            val url = if (parent.isEmpty()) "$baseUrl/me/drive/root/children" else "${byPath(parent)}:/children"
            val body = JSONObject()
                .put("name", segment)
                .put("folder", JSONObject())
                .put("@microsoft.graph.conflictBehavior", "fail")
                .toString().toByteArray()
            val c = open(url, "POST")
            try {
                c.doOutput = true
                c.setRequestProperty("Content-Type", "application/json")
                c.outputStream.use { it.write(body) }
                val status = c.responseCode
                drain(c)
                if (status != 201 && status != 200 && status != 409) {
                    throw GraphException(status, "Folder $parent/$segment could not be created ($status).")
                }
            } finally {
                c.disconnect()
            }
            parent = if (parent.isEmpty()) segment else "$parent/$segment"
        }
    }

    /** What is directly in the folder; null when there is no such folder. An empty [path] is the root. */
    fun children(path: String): List<DriveItem>? {
        val select = "\$select=id,name,parentReference,file,folder,size,lastModifiedDateTime,cTag&\$top=200"
        var url: String? = if (path.isEmpty()) "$baseUrl/me/drive/root/children?$select" else "${byPath(path)}:/children?$select"
        val result = ArrayList<DriveItem>()
        while (url != null) {
            val json = getJson(url) ?: return null
            json.optJSONArray("value")?.let { a -> for (i in 0 until a.length()) result += parseItem(a.getJSONObject(i)) }
            url = json.optString("@odata.nextLink").ifEmpty { null }
        }
        return result
    }

    /** The file's bytes; null when there is no such file. */
    fun download(path: String): ByteArray? = fetch("${byPath(path)}:/content", path)

    private fun fetch(url: String, what: String): ByteArray? {
        val c = open(url, "GET")
        try {
            // The content lives on another host behind a pre-signed address: our token must not follow there.
            c.instanceFollowRedirects = false
            return when (val status = c.responseCode) {
                200 -> c.inputStream.use { it.readBytes() }
                301, 302, 303, 307, 308 -> {
                    val location = c.getHeaderField("Location") ?: throw GraphException(status, "Redirect without a target.")
                    drain(c)
                    plainGet(location)
                }
                404 -> null.also { drain(c) }
                else -> throw GraphException(status, "Download of $what failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    private fun plainGet(url: String): ByteArray {
        val c = URI(url).toURL().openConnection() as HttpURLConnection
        try {
            c.connectTimeout = TIMEOUT_MS
            c.readTimeout = TIMEOUT_MS
            if (c.responseCode != 200) throw GraphException(c.responseCode, "Download failed (${c.responseCode}).")
            return c.inputStream.use { it.readBytes() }
        } finally {
            c.disconnect()
        }
    }

    /**
     * One page of changes under the folder. Start with [link] = null (everything), follow `nextLink` to the end and
     * keep `deltaLink` for the next time.
     */
    fun delta(folder: String, link: String?): DeltaPage {
        val url = link
            ?: "${byPath(folder)}:/delta?\$select=id,name,parentReference,file,folder,deleted,size,lastModifiedDateTime,cTag"
        val c = open(url, "GET")
        val json = try {
            when (val status = c.responseCode) {
                200 -> JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8))
                410 -> throw DeltaExpiredException().also { drain(c) }
                else -> throw GraphException(status, "Listing changes failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
        val items = ArrayList<DriveItem>()
        json.optJSONArray("value")?.let { a -> for (i in 0 until a.length()) items += parseItem(a.getJSONObject(i)) }
        return DeltaPage(
            items,
            json.optString("@odata.nextLink").ifEmpty { null },
            json.optString("@odata.deltaLink").ifEmpty { null },
        )
    }

    private fun getJson(url: String): JSONObject? {
        val c = open(url, "GET")
        try {
            return when (val status = c.responseCode) {
                200 -> JSONObject(c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8))
                404 -> null.also { drain(c) }
                else -> throw GraphException(status, "Request failed ($status).").also { drain(c) }
            }
        } finally {
            c.disconnect()
        }
    }

    private fun open(url: String, method: String): HttpURLConnection {
        val c = URI(url).toURL().openConnection() as HttpURLConnection
        try {
            c.requestMethod = method
        } catch (e: java.net.ProtocolException) {
            // Android's HttpURLConnection sends PATCH; the JDK's (the unit tests) refuses the word. There the
            // request goes as a POST that says what it is.
            if (method != "PATCH") throw e
            c.requestMethod = "POST"
            c.setRequestProperty("X-HTTP-Method-Override", "PATCH")
        }
        c.connectTimeout = TIMEOUT_MS
        c.readTimeout = TIMEOUT_MS
        c.setRequestProperty("Authorization", "Bearer ${token()}")
        c.setRequestProperty("Accept", "application/json")
        return c
    }

    private fun drain(c: HttpURLConnection) {
        runCatching { (c.errorStream ?: c.inputStream)?.use { it.readBytes() } }
    }

    private fun byPath(path: String): String = "$baseUrl/me/drive/root:/${encodePath(path)}"

    private fun byId(itemId: String): String = "$baseUrl/me/drive/items/${URLEncoder.encode(itemId, "UTF-8").replace("+", "%20")}"

    companion object {
        private const val TIMEOUT_MS = 30_000

        /** Stands for "created" where nobody asked what exactly. */
        private val PLACEHOLDER = DriveItem("", "", null, isFolder = false, deleted = false, size = 0, modified = null, contentTag = null)

        fun encodePath(path: String): String =
            path.split('/').filter { it.isNotEmpty() }.joinToString("/") { URLEncoder.encode(it, "UTF-8").replace("+", "%20") }

        internal fun parseItem(o: JSONObject): DriveItem {
            // "/drive/root:/WolfMark/2026/11/17", percent-encoded; absent on deleted items.
            val parent = o.optJSONObject("parentReference")?.optString("path")?.takeIf { it.isNotEmpty() }
                ?.substringAfter("root:", "")
                ?.let { URLDecoder.decode(it.replace("+", "%2B"), "UTF-8") }
                ?.trim('/')
            return DriveItem(
                id = o.optString("id"),
                name = o.optString("name"),
                parentPath = parent,
                isFolder = o.has("folder"),
                deleted = o.has("deleted"),
                size = o.optLong("size"),
                modified = o.optString("lastModifiedDateTime").ifEmpty { null },
                contentTag = o.optString("cTag").ifEmpty { null },
            )
        }
    }
}
