package io.github.vlko.wolfmark.core

import java.time.LocalDate
import java.time.LocalTime
import java.time.temporal.IsoFields
import java.util.Locale

/** The language the names of days and months are written in – the language of the UI. */
enum class TemplateLanguage { ENGLISH, SLOVAK }

/**
 * What a template is filled in with. The day is the note's day. [previous], [openTasks] and [olderNotes] come from
 * other notes of the tag and are read only when the template asks for them ([NoteTemplate.needs]).
 *
 * @param previous the last older note of the tag as a wiki link target (`2026/12/16/meeting_0900`); empty when there is none
 * @param openTasks the text of that note, for `{{open.tasks}}`; empty when there is none
 * @param olderNotes texts of older notes of the tag, the newest first, for `{{number}}`
 */
data class TemplateContext(
    val date: LocalDate,
    val time: LocalTime,
    val tag: String?,
    val language: TemplateLanguage,
    val previous: String = "",
    val openTasks: String = "",
    val olderNotes: List<String> = emptyList(),
)

/** What a template wants from other notes of its tag. */
enum class TemplateNeed { PREVIOUS, OPEN_TASKS, NUMBER }

/** A filled-in template and where the caret goes (`{{cursor}}`, otherwise the end). */
data class ExpandedTemplate(val text: String, val caret: Int)

/**
 * Templates of notes (M9-05, ADR 0024): text with `{{variables}}` a new note of a tag starts with. The desktop's
 * `NoteTemplate` is the same rule; both are checked against `testdata/note-templates.json` – that is why the names
 * of days and months are tables here and not the locale's, and why the pattern of `{{number}}` is matched by hand.
 *
 * A variable is `{{name}}`, for dates also `{{name+7}}` (days), `{{name.link}}` (wiki link to that day) and
 * `{{name:format}}` (`d dd ddd dddd M MM MMM MMMM yy yyyy H HH mm`, anything else as written). What is not a known
 * variable stays in the text as it is. The phone only fills templates in; they are written on the desktop.
 */
object NoteTemplate {
    /** How many older notes of the tag are looked through for `{{number}}`. */
    const val MAX_OLDER_NOTES = 30

    private const val OPEN = "{{"
    private const val CLOSE = "}}"
    private const val LINK_SUFFIX = ".link"

    private val WEEKDAY_NAMES = listOf("monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday")
    private val DATE_NAMES = setOf("date", "date.long", "day", "day.short", "day.number", "week", "month", "month.number", "quarter", "year")
    private val OTHER_NAMES = setOf("tag", "cursor", "previous", "open.tasks", "number", "time")

    private val DAYS = listOf(
        listOf("Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"),
        listOf("pondelok", "utorok", "streda", "štvrtok", "piatok", "sobota", "nedeľa"),
    )
    private val SHORT_DAYS = listOf(
        listOf("Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"),
        listOf("po", "ut", "st", "št", "pi", "so", "ne"),
    )
    private val MONTHS = listOf(
        listOf("January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"),
        listOf("január", "február", "marec", "apríl", "máj", "jún", "júl", "august", "september", "október", "november", "december"),
    )

    /** The month after a day number ("17. decembra"); English has one form. */
    private val MONTHS_OF_DATE = listOf(
        MONTHS[0],
        listOf("januára", "februára", "marca", "apríla", "mája", "júna", "júla", "augusta", "septembra", "októbra", "novembra", "decembra"),
    )
    private val SHORT_MONTHS = listOf(
        listOf("Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"),
        listOf("jan", "feb", "mar", "apr", "máj", "jún", "júl", "aug", "sep", "okt", "nov", "dec"),
    )

    private class Part(val name: String, val start: Int, val end: Int, val offset: Int, val link: Boolean, val format: String?, val known: Boolean)

    private class Segment(val kind: Int, val text: String) // 0 text, 1 anything, 2 the number

