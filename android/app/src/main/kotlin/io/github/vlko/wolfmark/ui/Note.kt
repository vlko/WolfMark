package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.input.InputTransformation
import androidx.compose.foundation.text.input.OutputTransformation
import androidx.compose.foundation.text.input.TextFieldBuffer
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInWindow
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.platform.UriHandler
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextLinkStyles
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mikepenz.markdown.coil3.Coil3ImageTransformerImpl
import com.mikepenz.markdown.compose.LocalImageTransformer
import com.mikepenz.markdown.compose.LocalMarkdownColors
import com.mikepenz.markdown.compose.LocalMarkdownComponents
import com.mikepenz.markdown.compose.components.MarkdownComponentModel
import com.mikepenz.markdown.compose.components.markdownComponents
import com.mikepenz.markdown.m3.Markdown
import com.mikepenz.markdown.m3.markdownColor
import com.mikepenz.markdown.m3.markdownTypography
import com.mikepenz.markdown.model.MarkdownTypography
import com.mikepenz.markdown.model.rememberMarkdownState
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.EditSession
import io.github.vlko.wolfmark.MainViewModel.Companion.modifiedTime
import io.github.vlko.wolfmark.OpenNote
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.core.EditState
import io.github.vlko.wolfmark.core.LineDiff
import io.github.vlko.wolfmark.core.LineInfo
import io.github.vlko.wolfmark.core.MarkdownEditing
import io.github.vlko.wolfmark.core.MarkdownHighlight
import io.github.vlko.wolfmark.core.MarkdownTokenKind
import io.github.vlko.wolfmark.core.QuoteFolds
import io.github.vlko.wolfmark.core.ReaderText
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LeadTime
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Palette
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.math.roundToInt

/**
 * The line above the note: when it was written, its tag, when it was last changed, the pencil that opens the editor
 * and the switch to the note alone. While the note is edited: the line the caret is on, undo, and "done".
 * (On the desktop the times stand in a column beside the text; a phone has no room for that.)
 */
@OptIn(ExperimentalFoundationApi::class) // the text field's undo
@Composable
fun NoteBar(open: OpenNote, state: UiState, a: Actions, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val note = open.note
    val created = note.time()
    val edited = note.modifiedTime()
    val edit = state.edit
    Row(modifier.fillMaxWidth().height(36.dp), verticalAlignment = Alignment.CenterVertically) {
        // While editing the time makes room for the RAW | FORMATTED switch.
        if (edit == null) {
            LeadTime(created.hour, created.minute, 26f)
            Spacer(Modifier.width(10.dp))
        }
        // The tag has what the buttons leave: its own width when there is room, shortened when there is not.
        Box(Modifier.weight(1f).padding(end = 6.dp), contentAlignment = Alignment.CenterStart) {
            // The tag is in the file name: tapping it offers another one (a rename in OneDrive, M12-17).
            val canRetag = open.editable && note.path.isStandard
            Row(
                Modifier.height(26.dp).clip(RoundedCornerShape(3.dp)).background(p.subtleFill)
                    .then(if (canRetag) Modifier.clickable(onClickLabel = stringResource(R.string.tag_change), role = Role.Button, onClick = a::openTagPicker) else Modifier)
                    .padding(horizontal = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(10.dp).background(p.tag(state.colors.of(note.path.tag))))
                Caps(note.path.tag ?: stringResource(R.string.no_tag), 13f, p.ink, Modifier.padding(start = 7.dp))
            }
        }
        if (edit != null) {
            val formatted = state.editPreview != null
            ModeSwitch(formatted, a::setEditPreview, Modifier.padding(end = 8.dp))
            val (line, total) = LineInfo.of(edit.field.text, edit.field.selection.start)
            Caps(stringResource(R.string.line_indicator, line, total), 11.5f, p.inkSecondary, Modifier.padding(end = 4.dp))
            // A task is this app's own kind of line, and "- [ ] " is a lot to type on a phone.
            IconBtn(Icons.Task, stringResource(R.string.add_task), a::insertTask, Modifier.size(32.dp), size = 17.dp, enabled = !formatted)
            PictureMenu(a, enabled = !formatted)
            IconBtn(Icons.Undo, stringResource(R.string.edit_undo), { edit.field.undoState.undo() }, Modifier.size(32.dp), size = 17.dp, enabled = !formatted && edit.field.undoState.canUndo)
            IconBtn(Icons.Check, stringResource(R.string.edit_done), a::finishEdit, Modifier.size(32.dp), tint = p.accent)
            return@Row
        }
        Caps(stringResource(R.string.edited, "%02d:%02d".format(edited.hour, edited.minute)), 10.5f, p.inkTertiary, Modifier.padding(end = 2.dp))
        if (open.markdown != null) ShareMenu(a)
        when {
            // Another version is in OneDrive: that is decided before anything more is typed.
            open.pending == EditState.CONFLICT ->
                IconBtn(Icons.Warning, stringResource(R.string.edit_conflict), a::openConflict, Modifier.size(32.dp), size = 16.dp, tint = p.error)
            // A draft waits in the pencil: its colour says so.
            open.editable ->
                IconBtn(Icons.Pencil, stringResource(R.string.edit_note), a::startEdit, Modifier.size(32.dp), size = 15.dp, tint = if (open.pending == EditState.DRAFT) p.accent else p.inkSecondary)
        }
        if (state.fullNote) {
            IconBtn(Icons.Collapse, stringResource(R.string.exit_full_note), { a.setFullNote(false) }, Modifier.size(32.dp), size = 16.dp)
        } else {
            IconBtn(Icons.Expand, stringResource(R.string.full_note), { a.setFullNote(true) }, Modifier.size(32.dp), size = 16.dp)
        }
    }
}

