package io.github.vlko.wolfmark.core

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import org.json.JSONArray
import org.json.JSONObject
import java.net.InetSocketAddress
import java.net.URLDecoder

/**
 * The slice of Microsoft Graph the app uses, in memory: upload by path (refusing taken names), folders, listing,
 * download behind a redirect, the change feed, and a new version of a file by its id through an upload session
 * opened with `If-Match`. [autoCreateFolders] = false behaves like a service that wants
 * the folders made first.
 */
class FakeOneDrive(private val autoCreateFolders: Boolean = true) : AutoCloseable {
    private class Node(val id: String, var path: String, val folder: Boolean, var data: ByteArray = ByteArray(0), var version: Int = 1)

    private val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
    private val nodes = LinkedHashMap<String, Node>() // by lower-case path
    private val changes = ArrayList<Pair<Node, Boolean>>() // node, deleted
    private var nextId = 1
    val requests = ArrayList<String>()
    var failWith: Int? = null
    var expireDelta = false
    var pageSize = 100

    /** A service that does not look at `If-Match` when a session is opened. */
    var ignoreIfMatch = false

    /** A service that answers 412 to every `If-Match`, whatever the tag. */
    var refuseIfMatch = false

    /** The answer to an upload carries no content tag (the client must ask for the item). */
    var tagInUploadAnswer = true

    /** The answer to a created file is the file (as Graph answers); false: an answer that says nothing. */
    var itemInCreateAnswer = true

    /** Run once when a session is about to be opened – the desktop changing the file at the worst moment. */
    var beforeSession: (() -> Unit)? = null
    private val sessions = HashMap<String, String>() // session → item id

    val url: String get() = "http://127.0.0.1:${server.address.port}/v1.0"
    fun client(): GraphClient = GraphClient({ "token" }, url)

    init {
        server.createContext("/") { x ->
            try {
                handle(x)
            } catch (e: Exception) {
                respond(x, 500, e.toString())
            }
        }
        server.start()
    }

    override fun close() = server.stop(0)

    // What the desktop (or the test) does to the drive directly.
    @Synchronized
    fun put(path: String, text: String) = put(path, text.toByteArray())

    @Synchronized
    fun put(path: String, data: ByteArray) {
        mkdirs(path.substringBeforeLast('/', ""))
        val node = nodes[path.lowercase()]
        if (node != null) {
            node.data = data
            node.version++
            changes += node to false
        } else {
            add(Node("id${nextId++}", path, false, data))
        }
    }

    @Synchronized
    fun delete(path: String) {
        val node = nodes.remove(path.lowercase()) ?: return
        nodes.keys.filter { it.startsWith(path.lowercase() + "/") }.forEach(nodes::remove)
        changes += node to true
    }

    @Synchronized
    fun rename(from: String, to: String) {
        val node = nodes.remove(from.lowercase()) ?: return
        node.path = to
        nodes[to.lowercase()] = node
        changes += node to false
    }

    @Synchronized
    fun text(path: String): String? = nodes[path.lowercase()]?.takeIf { !it.folder }?.data?.toString(Charsets.UTF_8)

    @Synchronized
    fun id(path: String): String? = nodes[path.lowercase()]?.id

    @Synchronized
    fun tag(path: String): String? = nodes[path.lowercase()]?.let(::tag)

    private fun tag(n: Node) = "c:${n.id}:${n.version}"

    @Synchronized
    fun files(): List<String> = nodes.values.filter { !it.folder }.map { it.path }.sorted()

    private fun add(node: Node) {
        nodes[node.path.lowercase()] = node
        changes += node to false
    }

    private fun mkdirs(path: String) {
        var parent = ""
        for (segment in path.split('/').filter { it.isNotEmpty() }) {
            parent = if (parent.isEmpty()) segment else "$parent/$segment"
            if (!nodes.containsKey(parent.lowercase())) add(Node("id${nextId++}", parent, true))
        }
    }

