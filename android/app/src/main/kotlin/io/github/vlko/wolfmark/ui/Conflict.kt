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
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.getValue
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
import io.github.vlko.wolfmark.CopyChoice
import io.github.vlko.wolfmark.CopyConflictView
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.DiffKind
import io.github.vlko.wolfmark.core.EditState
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

/**
 * A conflict copy explained: what it is, how it differs from the note it is a copy of, and the way to either of
 * them. The phone removes no note – how to be rid of the copy on the computer is said, not done.
 */
@Composable
fun CopyConflictScreen(view: CopyConflictView, a: Actions) {
    val p = LocalPalette.current
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        Row(Modifier.fillMaxWidth().height(48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.conflict_copy).uppercase(), style = Typo.header(19f, p.inkSecondary))
            Spacer(Modifier.weight(1f))
            IconBtn(Icons.Close, stringResource(R.string.image_close), a::closeCopyConflict)
        }
        Text(view.copy.title.ifEmpty { view.copy.path.fileName }, style = TextStyle(fontSize = 17.sp, color = p.ink))
        Caps(view.copy.path.relativePath, 10.5f, p.inkTertiary, Modifier.padding(top = 2.dp))
        val body = TextStyle(fontSize = 13.5.sp, lineHeight = 19.sp, color = p.inkSecondary)
        Text(stringResource(R.string.conflict_copy_explained, view.marker, view.originalName), Modifier.padding(top = 10.dp), style = body)
        val lines = view.lines
        Text(
            stringResource(
                when {
                    view.original == null || lines == null -> R.string.conflict_copy_alone
                    lines.isEmpty() -> R.string.conflict_copy_same
                    else -> R.string.conflict_copy_differs
                },
            ),
            Modifier.padding(top = 8.dp, bottom = 10.dp), style = body.copy(color = p.ink),
        )
        if (!lines.isNullOrEmpty()) {
            Row(Modifier.padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                Legend(mineColour(p), stringResource(R.string.conflict_copy_only_copy))
                Legend(theirsColour(p), stringResource(R.string.conflict_copy_only_note))
            }
        }
        Box(Modifier.fillMaxWidth().height(1.dp).background(p.divider))
        LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
            itemsIndexed(lines.orEmpty()) { _, line -> DiffRow(line) }
        }
        Box(Modifier.fillMaxWidth().height(1.dp).background(p.divider))
        if (view.busy) LinearProgressIndicator(Modifier.fillMaxWidth().height(2.dp), color = p.accent, trackColor = p.window)
        view.message?.let { Text(it, Modifier.padding(top = 6.dp), style = body.copy(color = p.error)) }
        val enabled = !view.busy
        // An edit waiting on the phone stands in the way of every way out: what it is, why, and the way to it.
        view.waiting?.let { waiting ->
            val what = stringResource(
                when (waiting.state) {
                    EditState.CONFLICT -> R.string.conflict_copy_waiting_conflict
                    EditState.DRAFT -> R.string.conflict_copy_waiting_draft
                    EditState.READY -> R.string.conflict_copy_waiting_unsent
                },
            )
            val who = stringResource(if (waiting.onCopy) R.string.conflict_copy_waiting_copy else R.string.conflict_copy_waiting_note)
            Column(Modifier.fillMaxWidth().padding(top = 8.dp).background(p.subtleFill).padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(stringResource(R.string.conflict_copy_waiting_first, who, what) + (waiting.error?.let { " ($it)" } ?: ""), style = body.copy(color = p.ink))
                FlatBtn(stringResource(R.string.conflict_copy_waiting_open), a::openWaitingEdit, Modifier.fillMaxWidth(), fill = p.ink, ink = p.window, enabled = enabled, size = 12.5f)
            }
        }
        // What changes a note is asked twice: the first tap turns the button into the question (as the desktop's trash does).
        var asked by remember(view.copy.path) { mutableStateOf<CopyChoice?>(null) }

        @Composable
        fun Way(choice: CopyChoice, label: Int, question: Int?, modifier: Modifier, strong: Boolean = false) {
            val asking = asked == choice
            FlatBtn(
                stringResource(if (asking && question != null) question else label),
                { if (question == null || asking) a.resolveCopyConflict(choice) else asked = choice },
                modifier,
                fill = when {
                    asking -> p.error
                    strong -> p.ink
                    else -> p.subtleFill
                },
                ink = if (asking) Color.White else if (strong) p.window else p.ink, enabled = enabled, size = 12.5f,
            )
        }
        Column(Modifier.padding(top = 10.dp, bottom = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                view.original?.let { note -> FlatBtn(stringResource(R.string.conflict_copy_open_note), { a.open(note) }, Modifier.weight(1f), enabled = enabled, size = 12.5f) }
                FlatBtn(stringResource(R.string.conflict_copy_open_copy), { a.open(view.copy) }, Modifier.weight(1f), enabled = enabled, size = 12.5f)
            }
            Caps(stringResource(R.string.conflict_copy_ways), 11f, p.inkTertiary, Modifier.padding(top = 2.dp))
            // Two versions that differ can be made one: by hand, or by taking the copy's.
            if (view.original != null && !lines.isNullOrEmpty()) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Way(CopyChoice.BY_HAND, R.string.conflict_copy_by_hand, null, Modifier.weight(1f), strong = true)
                    Way(CopyChoice.USE_COPY, R.string.conflict_copy_use, R.string.conflict_copy_use_confirm, Modifier.weight(1f))
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Way(CopyChoice.KEEP_BOTH, R.string.conflict_copy_keep_both, null, Modifier.weight(1f))
                Way(CopyChoice.TRASH, R.string.conflict_copy_trash, R.string.conflict_copy_trash_confirm, Modifier.weight(1f))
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