/** RAW | FORMATTED as two joined buttons, the one that is on filled – the desktop's switch (M4-13). */
@Composable
private fun ModeSwitch(formatted: Boolean, onChange: (Boolean) -> Unit, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    Row(modifier.height(24.dp).clip(RoundedCornerShape(3.dp))) {
        for ((label, value) in listOf(R.string.mode_raw to false, R.string.mode_formatted to true)) {
            val on = formatted == value
            Box(
                Modifier.fillMaxHeight().background(if (on) p.ink else p.subtleFill)
                    .clickable(role = Role.Tab, onClick = { onChange(value) }).padding(horizontal = 7.dp),
                contentAlignment = Alignment.Center,
            ) {
                Caps(stringResource(label), 11f, if (on) p.window else p.inkSecondary)
            }
        }
    }
}

/**
 * The note as text to type in (ADR 0018) – Markdown, coloured as the desktop's editor colours it in RAW mode, in
 * the size of the note when read. The field scrolls itself and keeps the caret in view; the part of it the
 * keyboard would cover is left empty, so the last line can always be brought above the keys.
 */
@Composable
fun NoteEditor(edit: EditSession, scale: Float, modifier: Modifier = Modifier) {
    val p = LocalPalette.current
    val focus = remember { FocusRequester() }
    val base = 15f * scale
    val covered = keyboardCover()
    val highlight = remember(p, base) { MarkdownColours(p, base) }
    WithFormatMenu(edit.field, modifier.then(covered.modifier).padding(bottom = covered.height)) {
        if (edit.field.text.isEmpty()) {
            Text(stringResource(R.string.editor_placeholder), Modifier.padding(top = 6.dp), style = TextStyle(fontSize = base.sp, lineHeight = (base * 1.45f).sp, color = p.inkTertiary))
        }
        BasicTextField(
            state = edit.field,
            modifier = Modifier.fillMaxSize().padding(top = 6.dp, end = 8.dp).focusRequester(focus),
            textStyle = TextStyle(fontSize = base.sp, lineHeight = (base * 1.45f).sp, color = p.text),
            keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Sentences),
            inputTransformation = ListContinuation,
            outputTransformation = highlight,
            cursorBrush = SolidColor(p.accent),
            scrollState = rememberScrollState(),
        )
    }
    // The editor is on screen to type in – after the pencil, and again when coming back from FORMATTED.
    LaunchedEffect(Unit) { focus.requestFocus() }
}

