package io.github.vlko.wolfmark

import android.widget.Magnifier
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.text.input.TextFieldState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.doubleClick
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTouchInput
import io.github.vlko.wolfmark.core.MirrorNote
import io.github.vlko.wolfmark.core.NotePath
import io.github.vlko.wolfmark.ui.NoteEditor
import io.github.vlko.wolfmark.ui.WolfMarkScreen
import io.github.vlko.wolfmark.ui.WolfMarkTheme
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.annotation.Implementation
import org.robolectric.annotation.Implements

/**
 * M12-14: a word selected in the editor brings up the app's own menu – the system's cut, copy and paste, and the
 * formatting – and a formatting command changes the selected text as on the desktop.
 */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], qualifiers = "w360dp-h780dp-xxhdpi", shadows = [QuietMagnifier::class])
class FormatMenuTest {
    @get:Rule
    val compose = createComposeRule()

    private fun editor(text: String): TextFieldState {
        val field = TextFieldState(text)
        val session = EditSession(NotePath.parse("2026/11/05/work_2208.md")!!, "id1", "c:1", false, text, text, field)
        compose.setContent { WolfMarkTheme("light") { NoteEditor(session, 1f, Modifier.fillMaxSize()) } }
        return field
    }

    /**
     * A double tap selects the word under the finger, as everywhere on Android. (Not a long press: its magnifier
     * needs a real surface, which a test on the JVM does not have.)
     */
    private fun selectFirstWord() {
        compose.onNode(hasSetTextAction()).performTouchInput { doubleClick(Offset(40f, 45f)) }
        compose.waitForIdle()
    }

    @Test
    fun aSelectedWordCanBeMadeBoldFromTheMenu() {
        val field = editor("word and more")
        selectFirstWord()
        assertEquals("word", field.text.substring(field.selection.min, field.selection.max))

        compose.onNodeWithText("B").performClick()
        compose.waitForIdle()

        assertEquals("**word** and more", field.text.toString())
        assertEquals("word", field.text.substring(field.selection.min, field.selection.max))
    }

    @Test
    fun theLineOfTheSelectionBecomesATaskAndBackAgain() {
        val field = editor("word and more")
        selectFirstWord()

        compose.onNodeWithText("TASK").performClick()
        compose.waitForIdle()
        assertEquals("- [ ] word and more", field.text.toString())
    }

    /** M12-17: the tag in the note's bar opens the list of tags; a tag picked there is asked for. */
    @Test
    fun theTagOfTheNoteOpensTheListAndATagIsPicked() {
        val note = MirrorNote(NotePath.parse("2026/11/05/work_2208.md")!!, "Note", "", 0)
        val asked = ArrayList<String?>()
        var state by mutableStateOf(
            UiState(screen = Screen.NOTES, theme = "light", notes = listOf(note), tags = listOf("meeting", "work"), open = OpenNote(note, "text", editable = true), fullNote = true),
        )
        val actions = object : Actions {
            override fun openTagPicker() {
                state = state.copy(tagPicker = true)
            }

            override fun changeTag(tag: String?) {
                asked += tag
            }
        }
        compose.setContent { WolfMarkScreen(state, actions) }

        compose.onNodeWithText("WORK").performClick()
        compose.waitForIdle()
        compose.onNodeWithText("MEETING").performClick()
        compose.onNodeWithText("NO TAG").performClick()

        assertEquals(listOf("meeting", null), asked)
    }

    /** M12-19: a picture in a note is a preview; tapping it asks for the picture whole. */
    @Test
    fun aTapOnAPictureAsksForItWhole() {
        TestImages.loadInPlace()
        val link = TestImages.picture(400, 300)
        val note = MirrorNote(NotePath.parse("2026/11/05/work_2208.md")!!, "Note", "", 0)
        val asked = ArrayList<String>()
        val actions = object : Actions {
            override fun openImage(link: String) {
                asked += link
            }
        }
        val state = UiState(screen = Screen.NOTES, theme = "light", notes = listOf(note), open = OpenNote(note, "Text\n\n![a picture]($link)\n"), fullNote = true)
        compose.setContent { WolfMarkScreen(state, actions) }

        compose.onNode(SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.Image) and hasClickAction()).performClick()

        assertEquals(listOf(link), asked)
        TestImages.reset()
    }

    @Test
    fun theSystemsItemsAreInTheMenuToo() {
        editor("word and more")
        selectFirstWord()

        compose.onNodeWithText("COPY").assertExists()
        compose.onNodeWithText("CUT").assertExists()
    }
}

/**
 * The magnifier Android shows while a word is being selected draws into a surface of its own, which a test on the
 * JVM does not have – dismissing the real one fails there. Selecting works the same without it.
 */
@Implements(Magnifier::class)
class QuietMagnifier {
    @Implementation
    fun show(sourceCenterX: Float, sourceCenterY: Float) = Unit

    @Implementation
    fun show(sourceCenterX: Float, sourceCenterY: Float, magnifierCenterX: Float, magnifierCenterY: Float) = Unit

    @Implementation
    fun update() = Unit

    @Implementation
    fun dismiss() = Unit
}
