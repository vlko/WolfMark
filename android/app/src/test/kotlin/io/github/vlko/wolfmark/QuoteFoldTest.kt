package io.github.vlko.wolfmark

import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.test.click
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performTouchInput
import io.github.vlko.wolfmark.core.MirrorNote
import io.github.vlko.wolfmark.core.NotePath
import io.github.vlko.wolfmark.ui.WolfMarkScreen
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

/** M13-08: a long quote shows its first lines and a link; a tap on the link shows the rest. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], qualifiers = "w360dp-h780dp-xxhdpi")
class QuoteFoldTest {
    @get:Rule
    val compose = createComposeRule()

    @Test
    fun aLongQuoteIsFoldedUntilItsLinkIsTapped() {
        val note = MirrorNote(NotePath.parse("2026/11/05/ClaudeCode_1631.md")!!, "Note", "", 0)
        val quote = (1..7).joinToString("\n") { "> line $it of the answer\n>" }
        val state = UiState(screen = Screen.NOTES, theme = "light", notes = listOf(note), open = OpenNote(note, "### 14:03\n\nPrompt\n\n$quote\n\nAfter the quote.\n"), fullNote = true)
        compose.setContent { WolfMarkScreen(state, object : Actions {}) }

        compose.onNodeWithText("line 2 of the answer", substring = true).assertExists()
        compose.onNodeWithText("line 3 of the answer", substring = true).assertDoesNotExist()
        compose.onNodeWithText("After the quote.").assertExists()

        // The link is a paragraph of its own: a tap at its start.
        compose.onNodeWithText("Show all (+11)", substring = true).performTouchInput { click(Offset(24f, centerY)) }
        compose.waitForIdle()

        compose.onNodeWithText("line 7 of the answer", substring = true).assertExists()
        compose.onNodeWithText("Show all", substring = true).assertDoesNotExist()

        // And folded again by the link after it.
        compose.onNodeWithText("Show less").performTouchInput { click(Offset(24f, centerY)) }
        compose.waitForIdle()
        compose.onNodeWithText("line 7 of the answer", substring = true).assertDoesNotExist()
        compose.onNodeWithText("Show all (+11)", substring = true).assertExists()
    }
}
