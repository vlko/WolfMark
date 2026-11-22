package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.contextmenu.data.TextContextMenuItem
import androidx.compose.foundation.text.contextmenu.data.TextContextMenuSession
import androidx.compose.foundation.text.contextmenu.provider.LocalTextContextMenuToolbarProvider
import androidx.compose.foundation.text.contextmenu.provider.TextContextMenuDataProvider
import androidx.compose.foundation.text.contextmenu.provider.TextContextMenuProvider
import androidx.compose.foundation.text.input.TextFieldState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntRect
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Popup
import androidx.compose.ui.window.PopupPositionProvider
import androidx.compose.ui.window.PopupProperties
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.core.FormatCommand
import io.github.vlko.wolfmark.core.MarkdownEditing
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import kotlinx.coroutines.CancellableContinuation
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlin.coroutines.resume
import kotlin.math.roundToInt

/**
 * The menu over a selection in the editor (M12-14): what the system offers there – cut, copy, paste – and under it
 * the formatting of the desktop's editor, applied to the selected text. It replaces the system's floating toolbar
 * for the text field inside [content]; it never takes the focus, so the keyboard and the selection stay.
 */
@Composable
fun WithFormatMenu(field: TextFieldState, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    val menu = remember { FormatMenuProvider() }
    var anchor by remember { mutableStateOf<LayoutCoordinates?>(null) }
    Box(modifier.onGloballyPositioned { anchor = it }) {
        CompositionLocalProvider(LocalTextContextMenuToolbarProvider provides menu, content = content)
        val shown = menu.shown
        val within = anchor
        if (shown != null && within != null && within.isAttached) {
            // Where the selection is, in this box: the menu goes above it, or below when there is no room above.
            val bounds = shown.data.contentBounds(within)
            val gap = with(LocalDensity.current) { 10.dp.roundToPx() }
            val handles = with(LocalDensity.current) { 30.dp.roundToPx() } // the selection handles hang below the text
            Popup(
                popupPositionProvider = AroundSelection(bounds.left.roundToInt(), bounds.top.roundToInt(), bounds.right.roundToInt(), bounds.bottom.roundToInt(), gap, handles),
                properties = PopupProperties(focusable = false),
            ) {
                FormatMenu(
                    items = shown.data.data().components.filterIsInstance<TextContextMenuItem>(),
                    onItem = { item -> item.onClick(shown.session) },
                    onFormat = { command ->
                        val text = field.text.toString()
                        val selection = field.selection
                        val edit = MarkdownEditing.apply(command, text, selection.min, selection.length)
                        field.edit {
                            replace(edit.start, edit.start + edit.length, edit.insert)
                            this.selection = TextRange(edit.selectionStart, edit.selectionStart + edit.selectionLength)
                        }
                        shown.session.close()
                    },
                )
            }
        }
    }
}

/** Shows the menu for as long as the text field wants it: the call returns when the menu is closed or cancelled. */
private class FormatMenuProvider : TextContextMenuProvider {
    class Shown(val data: TextContextMenuDataProvider, val session: TextContextMenuSession)

    var shown by mutableStateOf<Shown?>(null)
        private set

    override suspend fun showTextContextMenu(dataProvider: TextContextMenuDataProvider) {
        var waiting: CancellableContinuation<Unit>? = null
        val session = object : TextContextMenuSession {
            override fun close() {
                waiting?.takeIf { it.isActive }?.resume(Unit)
            }
        }
        val mine = Shown(dataProvider, session)
        try {
            suspendCancellableCoroutine { continuation ->
                waiting = continuation
                shown = mine
            }
        } finally {
            if (shown === mine) shown = null
        }
    }
}

