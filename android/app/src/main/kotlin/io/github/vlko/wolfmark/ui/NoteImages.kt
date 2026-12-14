package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.Image
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.mikepenz.markdown.coil3.Coil3ImageTransformerImpl
import io.github.vlko.wolfmark.PictureSizes
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.ui.theme.Icons

/**
 * A picture of a note as the desktop shows it (`MarkdownTextEditor.PreviewSize`): a preview at most [maxHeight]
 * high – five lines of the note's text; a smaller picture keeps its size – and never wider than the text. A tap
 * opens the picture whole. Loading stays with Coil.
 *
 * @param source the picture's Markdown, `![alt](link)`
 */
@Composable
fun NotePicture(source: String, maxHeight: Dp, onOpen: (String) -> Unit, modifier: Modifier = Modifier) {
    val link = LINK.find(source)?.groupValues?.get(1) ?: return
    val image = Coil3ImageTransformerImpl.transform(link) ?: return
    // The size is known before the picture is loaded – measured when the note's text was made ready (PictureSizes)
    // – so the room kept for it is right from the first frame. Measured here only when that did not happen.
    val loaded = Coil3ImageTransformerImpl.intrinsicSize(image.painter)
    val measured by produceState(PictureSizes.of(link), link) {
        if (value == null) value = withContext(Dispatchers.IO) { PictureSizes.measure(link) }
    }
    val natural = if (loaded.isSpecified && loaded.width > 0f && loaded.height > 0f) loaded.also { PictureSizes.remember(link, it) } else measured ?: loaded
    val density = LocalDensity.current
    val label = stringResource(R.string.image_open)
    BoxWithConstraints(modifier.padding(vertical = 4.dp)) {
        val column = maxWidth
        var height = maxHeight
        var width = maxHeight * 1.5f // not loaded yet: the room of a preview, so the text does not jump far
        if (natural.isSpecified && natural.width > 0f && natural.height > 0f) {
            height = minOf(maxHeight, with(density) { natural.height.toDp() })
            width = height * (natural.width / natural.height)
        }
        if (width > column) {
            width = column
            if (natural.isSpecified && natural.width > 0f) height = width * (natural.height / natural.width)
        }
        Image(
            image.painter, image.contentDescription,
            Modifier.size(width, height).clickable(onClickLabel = label, role = Role.Image) { onOpen(link) },
            alignment = Alignment.TopStart,
            contentScale = ContentScale.Fit,
        )
    }
}

/** The link of `![alt](link "title")`, also when it is written in angle brackets. */
private val LINK = Regex("""!\[[^\]]*]\(\s*<?([^)\s>]+)""")

/**
 * A picture of a note whole: fitted to the screen on black, two fingers zoom and move it, a tap, the cross or Back
 * closes. Shown inside the app – the files of the phone's copy are not handed to other apps.
 */
@Composable
fun ImageViewer(link: String, onClose: () -> Unit) {
    var zoom by remember(link) { mutableFloatStateOf(1f) }
    var shift by remember(link) { mutableStateOf(Offset.Zero) }
    Box(
        Modifier.fillMaxSize().background(Color.Black)
            .clickable(onClickLabel = stringResource(R.string.image_close), onClick = onClose)
            .pointerInput(link) {
                detectTransformGestures { _, pan, change, _ ->
                    zoom = (zoom * change).coerceIn(1f, 8f)
                    shift = if (zoom == 1f) Offset.Zero else shift + pan
                }
            },
    ) {
        Coil3ImageTransformerImpl.transform(link)?.let { image ->
            Image(
                image.painter, image.contentDescription,
                Modifier.fillMaxSize().graphicsLayer(scaleX = zoom, scaleY = zoom, translationX = shift.x, translationY = shift.y),
                contentScale = ContentScale.Fit,
            )
        }
        IconBtn(Icons.Close, stringResource(R.string.image_close), onClose, Modifier.align(Alignment.TopEnd).padding(8.dp), tint = Color.White)
    }
}
