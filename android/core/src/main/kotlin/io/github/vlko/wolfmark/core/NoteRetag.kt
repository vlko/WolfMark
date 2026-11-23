package io.github.vlko.wolfmark.core

import java.io.IOException

/**
 * Changes a note's tag from the phone (ADR 0018). The tag is in the file name, so this renames the file in OneDrive –
 * the one renaming the app does, and only with a connection: there is no queue for it. The desktop's rules
 * (`DirectoryEngine.ChangeTagAsync`): only the tag changes, and a taken name gets seconds and then a number.
 */
class NoteRetag(
    private val mirror: NoteMirror,
    private val store: EditStore,
    private val graph: () -> GraphClient?,
    private val vault: () -> String,
) {
    sealed interface Result {
        /** Renamed; [path] is the note's new path. */
        class Renamed(val path: NotePath) : Result

        /** The note has that tag already. */
        data object Unchanged : Result

        /** OneDrive cannot be reached now; nothing was changed. */
        data object Offline : Result

        /** Not a note whose tag can be changed here: its name is not `tag_HHmm`, or the phone does not have it. */
        data object NotPossible : Result

        class Failed(val message: String) : Result
    }

    fun retag(note: NotePath, tag: String?): Result {
        val name = note.name?.takeIf { note.isStandard } ?: return Result.NotPossible
        val target = try {
            name.withTag(tag)
        } catch (_: IllegalArgumentException) {
            return Result.NotPossible
        }
        if (target.fileName == name.fileName) return Result.Unchanged
        val version = mirror.version(note) ?: return Result.NotPossible

        val client = try {
            graph()
        } catch (_: IOException) {
            null
        } ?: return Result.Offline

        val directory = note.relativePath.substringBeforeLast('/')
        val folder = "${vault().trim('/')}/$directory"
        return try {
            var candidate = target
            repeat(MAX_NAMES) {
                // Graph does not say what a rename onto a taken name does: the name is looked at first.
                val taken = client.itemAt("$folder/${candidate.fileName}")
                if (taken == null || taken.id == version.itemId) {
                    val renamed = client.rename(version.itemId, candidate.fileName)
                    if (renamed != null) {
                        val path = "$directory/${renamed.name}"
                        mirror.renamed(version.itemId, path)
                        store.find(version.itemId)?.let { store.moved(it, path) }
                        return NotePath.parse(path)?.let { Result.Renamed(it) } ?: Result.Failed("OneDrive named the note '${renamed.name}'.")
                    }
                    // Taken after all, or the note is gone: a note that is gone ends the attempt.
                    if (client.item(version.itemId) == null) return Result.Failed("The note is no longer in OneDrive.")
                }
                candidate = candidate.nextCollisionCandidate(name.second)
            }
            Result.Failed("No free note name.")
        } catch (e: GraphException) {
            Result.Failed(e.message ?: "OneDrive refused the change (${e.status}).")
        } catch (_: IOException) {
            Result.Offline
        }
    }

    private companion object {
        const val MAX_NAMES = 500
    }
}
