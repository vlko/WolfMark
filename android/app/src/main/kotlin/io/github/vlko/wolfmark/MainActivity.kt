package io.github.vlko.wolfmark

import android.content.Context
import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.vlko.wolfmark.ui.WolfMarkScreen

class MainActivity : ComponentActivity() {
    private val model: MainViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        // Everything the screens ask for goes to the view model; signing in also needs this window.
        val actions = object : Actions by model {
            override fun signIn() = model.signIn(this@MainActivity)
        }
        setContent {
            val state by model.state.collectAsStateWithLifecycle()
            WolfMarkScreen(state, actions)
        }
        if (savedInstanceState == null) showAsked(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        showAsked(intent)
    }

    private fun showAsked(intent: Intent) {
        intent.getStringExtra(EXTRA_NOTE)?.let(model::show)
    }

    override fun onPause() {
        super.onPause()
        model.onBackground()
    }

    override fun onResume() {
        super.onResume()
        // Coming back from another app (often right after sharing from it): see what is new.
        model.onForeground()
    }

    companion object {
        private const val EXTRA_NOTE = "io.github.vlko.wolfmark.NOTE"

        /** Brings the notes to the front with the note at [relativePath] shown. */
        fun showing(context: Context, relativePath: String): Intent =
            Intent(context, MainActivity::class.java)
                .putExtra(EXTRA_NOTE, relativePath)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)
    }
}
