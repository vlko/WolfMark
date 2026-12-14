package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.TaskLines
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo

/**
 * The box of a task: empty, or ticked. With [onToggle] a tap on it – a finger-sized area around it – ticks the
 * task off or back on (M12-22); without, it only shows.
 */
@Composable
fun TaskBox(
    done: Boolean, size: Dp, onToggle: (() -> Unit)?, modifier: Modifier = Modifier,
    width: Dp = size + 14.dp, height: Dp = size + 14.dp, lift: Dp = 0.dp,
) {
    val p = LocalPalette.current
    val label = stringResource(if (done) R.string.task_untick else R.string.task_tick)
    Box(
        modifier.width(width).height(height).clip(RoundedCornerShape(3.dp))
            .then(if (onToggle != null) Modifier.clickable(onClickLabel = label, role = Role.Checkbox, onClick = onToggle) else Modifier),
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier.offset(y = lift).size(size).border(1.5.dp, if (done || onToggle == null) p.inkTertiary else p.inkSecondary, RoundedCornerShape(2.dp)),
            contentAlignment = Alignment.Center,
        ) {
            if (done) Icon(Icons.Check, null, Modifier.size(size * 0.82f), tint = p.accent)
        }
    }
}

private val BOX = Regex("""\[([ xX])]""")

/**
 * The box of a task in a note being read: the renderer says where in the text it shows the box is, the task is
 * known from there by how its line reads and by which of the lines reading so it is ([TaskLines]).
 *
 * @param content the Markdown the renderer was given; [offset] where the box is in it
 * @param size the side of the box; [line] the height of a line of the note's text
 * @param before called just before a tap is passed on – the page is about to be laid out again
 */
@Composable
fun ReaderTask(content: String, offset: Int, size: Dp, line: Dp, onTask: ((String, Int) -> Unit)?, before: () -> Unit) {
    class Found(val key: String?, val occurrence: Int, val done: Boolean)

    val task = remember(content, offset) {
        val at = offset.coerceIn(0, content.length)
        val start = if (at == 0) 0 else content.lastIndexOf('\n', at - 1) + 1
        val end = content.indexOf('\n', at).let { if (it < 0) content.length else it }
        val line = content.substring(start, end)
        val key = TaskLines.key(line)
        Found(key, if (key == null) 0 else TaskLines.all(content.substring(0, start)).count { it.key == key }, BOX.find(line)?.groupValues?.get(1).let { it != null && it != " " })
    }
    val key = task.key
    TaskBox(
        task.done, size,
        if (onTask != null && key != null) {
            {
                before()
                onTask(key, task.occurrence)
            }
        } else {
            null
        },
        // As high as a line of the note's text, whatever its size: the box stands beside its first line and a row
        // of tasks is no higher than a row of text.
        width = line + 4.dp, height = line,
        // Letters stand in the upper part of their line – the room under them is for the tails of g and y –, so the
        // middle of the line is below the middle of the letters. The box is lifted to stand beside the letters.
        lift = -(line * 0.09f),
    )
}

/**
 * What is still to be done, in place of the history (M12-09, the desktop's "Open tasks"): the notes with open
 * tasks by the day they were written and under each its tasks. The box ticks a task off; its text opens the note.
 */
@Composable
fun TaskList(state: UiState, a: Actions, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val notes = state.taskList
    if (notes.isEmpty()) {
        Text(stringResource(R.string.no_open_tasks), modifier.padding(vertical = 12.dp), style = Typo.body(13.5f, p.inkTertiary))
        return
    }
    val locale = currentLocale()
    LazyColumn(modifier.fillMaxSize()) {
        items(notes, key = { it.note.path.relativePath }) { entry ->
            val note = entry.note
            Column(Modifier.fillMaxWidth().padding(top = 6.dp)) {
                Row(
                    Modifier.fillMaxWidth().background(if (state.open?.note?.path == note.path) p.subtleFill else p.window)
                        .clickable { a.open(note) }.padding(vertical = 3.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(Modifier.width(3.dp).height(16.dp).background(p.tag(state.colors.of(note.path.tag))))
                    Text(note.title, Modifier.weight(1f).padding(start = 8.dp), style = Typo.body(13f, p.inkSecondary), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Caps(shortDate(note.day(), state.today, locale), 10.5f, p.inkTertiary, Modifier.padding(start = 6.dp, end = 6.dp))
                }
                for (task in entry.tasks) {
                    Row(Modifier.fillMaxWidth().padding(start = 3.dp), verticalAlignment = Alignment.CenterVertically) {
                        TaskBox(false, 15.dp, if (entry.editable) ({ a.toggleTask(note, task.key, task.occurrence) }) else null)
                        Text(
                            task.text, Modifier.weight(1f).clickable { a.open(note) }.padding(start = 4.dp, top = 5.dp, bottom = 5.dp, end = 6.dp),
                            style = Typo.body(14f, p.ink), maxLines = 2, overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
        }
    }
}

/** The switch between the history and the open tasks, with how many there are. */
@Composable
fun TasksSwitch(on: Boolean, count: Int, onChange: (Boolean) -> Unit) {
    val p = LocalPalette.current
    val label = stringResource(R.string.open_tasks)
    Row(
        Modifier.padding(start = 8.dp).height(24.dp).clip(RoundedCornerShape(3.dp)).background(if (on) p.ink else p.subtleFill)
            .clickable(onClickLabel = label, role = Role.Switch) { onChange(!on) }.padding(horizontal = 7.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Icons.Check, label, Modifier.size(12.dp), tint = if (on) p.window else p.inkSecondary)
        Caps(count.toString(), 12f, if (on) p.window else p.ink, Modifier.padding(start = 4.dp))
    }
}
