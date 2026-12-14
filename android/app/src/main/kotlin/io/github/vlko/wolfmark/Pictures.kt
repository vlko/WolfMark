package io.github.vlko.wolfmark

import android.content.ContentResolver
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import java.io.File

/** Pictures on their way into the notes – shared from another app, picked from the gallery or just taken. */
object Pictures {
    /**
     * Copies an image the desktop can show as it is; anything else (HEIC from the camera, AVIF) is decoded and
     * stored as JPEG.
     */
    fun copy(resolver: ContentResolver, uri: Uri, asIs: Boolean, target: File): Boolean {
        if (asIs) {
            resolver.openInputStream(uri)?.use { input -> target.outputStream().use(input::copyTo) } ?: return false
            return target.length() > 0
        }
        val bitmap = resolver.openInputStream(uri)?.use(BitmapFactory::decodeStream) ?: return false
        target.outputStream().use { bitmap.compress(Bitmap.CompressFormat.JPEG, 90, it) }
        bitmap.recycle()
        return true
    }
}
