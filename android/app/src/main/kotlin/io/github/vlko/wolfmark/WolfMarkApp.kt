package io.github.vlko.wolfmark

import android.app.Application
import android.content.Context
import androidx.core.content.edit
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat
import io.github.vlko.wolfmark.core.ConflictCopies
import io.github.vlko.wolfmark.core.EditDelivery
import io.github.vlko.wolfmark.core.EditStore
import io.github.vlko.wolfmark.core.GraphClient
import io.github.vlko.wolfmark.core.NoteMirror
import io.github.vlko.wolfmark.core.NoteRetag
import io.github.vlko.wolfmark.core.ShareDelivery
import io.github.vlko.wolfmark.core.ShareDevices
import io.github.vlko.wolfmark.core.ShareQueue
import java.io.File

/** The app's few long-lived objects, wired by hand (as on the desktop: no container). */
class WolfMarkApp : Application() {
    override fun onCreate() {
        super.onCreate()
        // "New note" on a long press of the app's icon. Set here, not in a resource: a resource names the package,
        // and the debug build has another one.
        runCatching {
            val shortcut = ShortcutInfoCompat.Builder(this, MainActivity.SHORTCUT_NEW_NOTE)
                .setShortLabel(getString(R.string.new_note))
                .setIcon(IconCompat.createWithResource(this, R.drawable.ic_shortcut_note))
                .setIntent(MainActivity.newNote(this))
                .build()
            ShortcutManagerCompat.setDynamicShortcuts(this, listOf(shortcut))
        }
    }

    val auth by lazy { Auth(this) }
    val queue by lazy { ShareQueue(File(filesDir, "queue")) }
    val devices by lazy { ShareDevices(File(filesDir, "devices.json")) }

    /** The copy of the notes is a cache: Android may clear it, the next refresh brings it back. */
    val mirror by lazy { NoteMirror(File(cacheDir, "mirror")) }

    val delivery by lazy { ShareDelivery(queue, devices::load, ::graphOrNull, { vault }) }

    /** Edits of notes made on the phone, kept until OneDrive has them – in files, not in the cache: they are not copies. */
    val edits by lazy { EditStore(File(filesDir, "edits")) }

    val editDelivery by lazy { EditDelivery(edits, mirror, ::graphOrNull, { vault }) }

    /** Changing a note's tag renames its file in OneDrive – only with a connection. */
    val retag by lazy { NoteRetag(mirror, edits, ::graphOrNull, { vault }) }

    /** The ways out of a conflict copy, each taken on the user's word (ADR 0018). */
    val conflictCopies by lazy { ConflictCopies(mirror, edits, ::graphOrNull, { vault }) }

    private val preferences by lazy { getSharedPreferences("settings", Context.MODE_PRIVATE) }

    /** The notes folder, relative to the root of OneDrive; the desktop's default is "WolfMark". */
    var vault: String
        get() = preferences.getString("vault", DEFAULT_VAULT) ?: DEFAULT_VAULT
        set(value) = preferences.edit { putString("vault", value.trim('/')).putBoolean("vaultConfirmed", true) }

    /** False until the folder was found in OneDrive or chosen by hand. */
    val vaultConfirmed: Boolean get() = preferences.getBoolean("vaultConfirmed", false)

    /** "system", "light" or "dark". */
    var theme: String
        get() = preferences.getString("theme", "system") ?: "system"
        set(value) = preferences.edit { putString("theme", value) }

    /** Text size of an open note, 1 = as designed; changed by pinching the note. */
    var textScale: Float
        get() = preferences.getFloat("textScale", 1f)
        set(value) = preferences.edit { putFloat("textScale", value) }

    /** The share of the height below the calendar that the note takes; the history has the rest. */
    var split: Float
        get() = preferences.getFloat("split", 0.55f)
        set(value) = preferences.edit { putFloat("split", value) }

    /**
     * The working hours the day page marks the time outside of (M12-30): of this phone – the desktop keeps its own.
     * Kept as "on|from|to|days": minutes of the day, days as ISO numbers (1 = Monday).
     */
    var workHours: io.github.vlko.wolfmark.core.WorkHours
        get() {
            val parts = preferences.getString("workHours", null)?.split('|') ?: return io.github.vlko.wolfmark.core.WorkHours()
            val from = parts.getOrNull(1)?.toIntOrNull()
            val to = parts.getOrNull(2)?.toIntOrNull()
            if (parts.size != 4 || from == null || to == null) return io.github.vlko.wolfmark.core.WorkHours()
            val days = parts[3].split(',').mapNotNull { it.toIntOrNull()?.takeIf { d -> d in 1..7 }?.let(java.time.DayOfWeek::of) }.toSet()
            return io.github.vlko.wolfmark.core.WorkHours(parts[0] == "1", from, to, days)
        }
        set(value) = preferences.edit {
            putString("workHours", "${if (value.enabled) 1 else 0}|${value.from}|${value.to}|${value.days.map { it.value }.sorted().joinToString(",")}")
        }

    var devicesRefreshedAt: Long
        get() = preferences.getLong("devicesRefreshedAt", 0)
        set(value) = preferences.edit { putLong("devicesRefreshedAt", value) }

    /** A client for the signed-in account. The token is asked for at every request; MSAL caches it. */
    fun graph(): GraphClient = GraphClient({ auth.token() })

    /** Null when nobody is signed in – then OneDrive is simply not an option right now. Blocking. */
    fun graphOrNull(): GraphClient? = if (auth.isSignedIn()) graph() else null

    companion object {
        const val DEFAULT_VAULT = "WolfMark"
    }
}

val Context.wolfMark: WolfMarkApp get() = applicationContext as WolfMarkApp
