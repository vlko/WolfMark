<div align="center">

# WolfMark

**A fast, native daily notebook – plain Markdown files, a calendar that tells the story of your week,
and your Claude Code sessions captured automatically. Windows, macOS and Linux.**

.NET 11 · Native AOT · WinUI 3 · Avalonia · SQLite · MIT

![WolfMark – week strip, note editor and history](docs/screenshots/main-light.png)

</div>

---

## Why I built it

My notes lived everywhere – a notes app here, a text file there, a cloud service that wanted an account and a
subscription. Every few years one of them went away and took a piece of my history with it. I wanted the opposite:
**notes as ordinary `.md` files in dated folders**, readable by any editor, backed up by OneDrive, easy to grep, diff
or move – and an app that is only a fast window onto them. Delete WolfMark tomorrow and nothing is lost.

It had to be **instant**. A notebook you have to wait for is a notebook you stop opening. WolfMark is compiled ahead
of time to native code; it opens on the note you were writing, caret at the end, and saves in the background. No
splash screen, no sign-in, no sync service of its own.

A daily notebook is really a diary of where your time went, so **the calendar became the index**. Every note has a
tag, every tag a colour, and a glance at the week strip tells you whether the week was meetings, a release or
firefighting.

Then more and more of my work moved into conversations with Claude Code – decisions, explanations, the *why* behind a
change – and all of it disappeared into transcripts nobody reads. So WolfMark **writes those sessions down by
itself**: what you asked, per project and day, next to your own notes.

And since it was already the place where I write Markdown, it became the app that opens every `.md` file on my
machine – a README in a repository, a note from another tool – in the same editor, without pulling it into the
notebook unless I ask.

## A day in WolfMark

- **Morning.** Open it and type. Yesterday's note is there; `Ctrl+N` starts a new one – the file is created with the
  first character, so empty notes never clutter the folder.
- **A meeting.** Pick the `meeting` tag; the day in the week strip takes its colour, and the note starts with the
  tag's template – today's date, the agenda, the tasks left open last time. Lists continue with `Enter`,
  `Ctrl+Shift+L` makes a task, a pasted screenshot lands in that day's `assets` folder and shows inline, a table
  shows as a grid until you step into it.
- **Deep work with Claude Code.** You talk to Claude in the terminal; WolfMark quietly imports what you asked into a
  read-only `ClaudeCode` note for the project. *Copy to my note* turns it into your own when you want to keep working
  on it.
- **A README to fix.** Double-click a `.md` file in Explorer or Finder: it opens in its own WolfMark window, saved only
  when you press *Save*, and shows up in the history so you can find it again.
- **A thought in the middle of something else.** `Win+Shift+N` (once switched on in Settings) opens a small quick-note
  window over whatever you are doing; `Esc` saves it into today and gets out of the way.
- **"What did we decide last month?"** `Ctrl+K`, a few words, `#tag` or `@2026-10`.
- **Evening.** The week strip says what the week was about – `■ WORK 6  ■ MEETING 5  ■ WOLFMARK 4`, Claude Code
  sessions counted per project. `Ctrl+Shift+D` lays the day out as one timeline: what you wrote, what you asked
  Claude and how long each turn took, and the hours it all happened in – and `Ctrl+Shift+E` saves that page as a
  PDF for the report. `F11` hides everything but the note for a last calm read.

## Features at a glance

