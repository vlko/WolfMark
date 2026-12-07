package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.ConflictChoice
import io.github.vlko.wolfmark.ConflictView
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.DiffKind
import io.github.vlko.wolfmark.core.DiffLine
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Palette
import io.github.vlko.wolfmark.ui.theme.Typo

/**
 * An edit that met another version of the note in OneDrive (ADR 0018): the difference line by line – what only
 * this phone has, what only OneDrive has – and the three ways out. Nothing was written when this is shown, and
 * "later" leaves it so.
 */
@Composable
fun ConflictScreen(conflict: ConflictView, state: UiState, a: Actions) {
    val p = LocalPalette.current
    val note = state.notes.firstOrNull { it.path.relativePath.equals(conflict.path, ignoreCase = true) }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        Row(Modifier.fillMaxWidth().height(48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.conflict_title).uppercase(), style = Typo.header(19f, p.inkSecondary))
            Spacer(Modifier.weight(1f))
            IconBtn(Icons.Close, stringResource(R.string.conflict_later), a::closeConflict)
        }
        Text(note?.title?.ifEmpty { null } ?: conflict.path.substringAfterLast('/'), style = TextStyle(fontSize = 17.sp, color = p.ink))
        Caps(conflict.path, 10.5f, p.inkTertiary, Modifier.padding(top = 2.dp))
        Text(
            stringResource(if (conflict.remoteMissing) R.string.conflict_missing else R.string.conflict_text),
            Modifier.padding(top = 10.dp, bottom = 10.dp),
            style = TextStyle(fontSize = 13.5.sp, lineHeight = 19.sp, color = p.inkSecondary),
        )
        if (!conflict.remoteMissing) {
            Row(Modifier.padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                Legend(mineColour(p), stringResource(R.string.conflict_mine))
                Legend(theirsColour(p), stringResource(R.string.conflict_theirs))
            }
        }
        if (conflict.busy) {
            LinearProgressIndicator(Modifier.fillMaxWidth().height(2.dp), color = p.accent, trackColor = p.window)
        } else {
            Box(Modifier.fillMaxWidth().height(1.dp).padding(top = 1.dp).background(p.divider))
        }
        LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
            itemsIndexed(conflict.lines) { _, line -> DiffRow(line) }
        }
        Box(Modifier.fillMaxWidth().height(1.dp).background(p.divider))
        conflict.message?.let { Caps(it, 11.5f, p.error, Modifier.padding(top = 8.dp)) }
        Column(Modifier.padding(vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            val enabled = !conflict.busy
            if (conflict.remoteMissing) {
                FlatBtn(stringResource(R.string.conflict_recreate), { a.resolveConflict(ConflictChoice.MINE) }, Modifier.fillMaxWidth(), fill = p.ink, ink = p.window, enabled = enabled)
                FlatBtn(stringResource(R.string.conflict_drop), { a.resolveConflict(ConflictChoice.THEIRS) }, Modifier.fillMaxWidth(), enabled = enabled)
            } else {
                // The one that loses nothing first.
                FlatBtn(stringResource(R.string.conflict_keep_both), { a.resolveConflict(ConflictChoice.BOTH) }, Modifier.fillMaxWidth(), fill = p.ink, ink = p.window, enabled = enabled)
                // Both versions in one text, to be put right in the editor.
                FlatBtn(stringResource(R.string.conflict_by_hand), { a.resolveConflict(ConflictChoice.BY_HAND) }, Modifier.fillMaxWidth(), enabled = enabled)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FlatBtn(stringResource(R.string.conflict_keep_mine), { a.resolveConflict(ConflictChoice.MINE) }, Modifier.weight(1f), enabled = enabled)
                    FlatBtn(stringResource(R.string.conflict_take_theirs), { a.resolveConflict(ConflictChoice.THEIRS) }, Modifier.weight(1f), enabled = enabled)
                }
            }
        }
    }
}

private fun mineColour(p: Palette): Color = p.accent

/** The desktop's warning yellow, dark enough to read on the paper. */
private fun theirsColour(p: Palette): Color = if (p.window.red > 0.5f) Color(0xFFC77A0A) else Color(0xFFF2B705)

@Composable
private fun Legend(colour: Color, label: String) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(10.dp).background(colour))
        Caps(label, 11.5f, LocalPalette.current.inkSecondary, Modifier.padding(start = 6.dp))
    }
}

/** One line of the difference: a bar in the colour of the side that has it, the text plain. */
@Composable
private fun DiffRow(line: DiffLine) {
    val p = LocalPalette.current
    if (line.kind == DiffKind.GAP) {
        val count = line.text.toIntOrNull() ?: 0
        Caps("⋯ " + pluralStringResource(R.plurals.conflict_gap, count, count), 10.5f, p.inkTertiary, Modifier.padding(start = 12.dp, top = 5.dp, bottom = 5.dp))
        return
    }
    val colour = when (line.kind) {
        DiffKind.MINE -> mineColour(p)
        DiffKind.THEIRS -> theirsColour(p)
        else -> null
    }
    Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min).background(colour?.copy(alpha = 0.12f) ?: Color.Transparent)) {
        Box(Modifier.width(4.dp).fillMaxHeight().background(colour ?: Color.Transparent))
        Text(
            line.text.ifEmpty { " " },
            Modifier.padding(start = 8.dp, end = 4.dp, top = 2.dp, bottom = 2.dp),
            style = TextStyle(fontSize = 13.5.sp, lineHeight = 19.sp, color = if (colour == null) p.inkSecondary else p.text),
        )
    }
}