/** Enter in a list item, a task or a quote continues it; on an empty item it ends the list – as on the desktop. */
@OptIn(ExperimentalFoundationApi::class) // the list of changes of a text field
private object ListContinuation : InputTransformation {
    override fun TextFieldBuffer.transformInput() {
        if (changes.changeCount != 1) return
        val typed = changes.getRange(0)
        val before = changes.getOriginalRange(0)
        if (before.length != 0 || typed.length != 1 || asCharSequence()[typed.min] != '\n') return
        val edit = MarkdownEditing.continueList(originalText.toString(), before.min) ?: return
        revertAllChanges()
        replace(edit.start, edit.start + edit.length, edit.insert)
        selection = TextRange(edit.selectionStart, edit.selectionStart + edit.selectionLength)
    }
}

/**
 * Markdown highlighting of the editor: the tokens of the desktop's lexer (`MarkdownHighlight`) drawn in the
 * note's colours. Only the looks change – the text and the caret positions stay what is typed.
 */
private class MarkdownColours(private val p: Palette, private val base: Float) : OutputTransformation {
    private val mono = FontFamily.Monospace

    private fun heading(times: Float) = SpanStyle(color = p.heading, fontWeight = FontWeight.Bold, fontSize = (base * times).sp)

    private fun style(kind: MarkdownTokenKind): SpanStyle = when (kind) {
        MarkdownTokenKind.SYNTAX -> SpanStyle(color = p.muted, fontWeight = FontWeight.Normal, fontStyle = FontStyle.Normal)
        MarkdownTokenKind.HEADING1 -> heading(1.45f)
        MarkdownTokenKind.HEADING2 -> heading(1.25f)
        MarkdownTokenKind.HEADING3 -> heading(1.12f)
        MarkdownTokenKind.HEADING4, MarkdownTokenKind.HEADING5, MarkdownTokenKind.HEADING6 -> heading(1.03f)
        MarkdownTokenKind.STRONG -> SpanStyle(fontWeight = FontWeight.Bold)
        MarkdownTokenKind.EMPHASIS -> SpanStyle(fontStyle = FontStyle.Italic)
        MarkdownTokenKind.STRIKETHROUGH -> SpanStyle(textDecoration = TextDecoration.LineThrough)
        MarkdownTokenKind.INLINE_CODE -> SpanStyle(color = p.code, fontFamily = mono, background = p.codeBackground)
        MarkdownTokenKind.LINK_TEXT, MarkdownTokenKind.WIKI_LINK -> SpanStyle(color = p.link)
        MarkdownTokenKind.AUTO_LINK -> SpanStyle(color = p.link, textDecoration = TextDecoration.Underline)
        MarkdownTokenKind.LINK_URL -> SpanStyle(color = p.muted)
        MarkdownTokenKind.IMAGE -> SpanStyle(color = p.link)
        MarkdownTokenKind.LIST_MARKER -> SpanStyle(color = p.accent, fontWeight = FontWeight.Bold)
        MarkdownTokenKind.TASK_OPEN -> SpanStyle(color = p.accent, fontFamily = mono)
        MarkdownTokenKind.TASK_DONE -> SpanStyle(color = p.muted, fontFamily = mono)
        MarkdownTokenKind.TASK_DONE_TEXT -> SpanStyle(color = p.muted, textDecoration = TextDecoration.LineThrough)
        MarkdownTokenKind.QUOTE -> SpanStyle(color = p.quote, fontStyle = FontStyle.Italic)
        MarkdownTokenKind.CODE_FENCE -> SpanStyle(color = p.muted, fontFamily = mono)
        MarkdownTokenKind.CODE_BLOCK -> SpanStyle(color = p.code, fontFamily = mono)
        MarkdownTokenKind.HORIZONTAL_RULE -> SpanStyle(color = p.muted)
        MarkdownTokenKind.HASHTAG -> SpanStyle(color = p.accent)
        MarkdownTokenKind.FRONT_MATTER -> SpanStyle(color = p.muted, fontFamily = mono)
    }

