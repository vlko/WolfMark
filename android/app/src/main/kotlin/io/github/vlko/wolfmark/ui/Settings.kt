package io.github.vlko.wolfmark.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.ui.text.style.TextOverflow
import io.github.vlko.wolfmark.WaitingKind
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.github.vlko.wolfmark.Actions
import io.github.vlko.wolfmark.MainViewModel
import io.github.vlko.wolfmark.R
import io.github.vlko.wolfmark.UiState
import io.github.vlko.wolfmark.ui.theme.Caps
import io.github.vlko.wolfmark.ui.theme.Icons
import io.github.vlko.wolfmark.ui.theme.LocalPalette
import io.github.vlko.wolfmark.ui.theme.Typo
import kotlin.math.roundToInt

/** Settings in the desktop's manner: caps section headings, plain fields, flat buttons – on one scrolling page. */
@Composable
fun SettingsScreen(state: UiState, a: Actions) {
    val p = LocalPalette.current
    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().height(48.dp).padding(start = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            IconBtn(Icons.ChevronLeft, stringResource(R.string.back), a::closeSettings, size = 22.dp)
            Text(stringResource(R.string.settings).uppercase(), Modifier.padding(start = 4.dp), style = Typo.header(19f, p.inkSecondary))
        }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(start = 18.dp, end = 18.dp, bottom = 24.dp)) {
            // What waits – for a decision, for a connection, to be finished – in one place, each a tap away.
            Section(stringResource(R.string.settings_waiting))
            if (state.waiting.isEmpty()) {
                Hint(stringResource(R.string.waiting_none))
            } else {
                for (item in state.waiting) {
                    val urgent = item.kind == WaitingKind.CONFLICT || item.kind == WaitingKind.COPY
                    Row(
                        Modifier.fillMaxWidth().padding(bottom = 6.dp).background(p.subtleFill).clickable { a.openWaiting(item) }.padding(horizontal = 10.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text(item.note.title.ifEmpty { item.note.path.fileName }, style = Typo.body(14.5f, p.ink), maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(
                                stringResource(
                                    when (item.kind) {
                                        WaitingKind.CONFLICT -> R.string.waiting_conflict
                                        WaitingKind.COPY -> R.string.waiting_copy
                                        WaitingKind.UNSENT -> R.string.waiting_unsent
                                        WaitingKind.DRAFT -> R.string.waiting_draft
                                    },
                                ) + (item.error?.let { " ($it)" } ?: ""),
                                style = Typo.body(12.5f, if (urgent) p.error else p.inkSecondary),
                            )
                            Caps(item.note.path.relativePath, 9.5f, p.inkTertiary, Modifier.padding(top = 2.dp))
                        }
                        Icon(Icons.ChevronRight, null, Modifier.padding(start = 6.dp).size(18.dp), tint = p.inkSecondary)
                    }
                }
                Hint(stringResource(R.string.waiting_hint))
            }

            Section(stringResource(R.string.settings_account))
            Text(state.account ?: "–", style = Typo.body(15f, p.ink))
            Spacer(Modifier.height(8.dp))
            FlatBtn(stringResource(R.string.sign_out), a::signOut)

            Section(stringResource(R.string.choose_folder))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Folder, null, Modifier.size(15.dp), tint = p.inkSecondary)
                Text("OneDrive / " + state.vault.replace("/", " / "), Modifier.padding(start = 8.dp), style = Typo.body(15f, p.ink))
            }
            Spacer(Modifier.height(8.dp))
            FlatBtn(stringResource(R.string.folder_change), a::chooseFolder)

            Section(stringResource(R.string.settings_appearance))
            Text(stringResource(R.string.settings_theme), style = Typo.body(13.5f, p.inkSecondary))
            Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                for ((value, label) in listOf("system" to R.string.theme_system, "light" to R.string.theme_light, "dark" to R.string.theme_dark)) {
                    val active = state.theme == value
                    FlatBtn(stringResource(label), { a.setTheme(value) }, fill = if (active) p.subtleFillHover else p.subtleFill, ink = if (active) p.ink else p.inkTertiary)
                }
            }
            Text(stringResource(R.string.settings_text_size), Modifier.padding(top = 14.dp), style = Typo.body(13.5f, p.inkSecondary))
            Row(Modifier.padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FlatBtn("A−", { a.setTextScale(state.textScale - 0.1f, true) }, enabled = state.textScale > MainViewModel.MIN_TEXT_SCALE + 0.01f)
                Caps("${(state.textScale * 100).roundToInt()} %", 14f, p.ink)
                FlatBtn("A+", { a.setTextScale(state.textScale + 0.1f, true) }, enabled = state.textScale < MainViewModel.MAX_TEXT_SCALE - 0.01f)
                FlatBtn(stringResource(R.string.reset), { a.setTextScale(1f, true) }, ink = p.inkSecondary)
            }
            Hint(stringResource(R.string.settings_text_size_hint))

            // Working hours: the day page marks the time outside them (M12-30; the desktop has its own).
            Section(stringResource(R.string.settings_work_hours))
            val hours = state.workHours
            Text(stringResource(R.string.settings_work_hours_enabled), style = Typo.body(13.5f, p.inkSecondary))
            Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                for ((value, label) in listOf(true to R.string.on, false to R.string.off)) {
                    val active = hours.enabled == value
                    FlatBtn(stringResource(label), { a.setWorkHours(hours.copy(enabled = value)) }, fill = if (active) p.subtleFillHover else p.subtleFill, ink = if (active) p.ink else p.inkTertiary)
                }
            }
            for ((label, minutes, set) in listOf(
                Triple(R.string.settings_work_from, hours.from) { m: Int -> hours.copy(from = m) },
                Triple(R.string.settings_work_to, hours.to) { m: Int -> hours.copy(to = m) },
            )) {
                Row(Modifier.padding(top = 10.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(stringResource(label), Modifier.width(40.dp), style = Typo.body(13.5f, p.inkSecondary))
                    FlatBtn("−", { a.setWorkHours(set(minutes - 30)) }, enabled = minutes >= 30)
                    Caps("%d:%02d".format(minutes / 60, minutes % 60), 14f, p.ink, Modifier.width(48.dp))
                    FlatBtn("+", { a.setWorkHours(set(minutes + 30)) }, enabled = minutes <= 24 * 60 - 30)
                }
            }
            Text(stringResource(R.string.settings_work_days), Modifier.padding(top = 14.dp), style = Typo.body(13.5f, p.inkSecondary))
            Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                val locale = currentLocale()
                for (day in java.time.DayOfWeek.entries) {
                    val active = day in hours.days
                    FlatBtn(
                        day.getDisplayName(java.time.format.TextStyle.SHORT_STANDALONE, locale).take(2),
                        { a.setWorkHours(hours.copy(days = if (active) hours.days - day else hours.days + day)) },
                        Modifier.weight(1f), fill = if (active) p.subtleFillHover else p.subtleFill, ink = if (active) p.ink else p.inkTertiary,
                    )
                }
            }

            Section(stringResource(R.string.settings_sharing))
            Text(
                if (state.pendingShares == 0) stringResource(R.string.pending_none) else pluralStringResource(R.plurals.pending_shares, state.pendingShares, state.pendingShares),
                style = Typo.body(15f, p.ink),
            )
            if (state.pendingShares > 0) {
                Spacer(Modifier.height(8.dp))
                FlatBtn(stringResource(R.string.send_now), a::sendPending)
            }
            Text(stringResource(R.string.settings_computers), Modifier.padding(top = 14.dp), style = Typo.body(13.5f, p.inkSecondary))
            if (state.devices.isEmpty()) {
                Hint(stringResource(R.string.settings_no_computers))
            } else {
                for (device in state.devices) {
                    Row(Modifier.padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                        Caps(device.name, 14f, p.ink)
                        Text(device.address, Modifier.padding(start = 10.dp), style = Typo.body(12.5f, p.inkTertiary))
                    }
                }
                Hint(stringResource(R.string.settings_computers_hint))
            }

            Section(stringResource(R.string.settings_about))
            Text("WolfMark ${state.version}", style = Typo.body(15f, p.ink))
            Hint(stringResource(R.string.settings_about_text))
        }
    }
}

@Composable
private fun Section(title: String) {
    Caps(title, 14f, LocalPalette.current.ink, Modifier.padding(top = 22.dp, bottom = 8.dp))
}

@Composable
private fun Hint(text: String) {
    Text(text, Modifier.padding(top = 6.dp), style = Typo.body(12.5f, LocalPalette.current.inkTertiary))
}