    /** What the template wants from other notes of its tag – nothing is read for a template that wants nothing. */
    fun needs(template: String): Set<TemplateNeed> {
        val needs = HashSet<TemplateNeed>()
        for (part in parts(template)) {
            when (part.name) {
                "previous" -> needs += TemplateNeed.PREVIOUS
                "open.tasks" -> needs += TemplateNeed.OPEN_TASKS
                "number" -> needs += TemplateNeed.NUMBER
            }
        }
        return needs
    }

    /** The template filled in. Line ends are `\n`. */
    fun expand(template: String, context: TemplateContext): ExpandedTemplate {
        val text = template.replace("\r\n", "\n").replace('\r', '\n')
        val result = StringBuilder(text.length + 64)
        var caret = -1
        var lineStart = 0
        while (lineStart <= text.length) {
            var lineEnd = text.indexOf('\n', lineStart)
            if (lineEnd < 0) lineEnd = text.length
            val line = text.substring(lineStart, lineEnd)
            val parts = parts(line)
            var number: String? = null
            var at = 0
            for (part in parts) {
                result.append(line, at, part.start)
                at = part.end
                when (part.name) {
                    "cursor" -> if (caret < 0) caret = result.length
                    "number" -> {
                        val value = number ?: nextNumber(line, parts, context.olderNotes)
                        number = value
                        result.append(value)
                    }
                    else -> result.append(value(part, context) ?: line.substring(part.start, part.end))
                }
            }
            result.append(line, at, line.length)
            if (lineEnd == text.length) break
            result.append('\n')
            lineStart = lineEnd + 1
        }
        return ExpandedTemplate(result.toString(), if (caret < 0) result.length else caret)
    }

    /**
     * The open tasks of a note, one per line as `- [ ] text` – what `{{open.tasks}}` carries over. Tasks in fenced
     * code are no tasks; indentation and the list marker are not kept.
     */
    fun openTasksOf(noteText: String): String {
        val result = StringBuilder()
        var inCode = false
        for (raw in noteText.split('\n')) {
            val line = raw.trim()
            if (line.startsWith("```") || line.startsWith("~~~")) {
                inCode = !inCode
                continue
            }
            if (inCode || line.length < 5 || line[0] !in "-*+" || !line[1].isWhitespace()) continue
            val box = line.substring(1).trimStart()
            if (!box.startsWith("[ ]") || (box.length > 3 && !box[3].isWhitespace())) continue
            if (result.isNotEmpty()) result.append('\n')
            result.append("- [ ] ").append(box.substring(3).trim())
        }
        return result.toString()
    }

    /**
     * The number for a template line with `{{number}}`: the line is a pattern – its text must be there, other
     * variables stand for anything, and where the number is a number is expected. The first line of the newest
     * older note that fits gives the number; the result is one more, as wide as it was (`007` → `008`). "1" when
     * nothing fits.
     */
    private fun nextNumber(line: String, parts: List<Part>, olderNotes: List<String>): String {
        val pattern = ArrayList<Segment>()
        fun addText(raw: String) {
            val text = if (pattern.isEmpty()) raw.trimStart() else raw
            if (text.isEmpty()) return
            if (pattern.isNotEmpty() && pattern.last().kind == 0) {
                pattern[pattern.size - 1] = Segment(0, pattern.last().text + text)
            } else {
                pattern += Segment(0, text)
            }
        }

        var at = 0
        var hasNumber = false
        for (part in parts) {
            addText(line.substring(at, part.start))
            at = part.end
            if (part.name == "number" && !hasNumber) {
                pattern += Segment(2, "")
                hasNumber = true
            } else if (part.name == "cursor") {
                // nothing is written there
            } else if (part.known && (pattern.isEmpty() || pattern.last().kind != 1)) {
                pattern += Segment(1, "")
            } else if (!part.known) {
                addText(line.substring(part.start, part.end))
            }
        }
        addText(line.substring(at))

        for (note in olderNotes.take(MAX_OLDER_NOTES)) {
            for (raw in note.split('\n')) {
                val candidate = raw.trimEnd('\r').trimEnd()
                val found = IntArray(2)
                if (!match(pattern, 0, candidate, 0, found)) continue
                val value = candidate.substring(found[0], found[0] + found[1]).toLongOrNull() ?: continue
                if (value == Long.MAX_VALUE) continue
                val next = (value + 1).toString()
                return if (candidate[found[0]] == '0' && found[1] > 1) next.padStart(found[1], '0') else next
            }
        }
        return "1"
    }