    private val styles = MarkdownTokenKind.entries.associateWith(::style)

    /** The lines that fence two versions of a conflict being put right by hand: they must not be overlooked. */
    private val marker = SpanStyle(color = p.error, fontWeight = FontWeight.Bold, fontStyle = FontStyle.Normal, fontFamily = mono, background = p.error.copy(alpha = 0.12f))

    override fun TextFieldBuffer.transformOutput() {
        val text = asCharSequence()
        for (range in MarkdownHighlight.ranges(text)) {
            addStyle(styles.getValue(range.kind), range.start, range.end)
        }
        if (!LineDiff.hasMarkers(text.toString())) return
        var start = 0
        while (start <= text.length) {
            var end = start
            while (end < text.length && text[end] != '\n') end++
            val line = text.subSequence(start, end)
            if (end > start && (line.startsWith(LineDiff.MARK_MINE) || line.startsWith(LineDiff.MARK_THEIRS) || line.toString() == LineDiff.MARK_BETWEEN)) {
                addStyle(marker, start, end)
            }
            start = end + 1
        }
    }
}

/** How much of an element the on-screen keyboard covers, and the modifier that measures where the element is. */
class KeyboardCover(val modifier: Modifier, val height: Dp)

/**
 * The keyboard is laid over the window, not beside it (the root leaves its inset out): whatever must stay visible
 * asks here how much of itself is under the keys.
 */
@Composable
fun keyboardCover(): KeyboardCover {
    val density = LocalDensity.current
    val view = LocalView.current
    var below by remember { mutableIntStateOf(Int.MAX_VALUE) } // px between the element's bottom and the window's
    val keyboard = WindowInsets.ime.getBottom(density)
    val modifier = Modifier.onGloballyPositioned { c ->
        below = (view.rootView.height - (c.positionInWindow().y + c.size.height)).roundToInt()
    }
    val covered = if (below == Int.MAX_VALUE) 0 else (keyboard - below).coerceAtLeast(0)
    return KeyboardCover(modifier, with(density) { covered.toDp() })
}

/**
 * The note, rendered in the colours and proportions of the desktop's editor (`EditorTheme`, `MarkdownColorizer`).
 * Two fingers change the text size; one scrolls.
 */
@Composable
fun NoteView(
    open: OpenNote, scale: Float, onScale: (Float, Boolean) -> Unit, modifier: Modifier = Modifier,
    onImage: (String) -> Unit = {}, onTask: ((String, Int) -> Unit)? = null,
) = NoteMarkdown(open.markdown, open.note.path.relativePath, scale, onScale, modifier, onImage, onTask)

/**
 * Markdown as a note reads – of a note, or of a file from outside the notes (M12-21).
 *
 * @param markdown null while it is being read; empty when there is nothing to show
 * @param key what the text belongs to: another key starts from the top, with every quote folded
 * @param onTask a tap on the box of a task – how its line reads and which such line it is; null: boxes only show
 */
