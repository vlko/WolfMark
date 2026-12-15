package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.platform.UriHandler
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.DayPageView
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.DayEvent
import io.github.vlko.wolfmark.core.DayEventKind
import io.github.vlko.wolfmark.core.DayLane
import io.github.vlko.wolfmark.core.DayStrip
import io.github.vlko.wolfmark.core.DayStripLayout
import io.github.vlko.wolfmark.core.QuoteFolds
import io.github.vlko.wolfmark.core.ReaderText
import io.github.vlko.wolfmark.core.TagColors
import io.github.vlko.wolfmark.ui.theme.LeadTime
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo
import kotlinx.coroutines.launch

private val TimeWidth = 46.dp
private val LaneStep = 12.dp
private val LaneGap = 8.dp

/** "DAY PAGE · NOTES 2 · CLAUDE CODE 3 · 46 MIN" under the buttons of the header – the word before the number, as on the desktop. */
@Composable
fun dayPageSummary(view: DayPageView): String {
    val parts = ArrayList<String>()
    parts.add(stringResource(R.string.day_page))
    if (view.page.noteCount > 0) parts.add("${stringResource(R.string.day_notes)} ${view.page.noteCount}")
    if (view.page.turnCount > 0) {
        parts.add("Claude Code ${view.page.turnCount}")
        if (view.page.workedSeconds >= 60) parts.add(worked(view.page.workedSeconds))
    }
    return parts.joinToString(" · ").uppercase()
}

/** "46 min", "2 h 5 min" – the units of a turn's own duration. */
private fun worked(seconds: Int): String {
    val minutes = (seconds + 30) / 60
    return when {
        minutes < 60 -> "$minutes min"
        minutes % 60 == 0 -> "${minutes / 60} h"
        else -> "${minutes / 60} h ${minutes % 60} min"
    }
}

/**
 * The day page (M12-30, ADR 0022, as the desktop's): the 24 hours at a glance and, under them, the day as one
 * timeline to read – notes whole where they were created, a short entry where one was changed later, every Claude
 * Code prompt at its own time with the end of its turn as an event of its own, sessions that ran at once in lanes.
 * Read only: a tap on the header of an event opens its note.
 */
@Composable
fun DayPageScreen(state: UiState, view: DayPageView, a: Actions, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val list = rememberLazyListState()
    val scope = rememberCoroutineScope()
    // Another day starts at its top; the same day read again stays where it is.
    LaunchedEffect(view.day) { list.scrollToItem(0) }
    // The notes changed under the page (a sync, an edit sent): its day is read again.
    var seen by remember { mutableStateOf(state.notes) }
    LaunchedEffect(state.notes) {
        if (seen !== state.notes) {
            seen = state.notes
            a.reloadDayPage()
        }
    }
    // Long notes opened by hand, by what they are (the place of an event changes when the day is read again).
    var opened by remember(view.day) { mutableStateOf(emptySet<String>()) }

    Column(modifier) {
        Box(Modifier.fillMaxWidth().height(2.dp).background(p.ink))
        if (view.loading) {
            LinearProgressIndicator(Modifier.fillMaxWidth().height(2.dp), color = p.accent, trackColor = p.window)
        } else {
            Spacer(Modifier.height(2.dp))
        }
        // What the day holds, in a line of its own: beside the date it left the date no room on a phone.
        Text(dayPageSummary(view), Modifier.padding(top = 4.dp), style = Typo.header(13f, p.inkSecondary, 0.6f), maxLines = 1, overflow = TextOverflow.Ellipsis)
        val visible by remember(view.page) {
            derivedStateOf {
                list.layoutInfo.visibleItemsInfo.let { items ->
                    if (items.isEmpty()) null else DayStrip.visibleSpan(view.page, items.first().index, items.last().index)
                }
            }
        }
        DayStripView(view, state.colors, visible, Modifier.padding(top = 4.dp, bottom = 6.dp)) { index ->
            scope.launch { list.animateScrollToItem(index) }
        }
        if (view.page.isEmpty) {
            if (!view.loading) {
                Text(
                    stringResource(R.string.day_empty).uppercase(),
                    Modifier.fillMaxWidth().padding(top = 56.dp),
                    style = Typo.lead(20f, p.inkSecondary, 1f),
                    textAlign = androidx.compose.ui.text.style.TextAlign.Center,
                )
            }
            return@Column
        }
        LazyColumn(Modifier.weight(1f), state = list) {
            itemsIndexed(view.page.events, key = { index, e -> "$index ${e.path} ${e.kind}" }) { index, event ->
                val id = "${event.path}#${event.kind}#${event.sourceLine}"
                DayEventRow(
                    event, index, view.bodies.getOrElse(index) { event.body.joinToString("\n") }, view.page.laneCount, state.colors, state.textScale,
                    expanded = id in opened,
                    onToggle = { opened = if (id in opened) opened - id else opened + id },
                    onOpen = { a.openDayEvent(index) },
                    onImage = a::openImage,
                )
            }
        }
    }
}

