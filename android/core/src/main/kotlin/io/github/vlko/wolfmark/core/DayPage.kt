package io.github.vlko.wolfmark.core

/**
 * A note of the day as the day page reads it.
 *
 * @param created when the note was created, minutes of the day
 * @param isSession a Claude Code session note: its prompts go on the timeline one by one
 * @param text null: not read (not in the copy yet) – shown by its title
 * @param modified when the note was last changed, minutes of the day – only when that was on this day
 * @param createdToday false for a note of another day that was changed on this one: only its change is shown
 */
data class DayNote(
    val path: String,
    val created: Int,
    val tag: String?,
    val title: String,
    val isSession: Boolean,
    val text: String?,
    val modified: Int? = null,
    val createdToday: Boolean = true,
)

enum class DayEventKind {
    /** A note, whole, where it was created. */
    NOTE,

    /** Where a note was last changed: its title, leading to it. */
    NOTE_EDIT,

    /** A prompt of a Claude Code session. */
    TURN_START,

    /** The end of the turn: how long it took, the trace, the answer. */
    TURN_END,
}

/** What a session's lane does beside an event of the timeline. */
enum class DayLane {
    NONE, START, RUN, END, OPEN,

    /** The turn starts here and was stopped by the user: a mark of its own, no lane and no end of its own. */
    INTERRUPTED,
}

/**
 * An event of the day page.
 *
 * @param time minutes of the day; an end after midnight is past 24 h
 * @param sourceLine the line of the note the event leads to (0-based)
 * @param joined the end of a turn right under its own prompt: one block, no rule between them
 * @param lanes one mark per lane of the day
 * @param partner the index of the event this one belongs with (a prompt and its end, a note and its later change), -1 alone
 * @param header what the event is: the tag, the project, how it ended
 * @param body the event's Markdown, line by line
 * @param fold lines of [body] that stay shown while it is folded; null: not long enough to fold
 * @param until when an interrupted turn was stopped (as [time]): it has no end event to say so
 */
data class DayEvent(
    val kind: DayEventKind,
    val time: Int,
    val path: String,
    val sourceLine: Int,
    val tag: String?,
    val project: String?,
    val joined: Boolean,
    val lanes: List<DayLane>,
    val partner: Int,
    val header: String,
    val body: List<String>,
    val fold: Int?,
    val until: Int? = null,
) {
    val hours get() = time / 60 % 24
    val minutes get() = time % 60

    /** "09:27" – the hour of an end after midnight starts from 00 again. */
    val timeText get() = "%02d:%02d".format(hours, minutes)
}

/** Words the events need, in the language of the app. */
data class DayPageLabels(val untagged: String = "no tag", val unfinished: String = "unfinished", val finished: String = "finished", val edited: String = "edited")

/**
 * A day as one page (the desktop's `DayPage`, M9-02 / M12-30, ADR 0022): the day's notes whole and, between them,
 * the prompts of its Claude Code sessions – each at its own time, with the end of its turn as an event of its own,
 * so that what happened while Claude worked stands between the two. Sessions that run at the same time get a lane
 * each. The desktop composes one text of it for its editor; the phone shows the events as a list – what the events
 * are, their order, lanes and folds are the same rule, held together by `testdata/day-timeline.json`. Pure: the
 * caller reads the files.
 */
