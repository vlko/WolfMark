# WolfMark for Android

A share target, a viewer and a careful editor for the notes WolfMark keeps in OneDrive.

- **Share** a link, a selection, a whole text or images from any app → a note `YYYY/MM/DD/Share_HHmm.md` (tag
  `Share`) in your notes folder. On Wi-Fi the app first tries a computer where WolfMark runs with *Settings →
  Sharing from the phone* switched on; otherwise it writes the note through OneDrive. Without a connection the
  share waits on the phone and is sent later, once.
- **Open a `.md` file** from a file manager, an attachment or your downloads: it is shown to read, and *Copy to
  my notes* makes it a note of today under the file's own name (cleaned of anything a file name should not carry).
  The file itself is never changed, its pictures are not loaded, and copying works without a connection.
- **Read** your notes in a window that looks like the desktop's: the day and the week band coloured by tags, the
  tag tabs at the right edge, the open note with the history under it, the month on its own view. Pinch a note
  with two fingers to change its text size. Tables are grids and pictures are small previews, as on the desktop;
  tap a picture to see it whole. A long block quote – an answer in a note imported from Claude Code – shows its
  first three lines and *Show all*. A copy is kept on the phone for reading without a connection; the newest
  notes are downloaded first.
- **Edit** a note: the pencil above it opens the text as Markdown, coloured as the desktop's editor colours it in
  RAW mode, with the line of the caret shown beside undo and *done*. Enter continues a list. *Format* beside *Raw*
  shows what you typed the way it will read; you type in *Raw*. Select some text and the menu over it has, under
  cut, copy and paste, the formatting of the desktop's editor: bold, italic, strikethrough, code, link, headings,
  list, task and quote. While you edit, the note has the screen to itself – no calendar, no history – with the
  keyboard under it. What you type is
  kept on the phone as you go; *done* (or Back, or moving on to another note) sends it to OneDrive, later if there
  is no connection now. An edit is written **only over the version it started from**
  ([ADR 0018](../docs/adr/0018-android-editing.md)): when the note changed elsewhere meanwhile, nothing is
  overwritten: the app shows the difference line by line – what only the phone has, what only OneDrive has – and
  you choose: save yours as a new note beside the original, keep yours, take the other version, or *edit by
  hand* – both versions in the editor with the differences between `<<<<<<<` and `>>>>>>>`, sent once the marks
  are gone. Deciding can
  wait; the edit stays on the phone. Imports from Claude Code are not edited.
- **Tick a task** by tapping its box while reading – no editor needed – and see what is still to do with the
  switch in the history's header: the notes with open tasks and their tasks, each with its box.
- **Add a picture** while editing: take a photo or pick one; it is uploaded to the day's `assets` with the note.
- **Share a note out** to another app as text or as the `.md` file, and start a **new note** from the app icon's
  shortcut or from a quick-settings tile.
- **A conflict copy** – the version OneDrive on a computer put aside under that computer's name – has a mark in
  the history. Tap the mark: the app says what it is, shows what it differs in from the note, and offers the
  ways out – merge the two by hand, take the copy's version, keep both as notes, or move the copy to the notes'
  trash, where the desktop can put it back. Nothing is deleted, and nothing else is ever removed from the phone.
- **Settings → Waiting** lists what waits on the phone – an edit that met another version, a conflict copy, an
  edit not sent yet, an unfinished draft – and a tap goes to it. A dot on the gear says something waits for you.
- **Write a new note** with the + at the top: an empty editor for today, under the tag the list is narrowed to.
  It is in the history at once and reaches OneDrive when you are done – later if there is no connection now. A
  note nothing was typed into is never created.
- **Change the tag** of a note by tapping it above the note: pick another one, none, or type a new one. The tag
  is part of the file name, so this renames the note in OneDrive at once – it needs a connection. The app never
  deletes a note, and renames one only for this.

<table>
<tr>
<td><img src="../docs/screenshots/android/week-light.png" alt="The week band, the open note and the history" width="210"></td>
<td><img src="../docs/screenshots/android/month.png" alt="The month with the history under it" width="210"></td>
<td><img src="../docs/screenshots/android/note-only.png" alt="A note alone, rendered Markdown" width="210"></td>
<td><img src="../docs/screenshots/android/week-dark.png" alt="The dark theme" width="210"></td>
</tr>
<tr>
<td align="center">Week, note and history</td>
<td align="center">Month</td>
<td align="center">A note alone</td>
<td align="center">Dark theme</td>
</tr>
</table>

