package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.CopyBlock
import io.github.vlko.wolfmark.ExternalUi
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo

/**
 * A Markdown file from outside the notes (M12-21): its name, what it is, the way to copy it among the notes – and
 * its text, read as a note reads. Nothing here changes the file.
 */
@Composable
fun ExternalNoteScreen(state: ExternalUi, onCopy: () -> Unit, onClose: () -> Unit, onScale: (Float, Boolean) -> Unit) {
    WolfMarkTheme(state.theme) {
        val p = LocalPalette.current
        Column(Modifier.fillMaxSize().background(p.window).windowInsetsPadding(WindowInsets.safeDrawing)) {
            Row(Modifier.fillMaxWidth().height(52.dp).padding(start = 6.dp, end = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                IconBtn(Icons.Close, stringResource(R.string.image_close), onClose, size = 20.dp)
                Column(Modifier.weight(1f).padding(horizontal = 6.dp)) {
                    Text(state.name, style = Typo.body(15f, p.ink), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Caps(stringResource(R.string.external_badge), 10.5f, p.inkTertiary)
                }
                if (state.failure == null && state.markdown != null) {
                    FlatBtn(
                        stringResource(R.string.external_copy), onCopy,
                        fill = if (state.copyBlock == null) p.accent else p.subtleFill,
                        ink = androidx.compose.ui.graphics.Color.White,
                        enabled = state.copyBlock == null && !state.copying, size = 12.5f,
                    )
                }
            }
            Box(Modifier.fillMaxWidth().height(1.dp).background(p.divider))
            if (state.copyBlock == CopyBlock.SIGN_IN && state.failure == null) {
                Text(stringResource(R.string.external_sign_in), Modifier.padding(horizontal = 16.dp, vertical = 8.dp), style = Typo.body(13f, p.inkSecondary))
            }
            val failure = state.failure
            if (failure != null) {
                Text(stringResource(failure), Modifier.padding(horizontal = 16.dp, vertical = 12.dp), style = Typo.body(14f, p.error))
            }
            // A file that could not be read shows only why, an empty one nothing; one whose copy failed is still
            // there to read.
            if (state.markdown != "") {
                NoteMarkdown(state.markdown, state.name, state.textScale, onScale, Modifier.weight(1f).padding(start = 16.dp, end = 8.dp))
            }
        }
    }
}