    private fun match(pattern: List<Segment>, index: Int, line: String, from: Int, number: IntArray): Boolean {
        if (index == pattern.size) return from == line.length
        var at = from
        val segment = pattern[index]
        when (segment.kind) {
            0 -> {
                if (index == 0) while (at < line.length && line[at].isWhitespace()) at++
                val text = if (index == pattern.size - 1) segment.text.trimEnd() else segment.text
                return line.startsWith(text, at) && match(pattern, index + 1, line, at + text.length, number)
            }
            2 -> {
                if (index == 0) while (at < line.length && line[at].isWhitespace()) at++
                var end = at
                while (end < line.length && line[end] in '0'..'9') end++
                if (end == at || end - at > 18) return false
                val savedStart = number[0]
                val savedLength = number[1]
                number[0] = at
                number[1] = end - at
                if (match(pattern, index + 1, line, end, number)) return true
                number[0] = savedStart
                number[1] = savedLength
                return false
            }
            else -> {
                for (next in at..line.length) {
                    if (match(pattern, index + 1, line, next, number)) return true
                }
                return false
            }
        }
    }

    /** The value of a variable; null when it is none the app knows (it then stays in the text). */
    private fun value(part: Part, context: TemplateContext): String? {
        when (part.name) {
            "tag" -> return context.tag ?: ""
            "previous" -> return if (context.previous.isEmpty()) "" else "[[" + context.previous + "]]"
            "open.tasks" -> return openTasksOf(context.openTasks)
            "time" -> return format(part.format ?: "HH:mm", context.date, context.time, context.language)
        }
        val date = (dateOf(part.name, context.date) ?: return null).plusDays(part.offset.toLong())
        if (part.link) return "[[" + format("yyyy-MM-dd", date, context.time, context.language) + "]]"
        part.format?.let { return format(it, date, context.time, context.language) }
        return when (part.name) {
            "date.long" -> format(if (context.language == TemplateLanguage.SLOVAK) "d. MMMM yyyy" else "d MMMM yyyy", date, context.time, context.language)
            "day" -> format("dddd", date, context.time, context.language)
            "day.short" -> format("ddd", date, context.time, context.language)
            "day.number" -> format("d", date, context.time, context.language)
            "week" -> date.get(IsoFields.WEEK_OF_WEEK_BASED_YEAR).toString()
            "month" -> format("MMMM", date, context.time, context.language)
            "month.number" -> format("M", date, context.time, context.language)
            "quarter" -> "Q" + (date.monthValue + 2) / 3
            "year" -> format("yyyy", date, context.time, context.language)
            else -> format("yyyy-MM-dd", date, context.time, context.language)
        }
    }

    private fun weekdayIndex(date: LocalDate) = date.dayOfWeek.value - 1 // Monday = 0

    private fun startOfWeek(date: LocalDate): LocalDate = date.minusDays(weekdayIndex(date).toLong())

    /** The day a date variable starts from; null when the name is no date variable. */
    private fun dateOf(name: String, date: LocalDate): LocalDate? {
        if (name in DATE_NAMES) return date
        when (name) {
            "yesterday" -> return date.minusDays(1)
            "tomorrow" -> return date.plusDays(1)
            "week.start" -> return startOfWeek(date)
            "week.end" -> return startOfWeek(date).plusDays(6)
        }
        val next = name.startsWith("next.")
        val weekday = WEEKDAY_NAMES.indexOf(if (next) name.substring(5) else name)
        if (weekday < 0) return null
        val inWeek = startOfWeek(date).plusDays(weekday.toLong())
        return if (next && !inWeek.isAfter(date)) inWeek.plusDays(7) else inWeek
    }