/**
 * The 24 hours as a strip of a constant height (the desktop's `DayStripView`): notes and turns as bands in their
 * tags' colours – a zone only for what the day has – the time outside the working hours striped as a past day of
 * the week band, a mark for now and a frame over the part of the day that is in view. A tap scrolls the page there.
 */
@Composable
private fun DayStripView(view: DayPageView, colors: TagColors, visible: Pair<Int, Int>?, modifier: Modifier = Modifier, onPick: (Int) -> Unit) {
    val p = LocalPalette.current
    val measurer = rememberTextMeasurer()
    val label = Typo.caps(9f, p.inkTertiary)
    Canvas(
        modifier.fillMaxWidth().height(DayStripLayout.HEIGHT.dp).pointerInput(view.strip) {
            detectTapGestures { at ->
                val width = (size.width / density).toDouble()
                val bars = DayStripLayout.bars(view.strip, width)
                val index = DayStripLayout.eventAt(view.strip, bars, (at.x / density).toDouble(), (at.y / density).toDouble(), width)
                if (index >= 0) onPick(index)
            }
        },
    ) {
        val unit = density // pixels to a dp: the layout is in dp
        val width = (size.width / unit).toDouble()
        fun px(dp: Double) = (dp * unit).toFloat()
        val zonesTop = px(DayStripLayout.ZONES_TOP)
        val zonesHeight = px(DayStripLayout.ZONES_HEIGHT)

        // Outside the working hours: the empty cell's grey under stripes of the paper, as a past day of the week band.
        for ((from, to) in view.offHours) {
            val left = px(DayStripLayout.x(from, width))
            val right = px(DayStripLayout.x(to, width))
            if (right <= left) continue
            drawRect(p.emptyCell, Offset(left, zonesTop), Size(right - left, zonesHeight))
            clipRect(left, zonesTop, right, zonesTop + zonesHeight) {
                val step = 5.dp.toPx()
                var x = left - zonesHeight
                while (x < right) {
                    drawLine(p.pastHatch, Offset(x, zonesTop + zonesHeight), Offset(x + zonesHeight, zonesTop), 2.dp.toPx())
                    x += step
                }
            }
        }

        // The hours: a hair for each, a darker one and its number every third.
        for (hour in 0..24) {
            val x = px(DayStripLayout.x(hour * 60, width)).coerceAtMost(size.width - 1)
            val major = hour % 3 == 0
            drawLine(p.divider.copy(alpha = if (major) 1f else 0.55f), Offset(x, px(DayStripLayout.LABEL_HEIGHT)), Offset(x, zonesTop + zonesHeight), 1.dp.toPx())
            if (major) {
                val text = measurer.measure(hour.toString(), label)
                drawText(text, topLeft = Offset(if (hour == 24) x - text.size.width - 2.dp.toPx() else x + 2.dp.toPx(), 0f))
            }
        }

        for (bar in DayStripLayout.bars(view.strip, width)) {
            val radius = minOf(2.dp.toPx(), px(bar.height) / 2)
            drawRoundRect(
                p.tag(colors.of(bar.band.tag)), Offset(px(bar.x), px(bar.y)), Size(px(bar.width), px(bar.height)),
                CornerRadius(radius, radius), alpha = bar.opacity.toFloat(),
            )
        }

        view.strip.now?.let { now ->
            val x = px(DayStripLayout.x(now, width)).coerceAtMost(size.width - 2.dp.toPx())
            drawLine(p.accent, Offset(x, px(DayStripLayout.LABEL_HEIGHT)), Offset(x, zonesTop + zonesHeight), 2.dp.toPx())
        }

        // The part of the day in view: a box around it, as the window of a minimap.
        visible?.let { (from, to) ->
            val (x, w) = DayStripLayout.frame(from, to, width)
            val corner = CornerRadius(3.dp.toPx(), 3.dp.toPx())
            val topLeft = Offset(px(x), px(DayStripLayout.FRAME_TOP))
            val box = Size(px(w), px(DayStripLayout.FRAME_HEIGHT))
            drawRoundRect(p.ink.copy(alpha = 0.12f), topLeft, box, corner)
            drawRoundRect(p.ink, topLeft, box, corner, style = Stroke(1.5.dp.toPx()))
        }
    }
}