    @Synchronized
    private fun handle(x: HttpExchange) {
        val raw = x.requestURI.rawPath
        val query = x.requestURI.rawQuery.orEmpty()
        requests += "${x.requestMethod} $raw"
        if (raw.startsWith("/raw/")) {
            // The pre-signed download address: reached without our token.
            if (x.requestHeaders.containsKey("Authorization")) return respond(x, 400, "token leaked")
            val node = nodes[decode(raw.removePrefix("/raw/")).lowercase()] ?: return respond(x, 404, "")
            return respond(x, 200, node.data)
        }
        if (raw.startsWith("/upload/")) {
            // The pre-signed address of an upload session: reached without our token, the whole file in one piece.
            if (x.requestHeaders.containsKey("Authorization")) return respond(x, 400, "token leaked")
            val id = sessions.remove(raw.removePrefix("/upload/")) ?: return respond(x, 404, "")
            val node = nodes.values.firstOrNull { it.id == id } ?: return respond(x, 404, "")
            val data = x.requestBody.readBytes()
            if (x.requestHeaders.getFirst("Content-Range") != "bytes 0-${data.size - 1}/${data.size}") return respond(x, 400, "range")
            node.data = data
            node.version++
            changes += node to false
            return respond(x, 200, (if (tagInUploadAnswer) json(node, false) else JSONObject().put("id", node.id)).toString())
        }
        if (x.requestHeaders.getFirst("Authorization") != "Bearer token") return respond(x, 401, "")
        failWith?.let { return respond(x, it, "") }

        val rest = raw.removePrefix("/v1.0/me/drive/")
        if (rest.startsWith("items/")) {
            val id = decode(rest.removePrefix("items/").substringBefore('/'))
            val action = rest.removePrefix("items/").substringAfter('/', "")
            if (action == "createUploadSession") {
                beforeSession?.also { beforeSession = null }?.invoke()
            }
            val node = nodes.values.firstOrNull { it.id == id } ?: return respond(x, 404, "")
            val patch = x.requestMethod == "PATCH" || (x.requestMethod == "POST" && x.requestHeaders.getFirst("X-HTTP-Method-Override") == "PATCH")
            if (action.isEmpty() && patch) {
                // A rename in place: the only change of an item the app makes.
                // … and a move into another folder, by that folder's id: a conflict copy on its way to the trash.
                val body = JSONObject(x.requestBody.readBytes().toString(Charsets.UTF_8))
                val name = body.getString("name")
                val folder = body.optJSONObject("parentReference")?.optString("id")?.takeIf { it.isNotEmpty() }
                val parent = if (folder == null) node.path.substringBeforeLast('/')
                else nodes.values.firstOrNull { it.id == folder && it.folder }?.path ?: return respond(x, 404, "")
                val target = "$parent/$name"
                if (nodes[target.lowercase()]?.let { it !== node } == true) return respond(x, 409, """{"error":{"code":"nameAlreadyExists"}}""")
                nodes.remove(node.path.lowercase())
                node.path = target
                nodes[target.lowercase()] = node
                changes += node to false
                return respond(x, 200, json(node, false).toString())
            }
            return when (action) {
                "" -> respond(x, 200, json(node, false).toString())
                "content" -> {
                    x.responseHeaders.add("Location", "http://127.0.0.1:${server.address.port}/raw/${GraphClient.encodePath(node.path)}")
                    respond(x, 302, "")
                }
                "createUploadSession" -> {
                    val wanted = x.requestHeaders.getFirst("If-Match") ?: return respond(x, 400, "would replace unseen")
                    if (refuseIfMatch || (!ignoreIfMatch && wanted != tag(node))) return respond(x, 412, "")
                    val session = "s${nextId++}"
                    sessions[session] = node.id
                    respond(x, 200, JSONObject().put("uploadUrl", "http://127.0.0.1:${server.address.port}/upload/$session").toString())
                }
                else -> respond(x, 400, "unsupported $action")
            }
        }
        if (rest == "root/children") return children(x, "")
        if (!rest.startsWith("root:/")) return respond(x, 400, "unsupported $raw")
        if (!rest.removePrefix("root:/").contains(":/")) {
            // The item at a path, no action after it.
            val node = nodes[decode(rest.removePrefix("root:/")).lowercase()] ?: return respond(x, 404, "")
            return respond(x, 200, json(node, false).toString())
        }
        val path = decode(rest.removePrefix("root:/").substringBeforeLast(":/"))
        when (val action = rest.substringAfterLast(":/")) {
            "content" -> if (x.requestMethod == "PUT") {
                val parent = path.substringBeforeLast('/', "")
                if (parent.isNotEmpty() && !nodes.containsKey(parent.lowercase())) {
                    if (!autoCreateFolders) return respond(x, 404, "")
                    mkdirs(parent)
                }
                if (nodes.containsKey(path.lowercase())) return respond(x, 409, """{"error":{"code":"nameAlreadyExists"}}""")
                if (!query.contains("conflictBehavior=fail")) return respond(x, 400, "would replace")
                val created = Node("id${nextId++}", path, false, x.requestBody.readBytes())
                add(created)
                respond(x, 201, if (itemInCreateAnswer) json(created, false).toString() else "{}")
            } else {
                val node = nodes[path.lowercase()] ?: return respond(x, 404, "")
                x.responseHeaders.add("Location", "http://127.0.0.1:${server.address.port}/raw/${GraphClient.encodePath(node.path)}")
                respond(x, 302, "")
            }
            "children" -> if (x.requestMethod == "POST") {
                val name = JSONObject(x.requestBody.readBytes().toString(Charsets.UTF_8)).getString("name")
                if (!nodes.containsKey(path.lowercase())) return respond(x, 404, "")
                if (nodes.containsKey("$path/$name".lowercase())) return respond(x, 409, "")
                add(Node("id${nextId++}", "$path/$name", true))
                respond(x, 201, "{}")
            } else {
                children(x, path)
            }
            "delta" -> delta(x, path, query)
            else -> respond(x, 400, "unsupported $action")
        }
    }