<table>
<tr>
<td><img src="../docs/screenshots/android/edit-light.png" alt="A note being edited: highlighted Markdown, the caret's line, undo and done" width="210"></td>
<td><img src="../docs/screenshots/android/edit-dark.png" alt="The editor in the dark theme" width="210"></td>
<td><img src="../docs/screenshots/android/format-menu.png" alt="The menu over a selection: cut, copy, paste and formatting" width="210"></td>
<td><img src="../docs/screenshots/android/conflict-light.png" alt="A note changed elsewhere: the difference and the choices" width="210"></td>
</tr>
<tr>
<td align="center">Editing</td>
<td align="center">Editing, dark</td>
<td align="center">Menu over a selection</td>
<td align="center">Changed elsewhere</td>
</tr>
</table>

**The day page.** The button in the top bar shows the selected day as one timeline to read, as on the desktop:
notes in full where they were written, a short entry where one was changed later, every Claude Code prompt at its
own time with the end of its turn as an entry of its own, sessions that ran at once in lanes, long notes folded.
Above it the 24 hours as a strip: what was done when, in the tags' colours, and – striped – the time outside your
working hours (Settings → Working hours, a setting of the phone). `‹ ›` move between days that have notes; *Open*
on an entry opens its note.

<table>
<tr>
<td><img src="../docs/screenshots/android/day-page.png" alt="The day page: the strip of the 24 hours and the day's timeline with two Claude Code sessions in lanes" width="210"></td>
</tr>
<tr>
<td align="center">The day page</td>
</tr>
</table>

<table>
<tr>
<td><img src="../docs/screenshots/android/conflict-by-hand.png" alt="Both versions in the editor, the differences between the marks" width="210"></td>
<td><img src="../docs/screenshots/android/tag-picker.png" alt="The list of tags over the note, with a field for a new one" width="210"></td>
<td><img src="../docs/screenshots/android/tables-light.png" alt="Tables as grids: aligned columns, a wrapped cell" width="210"></td>
<td><img src="../docs/screenshots/android/quote-folded.png" alt="A turn of a Claude Code session: the time, the trace and the folded answer" width="210"></td>
</tr>
<tr>
<td align="center">Put right by hand</td>
<td align="center">Changing the tag</td>
<td align="center">Tables</td>
<td align="center">A folded quote</td>
</tr>
</table>

<table>
<tr>
<td><img src="../docs/screenshots/android/open-tasks.png" alt="The open tasks in place of the history, each with its box" width="210"></td>
<td><img src="../docs/screenshots/android/external-file.png" alt="A Markdown file from another app, with Copy to my notes" width="210"></td>
<td><img src="../docs/screenshots/android/conflict-copy.png" alt="A conflict copy beside its note: the difference and the ways out" width="210"></td>
<td><img src="../docs/screenshots/android/waiting.png" alt="Settings: what waits for a decision or a connection" width="210"></td>
</tr>
<tr>
<td align="center">Open tasks</td>
<td align="center">A file from another app</td>
<td align="center">A conflict copy</td>
<td align="center">Settings → Waiting</td>
</tr>
</table>

The pictures are drawn by the tests on demo notes (`./gradlew :app:testDebugUnitTest -Pscreenshots`, no device
needed) and kept in [`docs/screenshots/android`](../docs/screenshots/android).

Design and rejected alternatives: [`docs/adr/0017-android-share-lan-onedrive.md`](../docs/adr/0017-android-share-lan-onedrive.md),
SPEC §4.8.

## One-time setup: the Microsoft app registration

The app signs in to OneDrive with MSAL, which needs an app registration of your own (free, a few minutes):