| | |
|---|---|
| **Markdown editor** | Formatted (live preview) and raw mode over one text model, `Ctrl+E` to switch; headings, lists, tasks, quotes, code, links, tables; long block quotes fold to their first three lines with *Show all*; toolbar and context menu; native spell check (Windows); font size with `Ctrl` `+`/`−`; optional text width for wide monitors; colour emoji |
| **Tables & images** | GFM pipe tables as a grid with aligned, wrapped columns; pasted or dropped images copied next to the note and previewed inline |
| **Calendar** | Week strip with per-tag counts and hatched tag bands, full month view with labels between weeks, keyboard navigation |
| **Tags** | One tag per note, in the file name (`work_1403.md`); add, rename, merge, recolour or remove tags in Settings; colours travel with the notes |
| **Changed elsewhere** | A note open here and changed on the phone or by another program is loaded again where you were reading; with unsaved edits you see the difference line by line and keep yours, take the newer, save yours as a new note, or put both together by hand |
| **History** | All notes ordered by last edit, filter by tag or day; right-click to change the tag, open the folder, copy a link or move to trash; Markdown files opened from elsewhere appear there too |
| **Day page** | `Ctrl+Shift+D`: a day as one timeline to read – your notes, where you came back to them, every Claude Code prompt and the end of its turn, sessions that ran side by side in lanes – under a strip of the 24 hours that shows what was done when, and what outside your working hours |
| **Export to PDF** | The day page as you see it – timeline, lanes and the strip of the 24 hours – or a single note, as a PDF with the text searchable and the links clickable; nothing but the app is needed |
| **Templates** | A tag can have templates: a new note of the tag starts with one, filled in – dates, the week, a link to the previous note of the tag, its open tasks, a running number; written in the app's own editor, used on the phone too |
| **Open tasks** | One click turns the history into the list of what is left to do: every unfinished `- [ ]` across all days, under its note; tick it off right there or click it to open the note at that line; the calendar shows how many each day still has |
| **Search** | `Ctrl+K` command palette, SQLite FTS5 full-text with `#tag` and `@2026-10` filters; `Ctrl+F` / `Ctrl+H` find and replace within the note |
| **Links between notes** | `[[2026/11/16/work_1403]]`, `[[work_1403]]` or `[[2026-11-16]]` – `Ctrl`+click follows them, and a note shows which notes link to it |
| **Trash** | Deleted notes go to a trash folder next to the notes on every system; Settings → *Trash* lists them, restores them to where they were, and empties it |
| **Quick note** | A small window for a new note of today without the main window: a global shortcut on Windows, `--quick-note` for a shortcut of the system elsewhere |
| **Links** | `wolfmark://today`, `day/…`, `note/…`, `new`, `search?q=…` open the app where you point them; New note / Today / Search in the taskbar jump list, the Dock menu and Linux launcher actions |
| **Android companion** | Share a link, a text or pictures from the phone into a note tagged `Share`, read and edit your notes there, tick tasks off, add photos, see a day as one timeline and open `.md` files from other apps, for notes kept in OneDrive ([below](#android-share-read-and-edit-your-notes)) |
| **Claude Code sync** | Your prompts from `~/.claude/projects` become notes, per session and day – with how long Claude worked, what it touched and what it answered; secrets redacted |
| **Markdown files anywhere** | WolfMark can open every `.md` file: notes switch the main window, other files open in their own window with *Save*, a status bar and *Copy to my notes*, which keeps the file's name |
| **Full view** | `F11` (macOS `Ctrl+Cmd+F`): only the formatting buttons and the note |
| **Portable mode** | Notes, settings and index in a `WolfMarkData` folder next to the app – carry it on a USB drive, nothing written to the computer |
| **Desktop integration** | Light/dark theme, notification-area icon, single instance; start at sign-in (hidden in the notification area if you like); a choice of app icons |
| **Screen readers** | On Windows the editor speaks UI Automation: Narrator and other readers get the note's text, the caret and the selection, by character, word and line |
| **Robust storage** | Atomic writes, recycle bin instead of delete, OneDrive placeholders and conflict copies handled; a note changed elsewhere while you type is never overwritten unseen |

---

## The calendar

![Month view with labels between weeks](docs/screenshots/calendar-month.png)

The calendar never reads files itself – it is drawn from a materialised `calendar_days` table that the indexer keeps
up to date, so it stays instant even with years of notes.

- **Week strip.** The compact view under the title bar shows the current week. Each day shows a band per tag in
  softened tag colours, small dots show how many notes it has, past days are finely hatched across the bands and
  today has a two-tone dashed frame.
- **What the week was about.** Under the strip, a summary line counts the week's notes per tag – for example
  `■ WORK 6  ■ MEETING 5  ■ WOLFMARK 4  ■ BILLING-API 2  ■ NO TAG 1`. Claude Code sessions are counted **per project**
  instead of under a single tag, so you can see where your AI time went.
- **Month view.** `Ctrl+Shift+C` (or the calendar button) shows the full month in full tag colours: ISO week numbers,
  weekday labels and **labels between weeks** taken from tags you mark as calendar labels (e.g. a `release` note
  becomes `■ V1.0 RELEASE ———`). The month is a view of its own, with the history under it and no note: pick a day to
  narrow the history, pick a note there and the week view is back on that note and its week.
- **Today** brings the app back to how it starts: today, its week and month, no tag, day or open-tasks filter. It
  leaves the calendar on the week or the month, whichever it was.
- **Tag rail.** Vertical tabs on the right edge select an active tag: the history is filtered, other days are dimmed
  and new notes get that tag.
- **Keyboard first.** Arrows move between days, `Enter` opens a day, `Ctrl+Alt+←/→` moves by week. Cells are
  announced by screen readers.
- Weeks start on Monday, month and day names follow the UI language (English or Slovak).

## Claude Code sync

![An imported Claude Code session: each prompt with the time of the work, a trace and the folded answer](docs/screenshots/claude-session.png)

WolfMark reads the transcripts Claude Code keeps on your machine
(`%USERPROFILE%\.claude\projects\<project>\<session>.jsonl`) and turns them into notes:

- **What you asked, and what came of it.** Every prompt you typed – also one sent while Claude was working – is
  followed by one block quote: the time of the work (`14:03 – 14:41 · 38 min`), a short trace (files, commands,
  tests, commits, subagents, web lookups – counts and names) and Claude's final answer. Tool results, thinking and
  system-injected messages are skipped. The summary Claude continues from after `/compact` is kept too. Answers and
  summaries can be switched off in Settings.
- **Long quotes fold.** A block quote of five lines or more shows its first three and *Show all (+N)* – in every
  note, on the phone as well. The file keeps every line.
- **One note per session and day** – `YYYY/MM/DD/ClaudeCode_HHmm.md`, titled with the project name. Each prompt is
  a `### 14:03` section with its text; sessions that run past midnight continue in the next day's note.
- **Each prompt once.** When Claude Code carries a session on in a new transcript, the new file brings the whole
  history along. WolfMark imports a prompt only once: one that another session's note of that day already has is
  left out, and a note left with nothing of its own goes to the trash – not deleted.
- **On the day's timeline.** The [day page](#search-editor-and-the-rest) puts every prompt at its own time and the
  end of its turn at its own: what you did while Claude worked stands between them, sessions that ran at once get
  a lane each, and a turn you stopped is marked as such.
- **Idempotent.** Importing the same transcript again gives the same note, also after the index is deleted – the
  session is written in the note itself. A session note you move to the trash comes back with the next import: it is
  a backup of your prompts, and *Copy to my note* is the way to a version of your own.
- **Runs by itself** at start-up and on an interval (default 10 minutes), newest sessions first. In between, the
  sessions you are working in – and new ones – are looked at every minute, without going through the rest;
  optionally in real time with a file watcher.
- **Privacy built in.** API keys and tokens (`sk-…`, `ghp_…`, connection strings and similar) are redacted before
  anything is written to OneDrive, and whole projects can be excluded by path.
- **Read-only in the editor** – the transcript stays the source of truth; *Copy to my note* in the corner of the
  editor starts your own note from it.
- **Tells you when the format changes.** If a new Claude Code version writes transcripts the import no longer
  understands, the app and the affected note say so.
- **Retention warning.** Claude Code deletes old transcripts after `cleanupPeriodDays` (30 by default); WolfMark
  warns you and can raise the value in `~/.claude/settings.json` for you.

## Your data: plain Markdown in OneDrive

WolfMark has no database of record and no cloud of its own. **The files are the truth**; everything else can be
rebuilt from them.

**Where notes live.** By default in `%OneDrive%\WolfMark` (falling back to `OneDriveConsumer` /
`OneDriveCommercial`, then `Documents\WolfMark`). The folder can be changed in Settings, with the option to move
existing notes or just switch.

```
OneDrive\WolfMark\
├─ 2026\
│  └─ 10\
│     └─ 16\
│        ├─ 0927.md                 # untagged note created at 09:27
│        ├─ work_1403.md            # primary tag "work", created at 14:03
│        ├─ ClaudeCode_1655.md      # imported Claude Code session
│        └─ assets\                 # images pasted into that day's notes
└─ .wolfmark\
   └─ tags.json                     # tag colours, order and calendar labels – travels with the notes
```

**File names carry the metadata.** The date is the folder, the time and primary tag are the file name:
`<tag>_<HHmm>[ss][-n].md` or `<HHmm>.md`. Changing a note's tag renames the file; the creation time never changes.
Files that do not follow the convention are still indexed and marked as non-standard.

**A note has one tag – the one in its file name** ([ADR 0010](docs/adr/0010-tag-only-in-file-name.md)). `#word` or
`#39` in the text is highlighted in the editor as a marker within the note, but it is not a tag: it does not show in
the tag picker, the rail, the filters or the calendar. Settings → *Tags* lists every tag with its note count; the arrow
next to a tag changes its colour and calendar labels, shows its notes, renames it (renaming to an existing tag merges
the two) or removes it (the notes stay, untagged). These rename files only – note contents never change – and a
rename that fails part-way renames the files back.

**Safe by design.**
- Every save is **atomic** – written to a hidden temp file next to the note and swapped in, so OneDrive never
  uploads half a file.
- Deleting a note moves it to the **trash** – a folder next to your notes (`.wolfmark/trash`), the same on every
  system, so it travels with them and a note deleted on one PC can be restored on another. Settings → *Trash* lists
  the deleted notes and restores one to where it was. Nothing leaves the trash unless you remove it or set a
  retention period; on Windows what you remove goes on to the Recycle Bin ([ADR 0016](docs/adr/0016-one-trash.md)).
- A note **changed elsewhere while you are typing** (another PC through OneDrive, another editor) is not overwritten:
  WolfMark asks whether to load it or keep yours, and if you move on without answering, your text is saved as a
  note of its own next to it.
- A damaged `settings.json` or `tags.json` is **kept as a copy** (`settings.broken-<time>.json`) before anything
  replaces it, and the app tells you.
- **Files On-Demand** placeholders are recognised: the calendar uses metadata only and content is fetched lazily in
  the background, so opening the app never downloads your whole archive.
- **Conflict copies** that OneDrive creates when two PCs edit the same note (`work_1403-LAPTOP.md`) are detected
  and shown in the UI.
- Changes made outside the app (another PC, a text editor) are picked up by a file watcher and re-indexed. As a
  safety net – a watcher can miss what arrived while the computer slept or OneDrive was paused – the folders of the
  last 7 days are compared with the index whenever you return to the window.
- With the notes in OneDrive, **Settings → OneDrive** shows which OneDrive it is, how many notes are
  online only, conflict copies and when the folder was last checked, and *Check the folder* compares every note
  with the index without rebuilding it. On Windows the open note also tells, next to *Saved*, whether OneDrive
  already has it (*waiting for OneDrive* / *in OneDrive*).

**What stays on the machine.** `%LOCALAPPDATA%\WolfMark` holds the SQLite index (WAL mode, single writer, FTS5), downscaled image previews (`cache\previews`), logs, window placement and the list of Markdown
files you opened from outside the notes folder (`settings.json`). It is a cache – delete `index.db` and WolfMark
rebuilds it from the files. On macOS it is `~/Library/Application Support/WolfMark`, on Linux `~/.local/share/WolfMark`.

**Portable mode.** Settings → *General* → *Portable mode* copies the notes, settings and index into a folder next to
the app and restarts from there. A warning comes first, and you choose whether the original notes stay (*Copy*) or
go to the Recycle Bin (*Move*). A `WolfMark.portable.json` file next to the executable is what makes a copy
portable:

```
WolfMark\
├─ WolfMark.exe
├─ WolfMark.portable.json       # { "version": 1, "dataDirectory": "WolfMarkData" }
└─ WolfMarkData\
   ├─ local\                    # settings.json, index.db, logs – what normally sits in %LOCALAPPDATA%
   └─ notes\                    # the notes folder, as above
```

Paths are relative to the app, so the folder works on any computer and under any drive letter. While portable,
WolfMark writes nothing to the system: start at sign-in and the `.md` association are off, and deleted notes go to
`notes\.wolfmark\trash` because removable drives have no Recycle Bin. *Leave portable mode…* copies everything back
to your profile and keeps the portable folder. Deleting `WolfMark.portable.json` by hand returns the app to the data
it had before, without the changes made while portable. Details are in
[ADR 0009](docs/adr/0009-portable-mode.md).

## Search, editor and the rest

![Search palette](docs/screenshots/search.png)

- **Search** (`Ctrl+K`): full-text over titles and bodies with diacritics-insensitive matching, `#tag` and
  `@YYYY-MM` filters, results ranked with BM25. (Semantic search over embeddings is prepared in the index but no
  model ships yet – see the roadmap.)
- **Open tasks**: the *Open tasks* switch above the history turns it into the list of what is left to do – every
  unfinished `- [ ]` of the notebook under its note, narrowed by the tag and day you picked. The box ticks a task off
  right there, its text opens the note with the caret on that line, and the day cells of the calendar show how many
  are open.

  ![Open tasks listed under their notes](docs/screenshots/open-tasks.png)
- **Day page**: `Ctrl+Shift+D` (or the button next to the calendar's) turns the selected day into one read-only
  page that fills the window – your notes in full where you wrote them, a short entry where you came back to one
  later, and every Claude Code prompt at its own time with the end of its turn (how long it took, what it touched,
  the answer) as an entry of its own. Sessions that ran side by side get a lane each, so what you did while Claude
  worked stands between a prompt and its end. A long note is folded to its first lines – the toggle under its time
  opens it. Above it all a strip of the 24 hours shows the day at a glance: notes and turns as bands in their tags'
  colours, a frame over the part you are reading; a click on it scrolls there. The time outside your working
  hours (Settings → General → Working hours) is a shade darker, so work done there shows. `‹ ›` move between days that have notes; a click on an entry's header (*Open ↗*), or a double click in
  its text, opens that note on that line – a Claude Code session at that prompt.

  ![A day as one page: notes and Claude Code turns on one timeline](docs/screenshots/day-page.png)
- **Export to PDF**: the button beside the day page's close button (or `Ctrl+Shift+E`) saves the page as a PDF
  that looks like it – the date, the strip of the 24 hours, the timeline with its lanes. What is folded on screen
  stays folded, what you opened is there in full, so you decide how long the document is. A single note goes to
  PDF from the history's right-click menu (*Export to PDF…*) with its day, tag and time on top. The text can be
  searched and copied, web links are clickable, JPEG and PNG pictures are included; the fonts are the app's own, so
  the file looks the same on every system. Emoji and other characters the fonts do not have come out as empty boxes.

  <img src="docs/screenshots/export-pdf.png" alt="The day page exported to PDF: the strip of the 24 hours and the timeline with its lanes" width="520">
- **Editor**: formatted mode hides Markdown markers outside the current line, checkboxes are clickable; raw mode
  keeps the markers visible but muted. Highlighting runs incrementally in the background and never blocks typing.
  Quote, lists, task and code apply to every selected line (code over several lines becomes a fenced block).
  Inline code shows in the monospaced font on a soft chip. Copy as Markdown, plain text or HTML. Optional line numbers (an image counts as one line). Font size with
  `Ctrl` `+` / `Ctrl` `−` (or `Ctrl`+wheel); colour emoji; Settings → *Editor* → *Text width* keeps lines to about
  60–120 characters in a wide window. `Ctrl+K` with text selected makes it a Markdown link. Links are not clickable – a click places the caret – but
  right-click on a web link offers *Open link in browser* (only `http`, `https` and `mailto`).
  On Windows the editor – drawn by the app itself – answers screen readers through UI Automation: the text of the
  note, moving by characters, words and lines, the selection ([ADR 0023](docs/adr/0023-editor-ui-automation.md)).
- **Templates**: a tag can have templates – Settings → *Tags* → the tag's arrow → *Templates*. A new note of the
  tag (and a blank note given the tag) starts with its only template; with several you pick one from a strip, and a
  note that already has text is only offered them – the chosen one goes in at the caret. A note that is just its
  template is not saved until you type. Templates are Markdown files in `.wolfmark/templates/<tag>/` with
  variables: `{{date}}`, `{{day}}`, `{{week}}`, `{{month}}`, `{{year}}`, `{{time}}`, `{{tag}}`, `{{cursor}}`; dates
  take an offset, a format and a link (`{{date+7}}`, `{{date:dd.MM.yyyy}}`, `{{friday:dddd d MMMM}}`,
  `{{tomorrow.link}}`); `{{previous}}` links the tag's previous note, `{{open.tasks}}` carries its unfinished tasks
  over, and `{{number}}` continues the number written at that place in an earlier note (`# Standup #{{number}}`).
  The phone uses the same templates ([ADR 0024](docs/adr/0024-sablony.md)).

  ![A new note of a tag with two templates: the strip that offers them](docs/screenshots/templates.png)

  <img src="docs/screenshots/template-editor.png" alt="The template editor: a template with its variables, and the variables to pick from" width="640">
- **Tables**: GFM pipe tables show as a grid – bold header, columns sized to their text and aligned as the
  delimiter row says, cells wrapped when the table is wider than the note. Step into it with the arrows and it is
  its Markdown source again; the line numbers show how many lines it spans.
- **Images**: paste a screenshot or drop image files onto a note – they are copied into that day's `assets`
  folder and linked relatively, so they travel with the notes. In formatted mode an image line shows the picture (up
  to five lines high) and behaves as one block: the caret sits before or after it, text typed there goes to its own
  line, Backspace/Delete remove the whole image. Double-click opens it in the default viewer. Only images inside
  the notes folder are shown, never remote or network paths.
- **Full view** (`F11`, macOS `Ctrl+Cmd+F`): the date, tags, calendar, history and times step aside and the note fills
  the window; `Esc` brings them back.
- **Markdown files from anywhere**: WolfMark can be the app that opens `.md` files (Settings → *General* →
  *Markdown files*; Windows asks you to confirm it in *Default apps*). A note from your notes folder opens in the main
  window; any other file opens in its own window – like the full view, with the folder and the file name on top. It
  is not saved on its own: *Save* (`Ctrl+S`) lights up once you change something, closing asks about unsaved
  changes, and a change made by another program is reloaded (or, with your edits pending, you choose). The status
  bar shows when the file was created and modified, its word count, encoding and line ends – saving keeps them, so
  an unchanged file stays byte for byte the same. Opened files appear in the history with the time you last opened
  or saved them; *Copy to my notes* in the corner of the editor makes the file a note of today. The same works from
  the command line: `WolfMark.exe C:\path\file.md` hands the file to the running WolfMark.

<table>
<tr>
<td><img src="docs/screenshots/full-view.png" alt="Full view with a table"></td>
<td><img src="docs/screenshots/external-file.png" alt="A README opened from a repository"></td>
</tr>
<tr>
<td align="center">Full view – a table as a grid</td>
<td align="center">A Markdown file from outside the notes</td>
</tr>
<tr>
<td><img src="docs/screenshots/raw-mode.png" alt="Raw Markdown mode"></td>
<td><img src="docs/screenshots/main-dark.png" alt="Dark theme"></td>
</tr>
<tr>
<td align="center">Raw mode</td>
<td align="center">Dark theme</td>
</tr>
</table>

- **Settings** are grouped on the left: *General* (notes folder, language, 24-hour time, dates in the app's language or the
  system's region, start-up, Markdown files, portable mode), *Appearance*,
  *Editor*, *Tags*, *Claude Code* and *Index & diagnostics*.
- **Windows**: Mica-backed flat design with Barlow typography, light and dark theme, a choice of app icons.
  Optionally WolfMark starts with Windows and keeps running in the notification area when the window is closed
  (left click shows it; the menu has *Show*, *Settings…* and *Exit*). Launching it again brings the existing window
  to the front.

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+N` | New note (the file is created with the first character you type) |
| `Ctrl+K` / `Ctrl+Shift+F` | Search (in the editor with text selected, `Ctrl+K` makes it a link) |
| `Ctrl+F` / `Ctrl+H` | Find / find and replace in the open note; `Enter` or `F3` next, `Shift+Enter` or `Shift+F3` previous, `Esc` closes |
| `Ctrl`+click | Follow a wiki link `[[…]]` (also *Open linked note* in the right-click menu) |
| `Win+Shift+N` | Quick note from anywhere – Windows, off until switched on in Settings (the shortcut can be changed) |
| `Ctrl+Shift+C` | Month view with the history (arrows, `Enter`); again for the week and the note |
| `Ctrl+Shift+D` | Day page: the selected day as one page; again (or `Esc`) to close it |
| `Ctrl+Shift+E` | On the day page: export it to PDF |
| `Ctrl+Alt+←` / `Ctrl+Alt+→` | Previous / next week |
| `Ctrl+E` | Raw ↔ formatted mode |
| `F11` (macOS `Ctrl+Cmd+F`) | Full view: only the formatting buttons and the note (again or `Esc` to leave) |
| `Ctrl` `+` / `Ctrl` `−` / `Ctrl+0`, `Ctrl`+wheel | Editor font size larger / smaller / default |
| `Ctrl+B` / `Ctrl+I` / `Ctrl+Shift+L` | Bold / italic / task |
| `Tab` / `Shift+Tab`, `Enter` | Indent list, continue list |
| `Ctrl+,` | Settings |
| `Ctrl+S` / `Ctrl+W` | Save / close a Markdown file opened from outside the notes folder |

On macOS, `⌘` works wherever the table says `Ctrl`.

---

## Download

Ready-to-run builds are on the [Releases](https://github.com/vlko/WolfMark/releases) page – Native AOT and
self-contained, no installer and no .NET runtime needed:

- **Windows x64 / ARM64:** unzip and run `WolfMark.exe`. The builds are not signed yet, so SmartScreen asks for
  confirmation on the first start.
- **macOS Apple Silicon** (`WolfMark-<version>-osx-arm64.zip`): unzip and move `WolfMark.app` to Applications. The app
  is not notarised, so macOS says it *could not verify "WolfMark" is free of malware*. Click *Done*, then open
  **System Settings → Privacy & Security** and choose **Open Anyway** next to the WolfMark message (or run
  `xattr -dr com.apple.quarantine /Applications/WolfMark.app`). Data lives in `~/Library/Application Support/WolfMark`.
- **Android** (`WolfMark-<version>-android.apk`): a companion for sharing into your notes, reading and editing them, see
  [below](#android-share-read-and-edit-your-notes).
- **Linux x64** (`WolfMark-<version>-linux-x64.tar.gz`): unpack and run `./wolfmark`; `INSTALL.txt` inside adds a menu
  entry. Data lives in `~/.local/share/WolfMark`; notes default to a `WolfMark` folder in your Documents folder (XDG
  user dirs, else home).

The macOS and Linux app is the same notebook – notes, calendar, history, search, Claude Code import, tables, full
view and Markdown files from anywhere – on an [Avalonia](https://avaloniaui.net) UI.

- **Open .md files with WolfMark:** Settings → *General* → *Markdown files*. On macOS this needs `WolfMark.app`
  (Finder also lists it under *Open With*); on Linux it adds a desktop entry and sets it with `xdg-mime`.
- **Portable:** unpack anywhere you can write (a USB drive, not `Program Files`) and switch on Settings → *General* →
  *Portable mode*; see [Portable mode](#your-data-plain-markdown-in-onedrive). Works for the Windows and Linux
  builds and for a macOS app run from outside Applications.
- Windows only: spell check and a global quick-note shortcut of the app's own (elsewhere the system's shortcut
  runs `--quick-note`). The app icon can be chosen on Windows and Linux (on macOS the Dock shows the bundle's icon).

Releases are built by [`.github/workflows/release.yml`](.github/workflows/release.yml) when a version tag is pushed:

```powershell
git tag v0.2.0          # v0.2.0-rc.1 for a pre-release
git push origin v0.2.0
```

## Building from source

Requirements: the .NET 11 SDK from [`global.json`](global.json) (currently 11.0.100); for the Windows app
Windows 11 22H2 or later (build 22621) and optionally Visual Studio 2026.

```powershell
dotnet build WolfMark.sln -p:Platform=x64
dotnet test --solution WolfMark.CrossPlatform.slnf
dotnet run --project src/WolfMark.App -p:Platform=x64
dotnet build src/WolfMark.App -c Release -r win-x64 -p:Platform=x64     # creates WolfMark.pri, needed by publish
dotnet publish src/WolfMark.App -c Release -r win-x64 -p:Platform=x64   # Native AOT, self-contained (arm64: -r win-arm64 -p:Platform=ARM64)
```

The domain libraries and all tests also build and run on Linux/WSL
(`dotnet test --solution WolfMark.CrossPlatform.slnf`); the WinUI projects can be type-checked there but not run.

Benchmarks of the editor's hot paths (lexing a line, opening a note, a keystroke in a long note) and of file-name
parsing: `dotnet run -c Release --project benchmarks/WolfMark.Benchmarks -- --filter *`.

Smoke tests run the published apps on isolated demo data (CI runs both): `pwsh tools/smoke-windows.ps1 -PublishDir
publish/win-x64` checks the AOT build's dependencies, single instance, `.md` files as arguments, the quick note, links,
a note changed by another program, starts with damaged settings or an unusable index, the editor through UI
Automation (its text read, moved over, selected and set as a screen reader or a UI test would –
[ADR 0023](docs/adr/0023-editor-ui-automation.md)), the screenshots and the startup time
([ADR 0011](docs/adr/0011-startup-time.md)); `-Checks editorperf` types into a long note with and without a UI
Automation client and compares the latency; `tools/smoke-linux.sh <WolfMark.Desktop>` checks the
macOS/Linux app the same way on Linux (under Xvfb, without the UI Automation checks).

The macOS/Linux app needs `clang` and `zlib1g-dev` (Linux) or Xcode command line tools (macOS) for Native AOT, and
publishes in two steps – a direct `dotnet publish` loses the compiled XAML ([ADR 0005](docs/adr/0005-avalonia-port.md)):

```bash
dotnet run --project src/WolfMark.Desktop -- --demo /tmp/wolfmark-demo
dotnet build src/WolfMark.Desktop -c Release -r linux-x64              # osx-arm64 on a Mac
dotnet publish src/WolfMark.Desktop -c Release -r linux-x64 --no-build
tools/package-desktop.sh linux-x64 0.2.0 src/WolfMark.Desktop/bin/Release/net11.0/linux-x64/publish dist
```

| Project | Contents | Target |
|---|---|---|
| `WolfMark.Core` | Note path/name grammar, tags and palette, Markdown lexer and incremental model, editing commands, undo, calendar maths, settings (System.Text.Json source generation) | `net11.0` |
| `WolfMark.Storage` | Directory engine (enumeration, CRUD, atomic writes, recycle bin), debounced watcher with echo suppression, `tags.json`, local settings, logging | `net11.0` |
| `WolfMark.Index` | SQLite (WAL, single writer), FTS5, sqlite-vec, incremental indexer, `calendar_days`, history, hybrid search | `net11.0` |
| `WolfMark.Sync.ClaudeCode` | Import of prompts from Claude Code transcripts, filtering, secret redaction, idempotent sync | `net11.0` |
| `WolfMark.Editor` | Markdown editor drawn with Win2D/DirectWrite (per-line layouts, Windows spell checker) | WinUI 3 |
| `WolfMark.Presentation` | View models, `AppHost`, UI-neutral infrastructure shared by both apps | `net11.0` |
| `WolfMark.App` | Window, calendar, history, search, settings – UI written in C# without XAML | WinUI 3 |
| `WolfMark.Desktop` | The macOS/Linux app: the same UI on Avalonia, Markdown editor on AvaloniaEdit | Avalonia 12 |

Engineering rules – no reflection under AOT, no I/O on the UI thread, files as the source of truth – are in
[`CLAUDE.md`](CLAUDE.md); design decisions in [`docs/adr`](docs/adr), the full specification in
[`SPEC.md`](SPEC.md) and the roadmap in [`BACKLOG.md`](BACKLOG.md).

### Regenerating the screenshots

The images above come from the real app running on generated demo data (English notes with a few tags, a table,
three Claude Code projects and a project README outside the notes folder, all relative to today). Demo mode keeps everything – notes, transcripts, settings and index –
inside the given folder and never touches your own notes. `--screenshots` generates the demo anew each time, so the
images always show today:

```powershell
WolfMark.App.exe --demo %TEMP%\WolfMarkDemo                                  # explore the demo
WolfMark.App.exe --demo %TEMP%\WolfMarkDemo --screenshots docs\screenshots   # capture and exit
```

The macOS/Linux app takes the same switches (`WolfMark.Desktop --demo … --screenshots …`); it draws its windows into
the images itself, so it also works without a screen (under Xvfb, as the smoke test does).

For a release, `pwsh tools/release-screenshots.ps1` does it in one go on Windows: it rebuilds the app, runs the
smoke tests in a temp folder (the status bar in the pictures shows the notes' path) and puts the pictures and the
tests' report into `publish/release-screenshots` to be looked through before they replace those in
`docs/screenshots`.

## Android: share, read and edit your notes

<table>
<tr>
<td><img src="docs/screenshots/android/week-light.png" alt="Android: the week band, the open note and the history" width="230"></td>
<td><img src="docs/screenshots/android/month.png" alt="Android: the month with the history under it" width="230"></td>
<td><img src="docs/screenshots/android/week-dark.png" alt="Android: the dark theme" width="230"></td>
</tr>
</table>

There is a small Android app in the [`android/`](android/README.md) folder. This is what it does:

- **Sharing.** Share a link, a selection, a whole text or pictures from any app on the phone and it becomes a note
  with the tag `Share` (`YYYY/MM/DD/Share_HHmm.md`, pictures in the day's `assets`).
  - When the phone and the computer are on the same network, the note goes **straight to WolfMark on the computer**,
    encrypted. Switch it on in *Settings → Sharing from the phone* (off by default).
  - Otherwise the phone writes the note **through OneDrive**. Without a connection the share waits on the phone and is
    sent later, once.
  - WolfMark on the computer says when a share arrives – a notice with the note's title and *Open*, on Windows also a
    system notification when the window is hidden.
- **Reading.** The app shows your notes in the look of the desktop: the day, the week band coloured by tags, the
  month, tag tabs and rendered Markdown, with a copy on the phone for reading without a connection. Tables are
  grids and pictures small previews, as on the desktop; tap a picture to see it whole. Every line reads as a line
  of its own, as it was typed.
- **Tasks.** Tap the box of a task while reading and it is ticked – no editor needed. The switch in the history's
  header shows what is still to do: the notes with open tasks and their tasks. The calendar says how many each day
  has left.
- **Writing and editing.** The + starts a new note of today; the pencil above a note opens it as Markdown, coloured
  as the desktop colours it in raw mode, with the screen to itself. Select some text and the menu over it has the
  desktop's formatting – bold, italic, code, link, headings, list, task, quote. *Format* beside *Raw* shows how it
  will read. *done* sends the note to OneDrive at once, or later when the phone is offline now. Tapping a note's tag
  changes it (a rename in OneDrive, so only with a connection). The editor's bar has a button that makes the line a
  task, and one that adds a photo – taken now or picked – which goes to the day's `assets` with the note.
- **Markdown files from other apps.** A `.md` file tapped in a file manager, in a mail attachment or among the
  downloads opens in WolfMark to read. *Copy to my notes* makes it a note of today under the file's own name; the
  file itself is never changed.
- **The day page.** The button in the top bar shows the selected day as one timeline, as on the desktop: notes in
  full, Claude Code prompts and the ends of their turns in lanes, long notes folded, and the 24 hours at a glance
  above – with the time outside your working hours (Settings) striped. `‹ ›` move between days that have notes.
- **Quick ways in and out.** *New note* from the app icon's shortcut or a quick-settings tile; an open note can be
  handed to another app as text or as the `.md` file.

<table>
<tr>
<td><img src="docs/screenshots/android/edit-light.png" alt="Android: a note being edited, Markdown highlighted" width="230"></td>
<td><img src="docs/screenshots/android/format-menu.png" alt="Android: the formatting menu over a selection" width="230"></td>
<td><img src="docs/screenshots/android/conflict-light.png" alt="Android: a note changed elsewhere, the difference and the choices" width="230"></td>
</tr>
<tr>
<td><img src="docs/screenshots/android/open-tasks.png" alt="Android: the open tasks in place of the history" width="230"></td>
<td><img src="docs/screenshots/android/external-file.png" alt="Android: a Markdown file from another app, with Copy to my notes" width="230"></td>
<td><img src="docs/screenshots/android/conflict-copy.png" alt="Android: a conflict copy beside its note, and the ways out" width="230"></td>
</tr>
<tr>
<td><img src="docs/screenshots/android/day-page.png" alt="Android: the day page – the 24 hours and the day as one timeline" width="230"></td>
<td></td>
<td></td>
</tr>
</table>

Two things to know before you try it:

- **Editing is careful.** An edit is written only over the version it started from. If the note changed elsewhere
  in the meantime nothing is overwritten: the app shows the difference line by line and you choose – keep yours,
  take the other version, save yours as a new note beside it, or *edit by hand* with both versions in the editor
  between `<<<<<<<` and `>>>>>>>`. The app never deletes a note, and renames one only when you change its tag.
- **A conflict copy can be dealt with on the phone.** When OneDrive on a computer keeps two versions of a note
  (`work_1403-MYPC.md`), the copy has a mark in the history. Tap it: the app shows what the two differ in and offers
  to merge them by hand, take the copy's version, keep both as notes, or move the copy to the notes' trash – from
  where the computer can put it back. That is the only thing the phone ever removes, and it only moves it.
  *Settings → Waiting* lists everything that waits for you or for a connection.
- **It needs your notes in OneDrive.** The phone signs in to your Microsoft account and reads the notes folder
  there, so it works only when the desktop app keeps its notes in OneDrive (the default on Windows). Notes in
  another folder, in portable mode or in a different cloud are out of its reach.

**Getting it.** `WolfMark-<version>-android.apk` is on the [Releases](https://github.com/vlko/WolfMark/releases)
page: open it on the phone and allow the installation (it is not in Google Play). Building it yourself needs a
signing key and a Microsoft app registration of your own – the steps are in [`android/README.md`](android/README.md).

## Roadmap

Next on the list: semantic search and similar notes with a local embedding model, a local MCP server so Claude can search your notebook, signed packages
(MSIX/winget, notarised macOS app) and automatic updates.
See [`BACKLOG.md`](BACKLOG.md).

## License

[MIT](LICENSE) © 2026 vlko. Barlow fonts are licensed under the SIL Open Font License. The libraries the builds
contain and their licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