/** One event of the timeline: its time, the lanes of the sessions running past it, its header and its text. */
@Composable
private fun DayEventRow(
    event: DayEvent, index: Int, markdown: String, laneCount: Int, colors: TagColors, scale: Float,
    expanded: Boolean, onToggle: () -> Unit, onOpen: () -> Unit, onImage: (String) -> Unit,
) {
    val p = LocalPalette.current
    // The end of a turn and a note's later change are quieter than where something starts.
    val quiet = event.kind == DayEventKind.TURN_END || event.kind == DayEventKind.NOTE_EDIT
    // The lanes are the sessions': Claude Code's colour, whatever event they run past.
    val lane = p.tag(colors.of(io.github.vlko.wolfmark.core.NoteContent.CLAUDE_CODE_TAG))
    val window = p.window
    val rule = p.muted.copy(alpha = 0.45f)
    val top = if (event.joined) 2.dp else 12.dp
    val fold = event.fold
    Row(
        Modifier.fillMaxWidth().drawBehind {
            // A rule parts two events – not the end of a turn from its own prompt right above it.
            if (index > 0 && !event.joined) drawLine(rule, Offset(0f, 0f), Offset(size.width, 0f), 1.dp.toPx())
            // The lanes: a dot where a turn starts, a ring where it ends, a dashed tail under one with no end yet.
            val middle = top.toPx() + 10.dp.toPx()
            val stroke = 3.dp.toPx()
            for ((l, mark) in event.lanes.withIndex()) {
                val x = (TimeWidth + LaneGap / 2 + LaneStep * l + LaneStep / 2).toPx()
                when (mark) {
                    DayLane.NONE -> Unit
                    DayLane.RUN -> drawLine(lane, Offset(x, 0f), Offset(x, size.height), stroke, StrokeCap.Butt)
                    DayLane.START -> {
                        drawLine(lane, Offset(x, middle), Offset(x, size.height), stroke, StrokeCap.Butt)
                        drawCircle(lane, 4.5.dp.toPx(), Offset(x, middle))
                    }
                    DayLane.END -> {
                        drawLine(lane, Offset(x, 0f), Offset(x, middle), stroke, StrokeCap.Butt)
                        drawCircle(window, 4.dp.toPx(), Offset(x, middle))
                        drawCircle(lane, 4.dp.toPx(), Offset(x, middle), style = Stroke(stroke))
                    }
                    DayLane.INTERRUPTED -> {
                        // Stopped by the user: a ring struck through – no lane, the turn has no end of its own.
                        drawCircle(window, 4.5.dp.toPx(), Offset(x, middle))
                        drawCircle(lane, 4.5.dp.toPx(), Offset(x, middle), style = Stroke(2.dp.toPx()))
                        drawLine(lane, Offset(x - 5.5.dp.toPx(), middle + 5.5.dp.toPx()), Offset(x + 5.5.dp.toPx(), middle - 5.5.dp.toPx()), 2.dp.toPx())
                    }
                    DayLane.OPEN -> {
                        drawLine(lane, Offset(x, middle), Offset(x, size.height - 6.dp.toPx()), stroke, pathEffect = PathEffect.dashPathEffect(floatArrayOf(4.dp.toPx(), 4.dp.toPx())))
                        drawCircle(lane, 4.5.dp.toPx(), Offset(x, middle))
                    }
                }
            }
        }.padding(top = top, bottom = 10.dp),
    ) {
        Column(Modifier.width(TimeWidth), horizontalAlignment = Alignment.End) {
            LeadTime(event.hours, event.minutes, if (quiet) 16f else 22f, if (quiet) p.inkTertiary else p.inkSecondary)
            if (fold != null) {
                // Under the time of a long note: the toggle that opens it (with the number of hidden lines) or folds it again.
                Text(
                    if (expanded) "▾" else "▸ +${event.body.size - fold}",
                    Modifier.padding(top = 4.dp).clickable(role = Role.Button, onClick = onToggle).padding(vertical = 4.dp),
                    style = Typo.body(12.5f, p.link), maxLines = 1,
                )
            }
        }
        Spacer(Modifier.width(LaneGap + LaneStep * laneCount))
        Column(Modifier.weight(1f)) {
            Row(Modifier.fillMaxWidth().clickable(role = Role.Button, onClick = onOpen).padding(bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                if (event.kind != DayEventKind.TURN_END) {
                    Box(Modifier.padding(end = 7.dp).size(9.dp).background(p.tag(colors.of(event.tag))))
                }
                // A turn the user stopped says "tag · project · interrupted · 40 s": too long for a phone – the end
                // of it, the time it took, was cut off. The tag is left to its swatch here.
                val tag = event.tag
                val header = if (event.until != null && !event.project.isNullOrEmpty() && !tag.isNullOrEmpty()) event.header.removePrefix("$tag · ") else event.header
                Text(header, Modifier.weight(1f), style = Typo.header(14.5f, if (quiet) p.inkSecondary else p.ink), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(stringResource(R.string.day_open) + " ↗", Modifier.padding(start = 8.dp), style = Typo.body(12f, p.link), maxLines = 1)
            }
            val shown = remember(markdown, fold, expanded) {
                if (fold != null && !expanded) markdown.split('\n').take(fold).joinToString("\n") else markdown
            }
            DayMarkdown(shown, scale, onImage)
            if (fold != null && !expanded) {
                // A quiet mark that the text goes on; a tap opens it too.
                Text("⋯", Modifier.clickable(role = Role.Button, onClick = onToggle).padding(end = 24.dp, top = 2.dp, bottom = 2.dp), style = Typo.body(15f, p.inkTertiary))
            }
        }
    }
}

/**
 * The text of an event as the reader shows a note, at its own height – the list scrolls it. Long quotes (the trace
 * and the answer of a turn) are folded as in a note; the link under one opens it, the link after an opened one
 * folds it again.
 */
@Composable
private fun DayMarkdown(markdown: String, scale: Float, onImage: (String) -> Unit) {
    if (markdown.isBlank()) return
    var openFolds by remember(markdown) { mutableStateOf(emptySet<Int>()) }
    val more = stringResource(R.string.fold_more)
    val less = stringResource(R.string.fold_less)
    val shown = remember(markdown, openFolds, more, less) { QuoteFolds.collapse(ReaderText.ownLines(markdown), openFolds, less) { hidden -> more.format(hidden) } }
    val links = LocalUriHandler.current
    val foldLinks = remember(links) {
        object : UriHandler {
            override fun openUri(uri: String) {
                val fold = QuoteFolds.linkTarget(uri)
                when (fold) {
                    null -> links.openUri(uri)
                    in openFolds -> openFolds = openFolds - fold
                    else -> openFolds = openFolds + fold
                }
            }
        }
    }
    CompositionLocalProvider(LocalUriHandler provides foldLinks) {
        ReaderMarkdown(shown, scale, onImage)
    }
}
