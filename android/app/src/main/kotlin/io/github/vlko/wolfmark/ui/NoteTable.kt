package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.core.LineState
import io.github.vlko.wolfmark.core.MarkdownLineLexer
import io.github.vlko.wolfmark.core.MarkdownToken
import io.github.vlko.wolfmark.core.MarkdownTokenKind
import io.github.vlko.wolfmark.core.TableAlign
import io.github.vlko.wolfmark.core.TableColumns
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Palette
import kotlin.math.ceil
import kotlin.math.roundToInt

/**
 * A table of a note as the desktop draws it (`TableElementGenerator`): a grid – the header bold on a tinted row, a
 * rule between every two columns, a heavier one under the header and light ones between the rows, a frame around.
 * Columns are as wide as their text; when the table does not fit, the wide ones narrow and their text wraps.
 *
 * @param source the table's Markdown: the header line, the delimiter line, the rows
 */
@Composable
fun NoteTable(source: String, style: TextStyle, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val lines = source.split('\n').map { TableColumns.withoutQuote(it).trim() }.filter { it.isNotEmpty() } // in a quote: every line but the first comes with its marker
    val aligns = lines.getOrNull(1)?.let(TableColumns::alignments)
    if (lines.size < 2 || aligns == null) {
        // Not a table after all: shown as it was written.
        Text(source, modifier, style = style)
        return
    }
    val rows = (listOf(lines[0]) + lines.drop(2)).map(TableColumns::cells)
    val columns = maxOf(aligns.size, rows.maxOf { it.size })
    val geometry = remember { Geometry() }
    val rule = p.muted.copy(alpha = 0.55f)
    val headerFill = p.codeBackground

    Layout(
        content = {
            for ((r, row) in rows.withIndex()) {
                for (c in 0 until columns) {
                    Text(
                        cellText(row.getOrElse(c) { "" }, p),
                        Modifier.padding(horizontal = PAD_X.dp, vertical = PAD_Y.dp),
                        style = if (r == 0) style.copy(fontWeight = FontWeight.Bold) else style,
                        textAlign = when (aligns.getOrElse(c) { TableAlign.LEFT }) {
                            TableAlign.CENTER -> TextAlign.Center
                            TableAlign.RIGHT -> TextAlign.End
                            TableAlign.LEFT -> TextAlign.Start
                        },
                    )
                }
            }
        },
        modifier = modifier.padding(vertical = 6.dp).drawBehind {
            val xs = geometry.columns
            val ys = geometry.rows
            if (xs.size < 2 || ys.size < 2) return@drawBehind
            val width = xs.last()
            val height = ys.last()
            drawRect(headerFill, Offset.Zero, Size(width, ys[1]))
            val thin = 0.75.dp.toPx()
            for (c in 1 until xs.size - 1) drawLine(rule, Offset(xs[c], 0f), Offset(xs[c], height), 1.dp.toPx())
            for (r in 1 until ys.size - 1) drawLine(rule, Offset(0f, ys[r]), Offset(width, ys[r]), if (r == 1) 1.5.dp.toPx() else thin)
            // The frame.
            val edge = 1.dp.toPx()
            drawLine(rule, Offset(0f, 0f), Offset(width, 0f), edge)
            drawLine(rule, Offset(0f, height), Offset(width, height), edge)
            drawLine(rule, Offset(0f, 0f), Offset(0f, height), edge)
            drawLine(rule, Offset(width, 0f), Offset(width, height), edge)
        },
    ) { measurables, constraints ->
        // Each column as wide as its widest cell; when that is more than there is, the wide ones give way.
        val natural = (0 until columns).map { c ->
            (rows.indices).maxOf { r -> measurables[r * columns + c].maxIntrinsicWidth(Constraints.Infinity) }.toDouble() + 1
        }
        val available = if (constraints.hasBoundedWidth) constraints.maxWidth.toDouble() else natural.sum()
        val widths = TableColumns.fit(natural, available, (2 * PAD_X + 24).dp.toPx().toDouble()).map { ceil(it).toInt() }
        val placeables = measurables.mapIndexed { i, m -> m.measure(Constraints.fixedWidth(widths[i % columns])) }
        val heights = rows.indices.map { r -> (0 until columns).maxOf { c -> placeables[r * columns + c].height } }

        val xs = FloatArray(columns + 1)
        for (c in 0 until columns) xs[c + 1] = xs[c] + widths[c]
        val ys = FloatArray(rows.size + 1)
        for (r in rows.indices) ys[r + 1] = ys[r] + heights[r]
        geometry.columns = xs
        geometry.rows = ys

        layout(xs.last().roundToInt().coerceAtMost(constraints.maxWidth.takeIf { constraints.hasBoundedWidth } ?: Int.MAX_VALUE), ys.last().roundToInt()) {
            for (r in rows.indices) {
                for (c in 0 until columns) placeables[r * columns + c].place(xs[c].roundToInt(), ys[r].roundToInt())
            }
        }
    }
}

/** Where the rules go: the edges of the columns and of the rows, found when the table is laid out. */
private class Geometry {
    var columns = FloatArray(0)
    var rows = FloatArray(0)
}

private const val PAD_X = 8
private const val PAD_Y = 4

/**
 * The text of a cell with its Markdown applied and its markers gone – bold, italic, strikethrough, code and the
 * text of links, by the lexer the editor colours with.
 */
private fun cellText(cell: String, p: Palette): AnnotatedString {
    val tokens = ArrayList<MarkdownToken>()
    MarkdownLineLexer.tokenize(cell, LineState.NORMAL, tokens)
    val hidden = BooleanArray(cell.length)
    for (t in tokens) {
        if (t.kind == MarkdownTokenKind.SYNTAX || t.kind == MarkdownTokenKind.LINK_URL) {
            for (i in t.start until minOf(t.end, cell.length)) hidden[i] = true
        }
    }
    // Where each character of the cell lands in the text that is shown.
    val shown = IntArray(cell.length + 1)
    var n = 0
    for (i in cell.indices) {
        shown[i] = n
        if (!hidden[i]) n++
    }
    shown[cell.length] = n
    return buildAnnotatedString {
        for (i in cell.indices) if (!hidden[i]) append(cell[i])
        for (t in tokens) {
            val style = when (t.kind) {
                MarkdownTokenKind.STRONG -> SpanStyle(fontWeight = FontWeight.Bold)
                MarkdownTokenKind.EMPHASIS -> SpanStyle(fontStyle = FontStyle.Italic)
                MarkdownTokenKind.STRIKETHROUGH -> SpanStyle(textDecoration = TextDecoration.LineThrough)
                MarkdownTokenKind.INLINE_CODE -> SpanStyle(color = p.code, fontFamily = FontFamily.Monospace, background = p.codeBackground)
                MarkdownTokenKind.LINK_TEXT, MarkdownTokenKind.WIKI_LINK, MarkdownTokenKind.AUTO_LINK -> SpanStyle(color = p.link)
                else -> null
            } ?: continue
            val from = shown[t.start.coerceIn(0, cell.length)]
            val to = shown[t.end.coerceIn(0, cell.length)]
            if (to > from) addStyle(style, from, to)
        }
    }
}
