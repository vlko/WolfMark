package io.github.vlko.wolfmark

import android.annotation.SuppressLint
import android.graphics.BitmapFactory
import androidx.compose.ui.geometry.Size
import androidx.core.net.toUri
import java.util.concurrent.ConcurrentHashMap

/**
 * The sizes of a note's pictures, known before they are drawn. A picture whose size is not known yet is given the
 * room of a wide one, and a photo taken upright then shrank to half that width in front of the reader. The sizes
 * are read when the note's text is made ready – only the header of each file, several files at a time – and kept
 * while the app runs, so the room is right from the first frame.
 */
// The platform's ExifInterface is enough here: the app starts at Android 8, where the faults lint warns of are gone,
// and only the orientation of a file on the phone is read – no reason for another library.
@SuppressLint("ExifInterface")
object PictureSizes {
    private val seen = ConcurrentHashMap<String, Size>()

    /** The size of the picture at this link in pixels, as it is shown; null when it was never measured or loaded. */
    fun of(link: String): Size? = seen[link]

    fun remember(link: String, size: Size) {
        seen[link] = size
    }

    /**
     * Measures the picture a `file:///…` link points to, unless that was done; anything else is left alone.
     * A photo the camera stored lying on its side with a note to turn it is measured turned. Reads the disk.
     */
    fun measure(link: String): Size? {
        seen[link]?.let { return it }
        if (!link.startsWith("file:")) return null
        val path = link.toUri().path ?: return null
        return runCatching {
            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(path, bounds)
            if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return@runCatching null
            val turned = when (android.media.ExifInterface(path).getAttributeInt(android.media.ExifInterface.TAG_ORIENTATION, android.media.ExifInterface.ORIENTATION_NORMAL)) {
                android.media.ExifInterface.ORIENTATION_ROTATE_90, android.media.ExifInterface.ORIENTATION_ROTATE_270,
                android.media.ExifInterface.ORIENTATION_TRANSPOSE, android.media.ExifInterface.ORIENTATION_TRANSVERSE,
                -> true
                else -> false
            }
            val size = if (turned) Size(bounds.outHeight.toFloat(), bounds.outWidth.toFloat()) else Size(bounds.outWidth.toFloat(), bounds.outHeight.toFloat())
            seen[link] = size
            size
        }.getOrNull()
    }
}