1. [Microsoft Entra admin center](https://entra.microsoft.com) → *App registrations* → *New registration*.
   Supported account types: **Personal Microsoft accounts only**.
2. *Authentication* → *Add a platform* → **Android**. Package name `io.github.vlko.wolfmark`, and the signature hash
   of the key the APK is signed with – the build prints it:
   ```sh
   ./gradlew :app:printSignatureHash
   ```
   Several hashes can be registered (this machine's debug key, your own key below).
3. *API permissions* → *Add* → Microsoft Graph → Delegated → **Files.ReadWrite**.
4. Put the *Application (client) ID* into `android/local.properties` (not committed):
   ```properties
   wolfmark.msalClientId=00000000-0000-0000-0000-000000000000
   ```

Without it the app still builds and says on its first screen what is missing. The hash is read from the signing
key at build time; `wolfmark.msalSignatureHash` overrides it.

## A signing key of your own

A debug build is signed with the debug key of the machine it is built on – every machine and every CI run has
another, so its builds neither install over each other nor share a signature hash. One key of your own fixes that:

```sh
keytool -genkeypair -keystore wolfmark.jks -alias wolfmark -keyalg RSA -keysize 4096 -validity 10000
```

Keep the file and its password safe and out of the repository (`*.jks` is ignored): an app can only be updated by
a build signed with the same key. Then, in `local.properties`:

```properties
wolfmark.keystore=/path/to/wolfmark.jks
wolfmark.keystorePassword=…
wolfmark.keyAlias=wolfmark
```

Debug and release builds are then both signed with it (`./gradlew :app:assembleRelease`). Register its hash
(`printSignatureHash`) in Entra.

**GitHub.** With these in *Settings → Secrets and variables → Actions*, every CI run attaches an installable
`WolfMark-android-debug` APK and a release tag publishes `WolfMark-<version>-android.apk`:

| Kind | Name | Value |
|---|---|---|
| secret | `ANDROID_KEYSTORE_BASE64` | `base64 -w0 wolfmark.jks` |
| secret | `ANDROID_KEYSTORE_PASSWORD` | the keystore password |
| secret | `ANDROID_KEY_ALIAS` | `wolfmark` |
| secret | `ANDROID_KEY_PASSWORD` | only if the key has a password of its own |
| variable | `WOLFMARK_MSAL_CLIENT_ID` | the client ID (not a secret – it is in every APK) |

Without the secrets CI still tests and builds, and a release simply has no APK.

## Building

JDK 21 and the Android SDK (platform 37); Android Studio brings both.

```sh
cd android
./gradlew :core:test            # name rules, protocol, OneDrive client, queue, mirror – no device needed
./gradlew :app:assembleDebug    # app/build/outputs/apk/debug/app-debug.apk
./gradlew :app:lintDebug        # warnings are errors
./gradlew :app:testDebugUnitTest -Pscreenshots   # draws the screens to app/build/outputs/roborazzi (no device)
./gradlew :app:assembleRelease -Pwolfmark.version=0.13.0  # signed only with a key of your own (below)
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

## Layout

| Module | What |
|---|---|
| `core` | Plain Kotlin/JVM, no Android: `NoteName`/`NotePath`/`TagName` (the desktop's rules), `ShareFrame`/`ShareMessage`/`ShareClient` (the LAN protocol), `ShareComposer` (shared content → Markdown), `GraphClient` (OneDrive over `HttpURLConnection`), `ShareQueue` + `ShareDelivery`, `NoteMirror` (the phone's copy, through the change feed), `ExternalFile`/`ExternalName`/`NewNote` (a file from another app and the name of its copy, ADR 0021). |
| `app` | Android: `ShareActivity` (stores the share, shows a toast, goes away), `OpenFileActivity` (a `.md` file from another app, to read and to copy), `DeliveryWorker` (WorkManager), `Auth` (MSAL), `MainActivity` + Compose screens (`ui/`: the desktop's palette, Barlow fonts and icons in `ui/theme`). |

`core` is tested against the same vectors as the desktop – [`testdata/note-names.json`](../testdata/note-names.json),
[`testdata/share-frames.json`](../testdata/share-frames.json), [`testdata/tag-colors.json`](../testdata/tag-colors.json) and [`testdata/external-names.json`](../testdata/external-names.json). A change to the file-name rules or to the
protocol changes both implementations and those files together.

## Things to know

- The notes folder defaults to `WolfMark` in the root of OneDrive (the desktop's default); if it is not there the
  app asks. Change it later from the menu.
- Computers are found through `.wolfmark/share/*.json` in the notes folder, read when the notes are refreshed and
  at most every 12 hours while sharing. After switching receiving on at the desktop, press *Refresh* once.
- Images the desktop cannot show (HEIC, AVIF) are stored as JPEG.
- A shared link is stored as a link: the app does not download the page.
- The look follows the desktop (`Theming/Palette`, `Typo`, ADR 0004): a change of colours or fonts there is a
  change here too. The Barlow fonts in `app/src/main/res/font` are under the SIL Open Font License
  (`src/WolfMark.App/Assets/Fonts/OFL-Barlow.txt`).
- MSAL adds the NFC permission to the manifest (security keys at sign-in); the app itself does not use NFC.
