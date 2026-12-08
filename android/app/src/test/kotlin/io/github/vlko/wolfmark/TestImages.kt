package io.github.vlko.wolfmark

import coil3.ImageLoader
import coil3.SingletonImageLoader
import kotlinx.coroutines.Dispatchers
import org.robolectric.RuntimeEnvironment
import java.io.File

/**
 * Pictures in tests on the JVM. The app loads them off the main thread; a test looks at the screen at once, and the
 * native graphics of the test runtime do not survive being used from a loader's thread. So here pictures load
 * where they are asked for – and the loader is put back afterwards, it outlives a test.
 */
object TestImages {
    fun loadInPlace() {
        SingletonImageLoader.setUnsafe(ImageLoader.Builder(RuntimeEnvironment.getApplication()).coroutineContext(Dispatchers.Unconfined).build())
    }

    fun reset() = SingletonImageLoader.reset()

    /** A picture file of the given size, and its link as the reader has it. */
    fun picture(width: Int, height: Int): String {
        val file = File.createTempFile("picture", ".png").apply { deleteOnExit() }
        val bitmap = android.graphics.Bitmap.createBitmap(width, height, android.graphics.Bitmap.Config.ARGB_8888)
        android.graphics.Canvas(bitmap).apply {
            drawColor(android.graphics.Color.rgb(47, 111, 235))
            drawCircle(width / 2f, height / 2f, height / 3f, android.graphics.Paint().apply { color = android.graphics.Color.rgb(246, 198, 47) })
        }
        file.outputStream().use { bitmap.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, it) }
        return android.net.Uri.fromFile(file).toString()
    }
}
