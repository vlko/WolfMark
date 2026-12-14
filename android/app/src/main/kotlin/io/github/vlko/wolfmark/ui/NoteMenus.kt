package io.github.vlko.wolfmark.ui

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo

@Composable
private fun Choice(label: Int, onClick: () -> Unit) {
    val p = LocalPalette.current
    DropdownMenuItem(text = { Text(stringResource(label), style = Typo.body(14.5f, p.ink)) }, onClick = onClick)
}

/** Hands the open note to another app – as its text, or as the `.md` file (M12-25). */
@Composable
fun ShareMenu(a: Actions, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    var open by remember { mutableStateOf(false) }
    Box(modifier) {
        IconBtn(Icons.Share, stringResource(R.string.share_note), { open = true }, Modifier.size(32.dp), size = 15.dp)
        DropdownMenu(open, { open = false }, containerColor = p.window) {
            Choice(R.string.share_as_text) {
                open = false
                a.shareNote(false)
            }
            Choice(R.string.share_as_file) {
                open = false
                a.shareNote(true)
            }
        }
    }
}

/**
 * A picture into the note being edited (M12-23): taken now, or picked with the system's photo picker – which needs
 * no permission, the app sees only the picture that was picked.
 */
@Composable
fun PictureMenu(a: Actions, enabled: Boolean, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    var open by remember { mutableStateOf(false) }
    var photo by rememberSaveable { mutableStateOf<Uri?>(null) }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri -> uri?.let(a::insertPicture) }
    val take = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { taken -> if (taken) photo?.let(a::insertPicture) }
    Box(modifier) {
        IconBtn(Icons.Picture, stringResource(R.string.add_picture), { open = true }, Modifier.size(32.dp), size = 16.dp, enabled = enabled)
        DropdownMenu(open, { open = false }, containerColor = p.window) {
            Choice(R.string.picture_camera) {
                open = false
                // A phone without a camera app: nothing happens.
                a.cameraTarget()?.let { target ->
                    photo = target
                    runCatching { take.launch(target) }
                }
            }
            Choice(R.string.picture_gallery) {
                open = false
                runCatching { pick.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }
            }
        }
    }
}