    private fun children(x: HttpExchange, path: String) {
        if (x.requestMethod == "POST") {
            val name = JSONObject(x.requestBody.readBytes().toString(Charsets.UTF_8)).getString("name")
            if (nodes.containsKey(name.lowercase())) return respond(x, 409, "")
            add(Node("id${nextId++}", name, true))
            return respond(x, 201, "{}")
        }
        if (path.isNotEmpty() && nodes[path.lowercase()]?.folder != true) return respond(x, 404, "")
        val value = JSONArray()
        nodes.values.filter { it.path.substringBeforeLast('/', "").equals(path, ignoreCase = true) }.forEach { value.put(json(it, false)) }
        respond(x, 200, JSONObject().put("value", value).toString())
    }

    private fun delta(x: HttpExchange, path: String, query: String) {
        if (expireDelta && query.contains("token=")) {
            expireDelta = false
            return respond(x, 410, "")
        }
        val from = Regex("token=(\\d+)").find(query)?.groupValues?.get(1)?.toInt() ?: -1
        // The first listing is the current state; later ones are the changes since the token.
        val all = if (from < 0) {
            nodes.values.map { it to false }
        } else {
            changes.drop(from).distinctBy { it.first.id to it.second }
        }.filter { (n, deleted) -> deleted || n.path.equals(path, true) || n.path.startsWith("$path/", true) }
        val skip = Regex("skip=(\\d+)").find(query)?.groupValues?.get(1)?.toInt() ?: 0
        val value = JSONArray()
        all.drop(skip).take(pageSize).forEach { (n, deleted) -> value.put(json(n, deleted)) }
        val o = JSONObject().put("value", value)
        val base = "$url/me/drive/root:/${GraphClient.encodePath(path)}:/delta"
        if (skip + pageSize < all.size) {
            o.put("@odata.nextLink", "$base?${if (from >= 0) "token=$from&" else ""}skip=${skip + pageSize}")
        } else {
            o.put("@odata.deltaLink", "$base?token=${changes.size}")
        }
        respond(x, 200, o.toString())
    }

    private fun json(n: Node, deleted: Boolean): JSONObject {
        val o = JSONObject().put("id", n.id)
        if (deleted) return o.put("deleted", JSONObject().put("state", "deleted"))
        val parent = n.path.substringBeforeLast('/', "")
        o.put("name", n.path.substringAfterLast('/'))
        o.put("parentReference", JSONObject().put("path", "/drive/root:" + if (parent.isEmpty()) "" else "/" + GraphClient.encodePath(parent)))
        o.put("size", n.data.size).put("lastModifiedDateTime", "2026-11-17T13:00:00Z").put("cTag", tag(n))
        o.put(if (n.folder) "folder" else "file", JSONObject())
        return o
    }

    private fun decode(path: String) = URLDecoder.decode(path.replace("+", "%2B"), "UTF-8")

    private fun respond(x: HttpExchange, status: Int, body: String) = respond(x, status, body.toByteArray())

    private fun respond(x: HttpExchange, status: Int, body: ByteArray) {
        x.requestBody.readBytes()
        if (body.isEmpty()) {
            x.sendResponseHeaders(status, -1)
        } else {
            x.sendResponseHeaders(status, body.size.toLong())
            x.responseBody.write(body)
        }
        x.close()
    }
}