/** Centred over the selection, above it; below it (and its handles) when the top of the window is too near. */
private class AroundSelection(
    private val left: Int, private val top: Int, private val right: Int, private val bottom: Int,
    private val gap: Int, private val handles: Int,
) : PopupPositionProvider {
    override fun calculatePosition(anchorBounds: IntRect, windowSize: IntSize, layoutDirection: LayoutDirection, popupContentSize: IntSize): IntOffset {
        val centre = anchorBounds.left + (left + right) / 2
        val x = (centre - popupContentSize.width / 2).coerceIn(0, (windowSize.width - popupContentSize.width).coerceAtLeast(0))
        val above = anchorBounds.top + top - gap - popupContentSize.height
        val below = anchorBounds.top + bottom + handles
        val y = if (above >= 0) above else below.coerceAtMost((windowSize.height - popupContentSize.height).coerceAtLeast(0))
        return IntOffset(x, y)
    }
}

/** The panel itself: the system's items as words, the formatting as the letters and signs of a toolbar. */
@Composable
fun FormatMenu(items: List<TextContextMenuItem>, onItem: (TextContextMenuItem) -> Unit, onFormat: (FormatCommand) -> Unit, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val shape = RoundedCornerShape(6.dp)
    Column(
        modifier.shadow(6.dp, shape).clip(shape).background(p.window).border(1.dp, p.divider, shape).padding(4.dp),
    ) {
        if (items.isNotEmpty()) {
            Row(Modifier.horizontalScroll(rememberScrollState())) {
                for (item in items) MenuCell(onClick = { onItem(item) }) { Caps(item.label, 12.5f, p.ink) }
            }
            Box(Modifier.padding(vertical = 3.dp).height(1.dp).width(220.dp).background(p.divider))
        }
        val letter = TextStyle(fontSize = 16.sp, color = p.ink)
        Row {
            MenuCell(stringResource(R.string.format_bold), { onFormat(FormatCommand.BOLD) }) { Text("B", style = letter.copy(fontWeight = FontWeight.Bold)) }
            MenuCell(stringResource(R.string.format_italic), { onFormat(FormatCommand.ITALIC) }) { Text("I", style = letter.copy(fontStyle = FontStyle.Italic, fontFamily = FontFamily.Serif)) }
            MenuCell(stringResource(R.string.format_strikethrough), { onFormat(FormatCommand.STRIKETHROUGH) }) { Text("S", style = letter.copy(textDecoration = TextDecoration.LineThrough)) }
            MenuCell(stringResource(R.string.format_code), { onFormat(FormatCommand.CODE) }) { Text("<>", style = letter.copy(fontFamily = FontFamily.Monospace, fontSize = 14.sp)) }
            MenuCell(onClick = { onFormat(FormatCommand.LINK) }) { Caps(stringResource(R.string.format_link), 12.5f, p.link) }
        }
        Row {
            MenuCell(stringResource(R.string.format_heading, 1), { onFormat(FormatCommand.HEADING1) }) { Caps("H1", 13f, p.ink) }
            MenuCell(stringResource(R.string.format_heading, 2), { onFormat(FormatCommand.HEADING2) }) { Caps("H2", 13f, p.ink) }
            MenuCell(stringResource(R.string.format_heading, 3), { onFormat(FormatCommand.HEADING3) }) { Caps("H3", 13f, p.ink) }
            MenuCell(onClick = { onFormat(FormatCommand.BULLET) }) { Caps(stringResource(R.string.format_list), 12.5f, p.ink) }
            MenuCell(onClick = { onFormat(FormatCommand.TASK) }) { Caps(stringResource(R.string.format_task), 12.5f, p.ink) }
            MenuCell(onClick = { onFormat(FormatCommand.QUOTE) }) { Caps(stringResource(R.string.format_quote), 12.5f, p.ink) }
        }
    }
}

@Composable
private fun MenuCell(label: String? = null, onClick: () -> Unit, content: @Composable () -> Unit) {
    Box(
        Modifier.height(38.dp).defaultMinSize(minWidth = 38.dp).clip(RoundedCornerShape(3.dp))
            .clickable(onClickLabel = label, role = Role.Button, onClick = onClick).padding(horizontal = 9.dp),
        contentAlignment = Alignment.Center,
    ) {
        content()
    }
}
