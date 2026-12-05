package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.input.TextFieldLineLimits
import androidx.compose.foundation.text.input.rememberTextFieldState
import androidx.compose.material3.Icon
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.NoteContent
import io.github.vlko.wolfmark.core.TagName
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo

/**
 * Another tag for the open note: none, one of the tags there are, or a new one typed in (letters, digits and '-',
 * as on the desktop). Laid over the screen from the top, so the keyboard of the new-tag field has room below.
 */
@Composable
fun TagPicker(state: UiState, a: Actions) {
    val p = LocalPalette.current
    val current = state.open?.note?.path?.tag
    val shape = RoundedCornerShape(6.dp)
    Box(
        Modifier.fillMaxSize().background(p.ink.copy(alpha = 0.35f))
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = a::closeTagPicker),
        contentAlignment = Alignment.TopCenter,
    ) {
        Column(
            Modifier.padding(top = 56.dp, start = 24.dp, end = 24.dp).fillMaxWidth().shadow(8.dp, shape).clip(shape).background(p.window)
                .border(1.dp, p.divider, shape)
                // Taps on the panel are its own.
                .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = {})
                .padding(horizontal = 14.dp, vertical = 10.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.tag_change).uppercase(), style = Typo.header(17f, p.inkSecondary))
                Spacer(Modifier.weight(1f))
                IconBtn(Icons.Close, stringResource(R.string.back), a::closeTagPicker, enabled = !state.tagBusy)
            }
            Box(Modifier.fillMaxWidth().height(2.dp).padding(top = 1.dp).background(p.divider))
            if (state.tagBusy) {
                // The rename is a few calls to OneDrive: seconds in which nothing else on this panel can be done –
                // said plainly, in place of the list, so the app does not look stuck.
                Row(Modifier.fillMaxWidth().padding(vertical = 28.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.Center) {
                    CircularProgressIndicator(Modifier.size(22.dp), color = p.accent, strokeWidth = 2.5.dp)
                    Text(stringResource(R.string.tag_changing), Modifier.padding(start = 12.dp), style = TextStyle(fontSize = 15.sp, color = p.ink))
                }
                return@Column
            }
            state.tagMessage?.let {
                Text(
                    it,
                    Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 4.dp).clip(RoundedCornerShape(3.dp)).background(p.error.copy(alpha = 0.12f)).padding(horizontal = 10.dp, vertical = 8.dp),
                    style = TextStyle(fontSize = 14.sp, lineHeight = 19.sp, color = p.error),
                )
            }
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 300.dp)) {
                item { TagRow(stringResource(R.string.no_tag), p.tag(state.colors.of(null)), current == null, !state.tagBusy) { a.changeTag(null) } }
                // Not the tag of the imports from Claude Code: a note under it is one the import rewrites.
                items(state.tags.filter { TagName.key(it) != TagName.key(NoteContent.CLAUDE_CODE_TAG) }) { tag ->
                    val chosen = current != null && TagName.key(current) == TagName.key(tag)
                    TagRow(tag, p.tag(state.colors.of(tag)), chosen, !state.tagBusy) { a.changeTag(tag) }
                }
            }
            Box(Modifier.fillMaxWidth().height(1.dp).background(p.divider))
            val field = rememberTextFieldState()
            val typed = TagName.normalize(field.text.toString().trim())
            val valid = TagName.isValid(typed)
            Row(Modifier.padding(top = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.weight(1f).height(34.dp).clip(RoundedCornerShape(3.dp)).background(p.subtleFill).padding(horizontal = 10.dp), contentAlignment = Alignment.CenterStart) {
                    if (field.text.isEmpty()) Text(stringResource(R.string.tag_new), style = TextStyle(fontSize = 14.sp, color = p.inkTertiary))
                    BasicTextField(
                        state = field,
                        modifier = Modifier.fillMaxWidth(),
                        enabled = !state.tagBusy,
                        textStyle = TextStyle(fontSize = 14.sp, color = p.ink),
                        lineLimits = TextFieldLineLimits.SingleLine,
                        cursorBrush = SolidColor(p.accent),
                    )
                }
                Spacer(Modifier.width(8.dp))
                FlatBtn(stringResource(R.string.tag_use), { a.changeTag(typed) }, fill = p.ink, ink = p.window, enabled = valid && !state.tagBusy)
            }
            if (typed.isNotEmpty() && !valid) Caps(stringResource(R.string.tag_invalid), 10.5f, p.error, Modifier.padding(top = 6.dp))
            Text(stringResource(R.string.tag_hint), Modifier.padding(top = 8.dp, bottom = 2.dp), style = TextStyle(fontSize = 12.sp, lineHeight = 16.sp, color = p.inkTertiary))
        }
    }
}

@Composable
private fun TagRow(label: String, colour: Color, chosen: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val p = LocalPalette.current
    Row(
        Modifier.fillMaxWidth().height(40.dp).clip(RoundedCornerShape(3.dp)).clickable(enabled = enabled, role = Role.Button, onClick = onClick).padding(horizontal = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(12.dp).background(colour))
        Caps(label, 14f, p.ink, Modifier.padding(start = 10.dp).weight(1f))
        if (chosen) Icon(Icons.Check, null, Modifier.size(16.dp), tint = p.accent)
    }
}