@Composable
fun NoteMarkdown(
    markdown: String?, key: String, scale: Float, onScale: (Float, Boolean) -> Unit, modifier: Modifier = Modifier,
    onImage: (String) -> Unit = {}, onTask: ((String, Int) -> Unit)? = null,
) {
    val p = LocalPalette.current
    val current = rememberUpdatedState(scale)
    val change = rememberUpdatedState(onScale)
    Box(
        modifier.pointerInput(Unit) {
            awaitEachGesture {
                var zoomed = false
                do {
                    // Before the scroll sees it: with two fingers down the gesture is a zoom, not a scroll.
                    val event = awaitPointerEvent(PointerEventPass.Initial)
                    if (event.changes.count { it.pressed } >= 2) {
                        val zoom = event.calculateZoom()
                        if (zoom != 1f) {
                            zoomed = true
                            change.value(current.value * zoom, false)
                        }
                        event.changes.forEach { it.consume() }
                    }
                } while (event.changes.any { it.pressed })
                if (zoomed) change.value(current.value, true)
            }
        },
    ) {
        when (markdown) {
            null -> LinearProgressIndicator(Modifier.fillMaxWidth().height(2.dp), color = p.accent, trackColor = p.window)
            "" -> Text(stringResource(R.string.note_missing), Modifier.padding(top = 12.dp), color = p.inkTertiary, fontSize = 14.sp)
            else -> key(key) {
                val scroll = rememberScrollState()
                Column(Modifier.fillMaxSize().verticalScroll(scroll).padding(top = 6.dp, bottom = 24.dp, end = 8.dp)) {
                    val base = 15f * scale
                    val text = TextStyle(fontSize = base.sp, lineHeight = (base * 1.45f).sp, color = p.text)
                    fun heading(times: Float) = TextStyle(fontSize = (base * times).sp, lineHeight = (base * times * 1.25f).sp, fontWeight = FontWeight.Bold, color = p.heading)
                    val code = TextStyle(fontFamily = FontFamily.Monospace, fontSize = (base * 0.92f).sp, lineHeight = (base * 1.4f).sp, color = p.code)
                    // Text inside a block quote: the quote's colour, slanted – as the desktop shows it.
                    val quoteText = text.copy(color = p.quote, fontStyle = FontStyle.Italic)
                    val quoted = markdownTypography(
                        h1 = heading(1.6f), h2 = heading(1.35f), h3 = heading(1.18f),
                        h4 = heading(1.05f), h5 = heading(1.05f), h6 = heading(1.05f),
                        text = quoteText, paragraph = quoteText, ordered = quoteText, bullet = quoteText, list = quoteText, table = text,
                        code = code, inlineCode = code, quote = quoteText,
                        textLink = TextLinkStyles(style = SpanStyle(color = p.link, textDecoration = TextDecoration.Underline)),
                    )
                    // Long quotes are folded (M13-08, as on the desktop): the renderer gets their first lines and a
                    // link in place of the rest; tapping the link opens that quote, the link after an opened one folds it again.
                    var openFolds by remember { mutableStateOf(emptySet<Int>()) }
                    val openedAt = remember { HashMap<Int, Int>() } // scroll position at which each fold was opened
                    var restore by remember { mutableStateOf<Int?>(null) } // where the page is to stand once the new text is laid out
                    val more = stringResource(R.string.fold_more)
                    val less = stringResource(R.string.fold_less)
                    val shown = remember(markdown, openFolds, more, less) { QuoteFolds.collapse(ReaderText.ownLines(markdown), openFolds, less) { hidden -> more.format(hidden) } }
                    val links = LocalUriHandler.current
                    val foldLinks = remember(links, scroll) {
                        object : UriHandler {
                            override fun openUri(uri: String) {
                                val fold = QuoteFolds.linkTarget(uri)
                                when (fold) {
                                    null -> links.openUri(uri)
                                    in openFolds -> {
                                        // Back to where the note stood when the quote was opened: its link is
                                        // where it was tapped then, instead of the text far below a long quote.
                                        restore = openedAt.remove(fold) ?: scroll.value
                                        openFolds = openFolds - fold
                                    }
                                    else -> {
                                        openedAt[fold] = scroll.value
                                        restore = scroll.value
                                        openFolds = openFolds + fold
                                    }
                                }
                            }
                        }
                    }
                    // The renderer lays a changed text out from nothing: for a moment the page is empty and the scroll
                    // falls to its top. Put back as soon as the page is long enough again.
                    LaunchedEffect(shown) {
                        val target = restore ?: return@LaunchedEffect
                        // Wait until the page has been short and is long enough again – however long the renderer
                        // takes over a long note – and put it back then. (A page that stood at its top needs no wait.)
                        var emptied = target == 0
                        withTimeoutOrNull(5_000) {
                            snapshotFlow { scroll.maxValue }.first { max ->
                                if (max < target) emptied = true
                                emptied && max >= target
                            }
                        }
                        scroll.scrollTo(target)
                        restore = null
                    }
                    // A note of ordinary size is laid out at once (no empty flash when switching notes); a very
                    // long one is parsed in the background.
                    CompositionLocalProvider(LocalUriHandler provides foldLinks) {
                    Markdown(
                        markdownState = rememberMarkdownState(shown, immediate = shown.length < 40_000),
                        colors = markdownColor(
                            text = p.text,
                            codeBackground = p.codeBackground,
                            inlineCodeBackground = p.codeBackground,
                            dividerColor = p.muted,
                            tableBackground = p.window,
                        ),
                        typography = markdownTypography(
                            h1 = heading(1.6f), h2 = heading(1.35f), h3 = heading(1.18f),
                            h4 = heading(1.05f), h5 = heading(1.05f), h6 = heading(1.05f),
                            text = text, paragraph = text, ordered = text, bullet = text, list = text, table = text,
                            code = code, inlineCode = code,
                            quote = text.copy(color = p.quote, fontStyle = FontStyle.Italic),
                            textLink = TextLinkStyles(style = SpanStyle(color = p.link, textDecoration = TextDecoration.Underline)),
                        ),
                        imageTransformer = Coil3ImageTransformerImpl,
                        // Tables as grids, pictures as previews that open whole – as the desktop shows them. (The
                        // renderer draws every picture as a block of its own, so the block is what is replaced.)
                        components = remember(text, base, onImage, quoted, onTask) {
                            val picture: @Composable (MarkdownComponentModel) -> Unit = { model ->
                                NotePicture(model.content.substring(model.node.startOffset, model.node.endOffset), (base * 1.45f * 5).sp.let { with(LocalDensity.current) { it.toDp() } }, onImage)
                            }
                            markdownComponents(
                                table = { model -> NoteTable(model.content.substring(model.node.startOffset, model.node.endOffset), text) },
                                image = picture,
                                blockQuote = { model -> NoteQuote(model.content.substring(model.node.startOffset, model.node.endOffset), quoted) },
                                // The box of a task is a box, and ticks the task (M12-22). The page is laid out
                                // again with the new text: it is to stay where it stands.
                                checkbox = { model ->
                                    val density = LocalDensity.current
                                    ReaderTask(
                                        model.content, model.node.startOffset,
                                        with(density) { (base * 0.95f).sp.toDp() }, with(density) { (base * 1.45f).sp.toDp() }, onTask,
                                    ) { restore = scroll.value }
                                },
                            )
                        },
                    )
                    }
                }
            }
        }
    }
}

/**
 * A block quote: a bar down its left side and, beside it, what the quote holds rendered as Markdown of its own –
 * paragraphs, lists and tables with their usual spacing. (The renderer's own quote draws every empty quote line as
 * a wide gap; imports from Claude Code have one between the trace of a turn and the answer, and between the
 * paragraphs of the answer.)
 */
@Composable
private fun NoteQuote(source: String, typography: MarkdownTypography) {
    val p = LocalPalette.current
    val inner = remember(source) { QuoteFolds.unquote(source) }
    Box(
        Modifier.fillMaxWidth().padding(vertical = 4.dp)
            .drawBehind { drawRect(p.muted, size = Size(3.dp.toPx(), size.height)) }
            .padding(start = 14.dp),
    ) {
        Markdown(
            markdownState = rememberMarkdownState(inner, immediate = true),
            colors = LocalMarkdownColors.current,
            typography = typography,
            imageTransformer = LocalImageTransformer.current,
            components = LocalMarkdownComponents.current,
        )
    }
}
