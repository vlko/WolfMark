package io.github.vlko.wolfmark

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.vlko.wolfmark.ui.ExternalNoteScreen

/**
 * A Markdown file opened from another app – a file manager, an attachment, a download (M12-21, ADR 0021; the
 * desktop's window for a file outside the notes, ADR 0008). It is shown to read and can be copied among the notes;
 * the file itself is never changed.
 */
class OpenFileActivity : ComponentActivity() {
    private val model: OpenFileViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val state by model.state.collectAsStateWithLifecycle()
            ExternalNoteScreen(
                state,
                onCopy = {
                    model.copyToNotes { path ->
                        startActivity(MainActivity.showing(this, path))
                        finish()
                    }
                },
                onClose = ::finish,
                onScale = model::setTextScale,
            )
        }
        read(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        read(intent)
    }

    private fun read(intent: Intent) {
        model.open(intent.data?.takeIf { intent.action == Intent.ACTION_VIEW }, intent.type)
    }
}