class DayPage private constructor(
    val events: List<DayEvent>,
    /** Lanes the day needs (0 when no turn has an end to run to). */
    val laneCount: Int,
    /** Notes shown whole (not the sessions). */
    val noteCount: Int,
    /** Prompts of Claude Code sessions. */
    val turnCount: Int,
    /** How long Claude worked that day, from the turns' own durations. */
    val workedSeconds: Int,
) {
    val isEmpty get() = events.isEmpty()

    private class Event(
        val kind: DayEventKind, val time: Int, val order: Int, val seq: Int, val note: DayNote,
        val lines: List<String>?, val project: String?, val turn: SessionTurn?, val startSeq: Int,
    )

    companion object {
        /** Lanes drawn side by side; a session past them runs without a lane. */
        const val MAX_LANES = 4

        /** Minutes between a note's creation and its last change from which the change is an event of its own. */
        const val MIN_EDIT_GAP = 10

        /** An event's text folds from this many lines on … */
        const val FOLD_FROM = 8

        /** … to this many. */
        const val FOLD_SHOWN = 5

        val EMPTY = DayPage(emptyList(), 0, 0, 0, 0)

        fun compose(notes: List<DayNote>, labels: DayPageLabels = DayPageLabels()): DayPage {
            val events = ArrayList<Event>()
            var noteCount = 0
            var turnCount = 0
            var worked = 0
            val parsed = notes.map { note ->
                val lines = note.text?.let { splitLines(it) }
                lines to if (note.isSession && lines != null) SessionNoteTurns.parse(lines) else null
            }
            val shown = oneOfEach(parsed)
            for ((n, note) in notes.withIndex()) {
                val (lines, session) = parsed[n]
                if (session == null || session.turns.isEmpty()) {
                    if (note.createdToday) {
                        noteCount++
                        events.add(Event(DayEventKind.NOTE, note.created, 1, events.size, note, lines, null, null, -1))
                    }
                    // A session note is rewritten by the import, not by its reader: its last change is no event.
                    val modified = note.modified
                    if (!note.isSession && modified != null && (!note.createdToday || modified - note.created >= MIN_EDIT_GAP)) {
                        events.add(Event(DayEventKind.NOTE_EDIT, modified, 1, events.size, note, lines, null, null, -1))
                    }
                    continue
                }

                for ((t, turn) in session.turns.withIndex()) {
                    // The same prompt of the same project at the same time is in another session note too.
                    if ((n to t) !in shown) continue
                    turnCount++
                    worked += turn.workedSeconds
                    val start = Event(DayEventKind.TURN_START, turn.start, 2, events.size, note, lines, session.project, turn, -1)
                    events.add(start)
                    val end = turn.end
                    // A turn the user stopped is its prompt alone: no end of its own, no lane to it.
                    if (end != null && !turn.isInterrupted) {
                        // An end before its start is past midnight; one in the same minute still comes after its prompt.
                        val time = if (end < turn.start) end + 24 * 60 else end
                        events.add(Event(DayEventKind.TURN_END, time, if (time == turn.start) 3 else 0, events.size, note, lines, session.project, turn, start.seq))
                    }
                }
            }

            // Times are minutes. Within one: what ends there and began earlier first, then the notes, then the prompts
            // in the order they were written – each with its own end right under it when the turn took less than a
            // minute. (All such ends after all the prompts of the minute made quick turns in a row look like turns at once.)
            events.sortWith(
                compareBy<Event> { it.time }
                    .thenBy { minOf(it.order, 2) }
                    .thenBy { if (it.order == 3) it.startSeq else it.seq }
                    .thenBy { it.order },
            )

            // A lane for every turn that has an end: the lowest one free at its start, kept until its end. An open
            // turn takes a lane for its own event only. Past MAX_LANES a turn has none.
            val laneOf = HashMap<Int, Int>()
            val busy = BooleanArray(MAX_LANES)
            var laneCount = 0
            for (ev in events) {
                if (ev.kind == DayEventKind.TURN_END) {
                    laneOf[ev.startSeq]?.let { busy[it] = false }
                    continue
                }
                if (ev.kind != DayEventKind.TURN_START || ev.turn!!.quoteLine < 0) continue
                val lane = busy.indexOfFirst { !it }
                if (lane < 0) continue
                laneOf[ev.seq] = lane
                laneCount = maxOf(laneCount, lane + 1)
                busy[lane] = !ev.turn.isOpen && !ev.turn.isInterrupted
            }

            val running = IntArray(laneCount) { -1 }
            val result = ArrayList<DayEvent>(events.size)
            for ((e, ev) in events.withIndex()) {
                val lanes = MutableList(laneCount) { if (running[it] >= 0) DayLane.RUN else DayLane.NONE }
                val lane = laneOf[if (ev.kind == DayEventKind.TURN_END) ev.startSeq else ev.seq]
                if (lane != null) {
                    when {
                        ev.kind == DayEventKind.TURN_END -> {
                            lanes[lane] = DayLane.END
                            running[lane] = -1
                        }
                        ev.turn!!.isOpen -> lanes[lane] = DayLane.OPEN
                        ev.turn.isInterrupted -> lanes[lane] = DayLane.INTERRUPTED
                        else -> {
                            lanes[lane] = DayLane.START
                            running[lane] = ev.seq
                        }
                    }
                }

                val joined = ev.kind == DayEventKind.TURN_END && e > 0 && events[e - 1].seq == ev.startSeq
                val body = ArrayList<String>()
                val (header, sourceLine) = append(ev, labels, body)
                var fold: Int? = null
                if ((ev.kind == DayEventKind.NOTE || ev.kind == DayEventKind.TURN_START) && body.size >= FOLD_FROM) {
                    val shown = QuoteFolds.shownOff(body, 0, body.size - 1, FOLD_SHOWN)
                    if (body.size - shown >= FOLD_FROM - FOLD_SHOWN) fold = shown
                }
                val turn = ev.turn
                val until = if (ev.kind == DayEventKind.TURN_START && turn != null && turn.isInterrupted) turn.end?.let { if (it < turn.start) it + 24 * 60 else it } else null
                result.add(DayEvent(ev.kind, ev.time, ev.note.path, sourceLine, ev.note.tag, ev.project, joined, lanes, -1, header, body, fold, until))
            }

            // Who belongs with whom: the end of a turn and its prompt, a note and its later change.
            val indexOf = HashMap<Int, Int>()
            val noteAt = HashMap<String, Int>()
            for ((e, ev) in events.withIndex()) {
                indexOf[ev.seq] = e
                if (ev.kind == DayEventKind.NOTE) noteAt[ev.note.path] = e
            }
            for ((e, ev) in events.withIndex()) {
                val partner = when (ev.kind) {
                    DayEventKind.TURN_END -> indexOf.getValue(ev.startSeq)
                    DayEventKind.NOTE_EDIT -> noteAt[ev.note.path] ?: -1
                    else -> -1
                }
                if (partner >= 0) {
                    result[e] = result[e].copy(partner = partner)
                    result[partner] = result[partner].copy(partner = e)
                }
            }

            return DayPage(result, laneCount, noteCount, turnCount, worked)
        }

        /**
         * The turns to show, one of each. A session that Claude Code carries on in a new transcript takes its whole
         * history along, and the import makes a note of each transcript – so the same prompt is in two session notes
         * (or three). The same prompt is one of the same project, written at the same minute, with the same text; of
         * its copies the one that knows most is shown: one with an end before one still open before one without a
         * turn, the first among equals.
         */
        private fun oneOfEach(parsed: List<Pair<List<String>?, SessionNote?>>): Set<Pair<Int, Int>> {
            val best = LinkedHashMap<String, Triple<Int, Int, Int>>()
            for ((n, entry) in parsed.withIndex()) {
                val lines = entry.first ?: continue
                val session = entry.second ?: continue
                for ((t, turn) in session.turns.withIndex()) {
                    val key = (listOf(session.project ?: "", turn.start.toString()) + lines.subList(turn.promptLine, turn.promptLine + turn.promptCount)).joinToString("\n")
                    val rank = if (turn.end != null) 2 else if (turn.isOpen) 1 else 0
                    val known = best[key]
                    if (known == null || rank > known.third) best[key] = Triple(n, t, rank)
                }
            }
            return best.values.mapTo(HashSet()) { it.first to it.second }
        }

        /** Fills the event's body; returns its header and the line of the note it leads to. */
        private fun append(ev: Event, labels: DayPageLabels, body: MutableList<String>): Pair<String, Int> {
            val note = ev.note
            val lines = ev.lines
            val tag = if (note.tag.isNullOrEmpty()) labels.untagged else note.tag
            when (ev.kind) {
                DayEventKind.NOTE -> {
                    if (lines == null) {
                        body.add(note.title)
                        return tag to 0
                    }
                    val (first, count) = SessionNoteTurns.trim(lines, SessionNoteTurns.frontMatterLines(lines), lines.size)
                    appendBody(lines, first, count, body)
                    return tag to if (count > 0) first else 0
                }

                DayEventKind.NOTE_EDIT -> {
                    body.add(note.title)
                    return "$tag · ${labels.edited}" to 0
                }

                DayEventKind.TURN_START -> {
                    val turn = ev.turn!!
                    val header = StringBuilder(tag)
                    if (!ev.project.isNullOrEmpty()) header.append(" · ").append(ev.project)
                    if (turn.isOpen) header.append(" · ").append(turn.mark ?: labels.unfinished)
                    else if (turn.isInterrupted) header.append(" · ").append(turn.mark).append(" · ").append(turn.duration)
                    appendBody(lines!!, turn.promptLine, turn.promptCount, body)
                    if (turn.isInterrupted && (turn.counts.isNotEmpty() || turn.quoteCount > 1)) {
                        // No end event: what the turn did before it was stopped stands under its prompt.
                        body.add("")
                        appendTrace(turn, lines, body)
                    }
                    if ((turn.end == null || turn.isInterrupted) && turn.tailCount > 0) {
                        // No end event to carry what follows the prompt (a compaction's summary).
                        body.add("")
                        appendBody(lines, turn.tailLine, turn.tailCount, body)
                    }
                    return header.toString() to turn.headingLine
                }

                DayEventKind.TURN_END -> {
                    val turn = ev.turn!!
                    val header = "${if (ev.project.isNullOrEmpty()) tag else ev.project} · ${turn.mark ?: labels.finished} · ${turn.duration}"
                    appendTrace(turn, lines!!, body)
                    if (turn.tailCount > 0) {
                        body.add("")
                        appendBody(lines, turn.tailLine, turn.tailCount, body)
                    }
                    return header to turn.quoteLine
                }
            }
        }

        /**
         * The quote of a turn without its first line's times: the header has them, so only its counts stay, as the
         * quote's first line; the names and the answer follow.
         */
        private fun appendTrace(turn: SessionTurn, lines: List<String>, body: MutableList<String>) {
            if (turn.counts.isNotEmpty()) body.add("> " + turn.counts)
            var rest = turn.quoteLine + 1
            var restCount = turn.quoteCount - 1
            if (turn.counts.isEmpty() && restCount > 0 && lines[rest].trimEnd() == ">") {
                rest++ // the empty quote line that parted the counts from the answer
                restCount--
            }
            appendBody(lines, rest, restCount, body)
        }

        /** Lines of a note as they are. A code block left open is closed: on the desktop it would take the next event with it. */
        private fun appendBody(lines: List<String>, first: Int, count: Int, body: MutableList<String>) {
            val tokens = ArrayList<MarkdownToken>()
            var state = LineState.NORMAL
            for (i in first until first + count) {
                tokens.clear()
                state = MarkdownLineLexer.tokenize(lines[i], state, tokens)
                body.add(lines[i])
            }
            if (state.kind == LineStateKind.FENCED_CODE) {
                body.add((if (state.fenceChar == '\u0000') '`' else state.fenceChar).toString().repeat(maxOf(3, state.fenceLength)))
            }
        }

        private fun splitLines(text: String) = text.replace("\r\n", "\n").replace('\r', '\n').split('\n')
    }
}