    private fun run(pattern: String, at: Int): Int {
        val c = pattern[at]
        if (c !in "dMyHm") return 1
        var end = at + 1
        while (end < pattern.length && pattern[end] == c) end++
        return end - at
    }

    private fun two(value: Int) = if (value < 10) "0$value" else value.toString()

    /**
     * A date written by a pattern: runs of `d`, `M`, `y`, `H` and `m` are parts of the date, everything else is
     * text. The month's full name follows a day number in the form it has there ("17. decembra") – when the
     * pattern has a day number.
     */
    private fun format(pattern: String, date: LocalDate, time: LocalTime, language: TemplateLanguage): String {
        val lang = language.ordinal
        var hasDayNumber = false
        var i = 0
        while (i < pattern.length) {
            val run = run(pattern, i)
            if (pattern[i] == 'd' && run <= 2) hasDayNumber = true
            i += run
        }

        val result = StringBuilder(pattern.length + 8)
        i = 0
        while (i < pattern.length) {
            val c = pattern[i]
            val run = run(pattern, i)
            when (c) {
                'd' -> result.append(
                    when (run) {
                        1 -> date.dayOfMonth.toString()
                        2 -> two(date.dayOfMonth)
                        3 -> SHORT_DAYS[lang][weekdayIndex(date)]
                        else -> DAYS[lang][weekdayIndex(date)]
                    },
                )
                'M' -> result.append(
                    when (run) {
                        1 -> date.monthValue.toString()
                        2 -> two(date.monthValue)
                        3 -> SHORT_MONTHS[lang][date.monthValue - 1]
                        else -> (if (hasDayNumber) MONTHS_OF_DATE else MONTHS)[lang][date.monthValue - 1]
                    },
                )
                'y' -> result.append(if (run == 2) two(date.year % 100) else date.year.toString().padStart(4, '0'))
                'H' -> result.append(if (run == 1) time.hour.toString() else two(time.hour))
                'm' -> result.append(if (run == 1) time.minute.toString() else two(time.minute))
                else -> result.append(c)
            }
            i += run
        }
        return result.toString()
    }

    /** The `{{…}}` of a text, in order. A pair of braces that holds another opening pair or a line end is text. */
    private fun parts(text: String): List<Part> {
        val parts = ArrayList<Part>()
        var at = 0
        while (true) {
            val start = text.indexOf(OPEN, at)
            if (start < 0) return parts
            val end = text.indexOf(CLOSE, start + 2)
            if (end < 0) return parts
            val inner = text.substring(start + 2, end)
            if (inner.contains(OPEN) || inner.contains('\n')) {
                at = start + 2
                continue
            }
            parts += parse(inner, start, end + 2)
            at = end + 2
        }
    }

    private fun parse(innerText: String, start: Int, end: Int): Part {
        var inner = innerText
        var format: String? = null
        val colon = inner.indexOf(':')
        if (colon >= 0) {
            format = inner.substring(colon + 1)
            inner = inner.substring(0, colon)
        }

        var name = inner.trim().lowercase(Locale.ROOT)
        val link = name.endsWith(LINK_SUFFIX)
        if (link) name = name.removeSuffix(LINK_SUFFIX)

        var offset = 0
        val sign = name.lastIndexOfAny(charArrayOf('+', '-'))
        if (sign > 0 && sign < name.length - 1 && name.length - sign <= 6) {
            val digits = name.substring(sign + 1)
            if (digits.all { it in '0'..'9' }) {
                offset = if (name[sign] == '-') -digits.toInt() else digits.toInt()
                name = name.substring(0, sign).trimEnd()
            }
        }

        val isDate = dateOf(name, LocalDate.of(2000, 1, 3)) != null
        val known = isDate || (name in OTHER_NAMES && !link && offset == 0 && (format == null || name == "time"))
        return Part(if (known) name else "", start, end, offset, link, format, known)
    }
}
