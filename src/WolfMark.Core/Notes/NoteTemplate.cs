using System.Globalization;
using System.Text;
using WolfMark.Core.Calendar;

namespace WolfMark.Core.Notes;

/// <summary>The language the names of days and months are written in – the language of the UI.</summary>
public enum TemplateLanguage
{
    English,
    Slovak,
}

/// <summary>
/// What a template is filled in with. The day is the note's day. <see cref="Previous"/>, <see cref="OpenTasks"/>
/// and <see cref="OlderNotes"/> come from other notes of the tag and are read only when the template asks for them
/// (<see cref="NoteTemplate.Needs"/>).
/// </summary>
/// <param name="Previous">The last older note of the tag as a wiki link target (<c>2026/12/16/meeting_0900</c>); empty when there is none.</param>
/// <param name="OpenTasks">The text of that note, for <c>{{open.tasks}}</c>; empty when there is none.</param>
/// <param name="OlderNotes">Texts of older notes of the tag, the newest first, for <c>{{number}}</c>.</param>
public sealed record TemplateContext(
    DateOnly Date,
    TimeOnly Time,
    string? Tag,
    TemplateLanguage Language,
    string Previous = "",
    string OpenTasks = "",
    IReadOnlyList<string>? OlderNotes = null);

/// <summary>What a template wants from other notes of its tag.</summary>
[Flags]
public enum TemplateNeeds
{
    None = 0,
    Previous = 1,
    OpenTasks = 2,
    Number = 4,
}

/// <summary>A filled-in template and where the caret goes (<c>{{cursor}}</c>, otherwise the end).</summary>
public readonly record struct ExpandedTemplate(string Text, int Caret);

/// <summary>A variable offered in the template editor: what is typed and what it is for (a resource key suffix).</summary>
public readonly record struct TemplateVariable(string Name, string Group);

/// <summary>
/// Templates of notes (M9-05, ADR 0024): text with <c>{{variables}}</c> a new note of a tag starts with. The rules
/// exist twice – here and in the Android app's <c>NoteTemplate</c> – and are held together by
/// <c>testdata/note-templates.json</c>; that is why the names of days and months are tables here and not the
/// culture's, and why the pattern of <c>{{number}}</c> is matched by hand and not by a regular expression.
/// <para>
/// A variable is <c>{{name}}</c>, for dates also <c>{{name+7}}</c> (days), <c>{{name.link}}</c> (wiki link to that
/// day) and <c>{{name:format}}</c> (<c>d dd ddd dddd M MM MMM MMMM yy yyyy H HH mm</c>, anything else as written).
/// What is not a known variable stays in the text as it is.
/// </para>
/// </summary>
public static class NoteTemplate
{
    /// <summary>How many older notes of the tag are looked through for <c>{{number}}</c>.</summary>
    public const int MaxOlderNotes = 30;

    private const string Open = "{{";
    private const string Close = "}}";
    private const string LinkSuffix = ".link";

    private static readonly string[] WeekdayNames = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    private static readonly string[][] Days =
    [
        ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"],
        ["pondelok", "utorok", "streda", "štvrtok", "piatok", "sobota", "nedeľa"],
    ];

    private static readonly string[][] ShortDays =
    [
        ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"],
        ["po", "ut", "st", "št", "pi", "so", "ne"],
    ];

    private static readonly string[][] Months =
    [
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"],
        ["január", "február", "marec", "apríl", "máj", "jún", "júl", "august", "september", "október", "november", "december"],
    ];

    /// <summary>The month after a day number ("17. decembra"); English has one form.</summary>
    private static readonly string[][] MonthsOfDate =
    [
        Months[0],
        ["januára", "februára", "marca", "apríla", "mája", "júna", "júla", "augusta", "septembra", "októbra", "novembra", "decembra"],
    ];

    private static readonly string[][] ShortMonths =
    [
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"],
        ["jan", "feb", "mar", "apr", "máj", "jún", "júl", "aug", "sep", "okt", "nov", "dec"],
    ];

    /// <summary>What the template editor offers, in the order shown. Groups: date, week, other, notes.</summary>
    public static IReadOnlyList<TemplateVariable> Variables { get; } =
    [
        new("date", "date"), new("date.long", "date"), new("date:dd.MM.yyyy", "date"), new("time", "date"),
        new("day", "date"), new("day.short", "date"), new("day.number", "date"),
        new("month", "date"), new("month.number", "date"), new("quarter", "date"), new("year", "date"),
        new("yesterday", "date"), new("tomorrow", "date"), new("date+7", "date"), new("date.link", "date"),
        new("week", "week"), new("week.start", "week"), new("week.end", "week"),
        new("monday", "week"), new("friday", "week"), new("next.monday", "week"),
        new("tag", "other"), new("cursor", "other"),
        new("previous", "notes"), new("number", "notes"), new("open.tasks", "notes"),
    ];

    /// <summary>What the template wants from other notes of its tag – nothing is read for a template that wants nothing.</summary>
    public static TemplateNeeds Needs(string template)
    {
        var needs = TemplateNeeds.None;
        foreach (var part in Parts(template))
        {
            needs |= part.Name switch
            {
                "previous" => TemplateNeeds.Previous,
                "open.tasks" => TemplateNeeds.OpenTasks,
                "number" => TemplateNeeds.Number,
                _ => TemplateNeeds.None,
            };
        }

        return needs;
    }

    /// <summary>The template filled in. Line ends are <c>\n</c>.</summary>
    public static ExpandedTemplate Expand(string template, TemplateContext context)
    {
        template = template.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var result = new StringBuilder(template.Length + 64);
        var caret = -1;
        var lineStart = 0;
        while (lineStart <= template.Length)
        {
            var lineEnd = template.IndexOf('\n', lineStart);
            if (lineEnd < 0)
            {
                lineEnd = template.Length;
            }

            var line = template[lineStart..lineEnd];
            var parts = Parts(line);
            string? number = null;
            var at = 0;
            foreach (var part in parts)
            {
                result.Append(line, at, part.Start - at);
                at = part.End;
                switch (part.Name)
                {
                    case "cursor":
                        if (caret < 0)
                        {
                            caret = result.Length;
                        }

                        break;
                    case "number":
                        result.Append(number ??= NextNumber(line, parts, context.OlderNotes ?? []));
                        break;
                    default:
                        result.Append(Value(part, context) ?? line[part.Start..part.End]);
                        break;
                }
            }

            result.Append(line, at, line.Length - at);
            if (lineEnd == template.Length)
            {
                break;
            }

            result.Append('\n');
            lineStart = lineEnd + 1;
        }

        return new ExpandedTemplate(result.ToString(), caret < 0 ? result.Length : caret);
    }

    /// <summary>
    /// The open tasks of a note, one per line as <c>- [ ] text</c> – what <c>{{open.tasks}}</c> carries over. Tasks
    /// in fenced code are no tasks; indentation and the list marker are not kept.
    /// </summary>
    public static string OpenTasksOf(string noteText)
    {
        var result = new StringBuilder();
        var inCode = false;
        foreach (var raw in noteText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCode = !inCode;
                continue;
            }

            if (inCode || line.Length < 5 || line[0] is not ('-' or '*' or '+') || !char.IsWhiteSpace(line[1]))
            {
                continue;
            }

            var box = line.AsSpan(1).TrimStart();
            if (!box.StartsWith("[ ]") || (box.Length > 3 && !char.IsWhiteSpace(box[3])))
            {
                continue;
            }

            if (result.Length > 0)
            {
                result.Append('\n');
            }

            result.Append("- [ ] ").Append(box[3..].Trim());
        }

        return result.ToString();
    }

    /// <summary>
    /// The number for a template line with <c>{{number}}</c>: the line is a pattern – its text must be there, other
    /// variables stand for anything, and where the number is a number is expected. The first line of the newest
    /// older note that fits gives the number; the result is one more, as wide as it was (<c>007</c> → <c>008</c>).
    /// "1" when nothing fits.
    /// </summary>
    private static string NextNumber(string line, List<Part> parts, IReadOnlyList<string> olderNotes)
    {
        var pattern = new List<(int Kind, string Text)>(); // 0 text, 1 anything, 2 the number
        var at = 0;
        var hasNumber = false;
        foreach (var part in parts)
        {
            AddText(line[at..part.Start]);
            at = part.End;
            if (part.Name == "number" && !hasNumber)
            {
                pattern.Add((2, string.Empty));
                hasNumber = true;
            }
            else if (part.Name == "cursor")
            {
                // nothing is written there
            }
            else if (part.Known && (pattern.Count == 0 || pattern[^1].Kind != 1))
            {
                pattern.Add((1, string.Empty));
            }
            else if (!part.Known)
            {
                AddText(line[part.Start..part.End]);
            }
        }

        AddText(line[at..]);
        var count = 0;
        foreach (var note in olderNotes)
        {
            if (count++ == MaxOlderNotes)
            {
                break;
            }

            foreach (var raw in note.Split('\n'))
            {
                var candidate = raw.TrimEnd('\r').TrimEnd();
                (int Start, int Length) found = (0, 0);
                if (Match(pattern, 0, candidate, 0, ref found)
                    && long.TryParse(candidate.AsSpan(found.Start, found.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    && value < long.MaxValue)
                {
                    var next = (value + 1).ToString(CultureInfo.InvariantCulture);
                    return candidate[found.Start] == '0' && found.Length > 1 ? next.PadLeft(found.Length, '0') : next;
                }
            }
        }

        return "1";

        void AddText(string text)
        {
            if (pattern.Count == 0)
            {
                text = text.TrimStart(); // the pattern is compared with lines without their end – and the same at the start
            }

            if (text.Length == 0)
            {
                return;
            }

            if (pattern.Count > 0 && pattern[^1].Kind == 0)
            {
                pattern[^1] = (0, pattern[^1].Text + text);
            }
            else
            {
                pattern.Add((0, text));
            }
        }
    }

    private static bool Match(List<(int Kind, string Text)> pattern, int index, string line, int at, ref (int Start, int Length) number)
    {
        if (index == pattern.Count)
        {
            return at == line.Length;
        }

        var (kind, text) = pattern[index];
        switch (kind)
        {
            case 0:
                if (index == 0)
                {
                    while (at < line.Length && char.IsWhiteSpace(line[at]))
                    {
                        at++;
                    }
                }

                if (index == pattern.Count - 1)
                {
                    text = text.TrimEnd();
                }

                return at + text.Length <= line.Length && string.CompareOrdinal(line, at, text, 0, text.Length) == 0
                    && Match(pattern, index + 1, line, at + text.Length, ref number);
            case 2:
                if (index == 0)
                {
                    while (at < line.Length && char.IsWhiteSpace(line[at]))
                    {
                        at++;
                    }
                }

                var end = at;
                while (end < line.Length && char.IsAsciiDigit(line[end]))
                {
                    end++;
                }

                if (end == at || end - at > 18)
                {
                    return false;
                }

                var saved = number;
                number = (at, end - at);
                if (Match(pattern, index + 1, line, end, ref number))
                {
                    return true;
                }

                number = saved;
                return false;
            default:
                for (var next = at; next <= line.Length; next++)
                {
                    if (Match(pattern, index + 1, line, next, ref number))
                    {
                        return true;
                    }
                }

                return false;
        }
    }

    /// <summary>The value of a variable; null when it is none the app knows (it then stays in the text).</summary>
    private static string? Value(Part part, TemplateContext context)
    {
        switch (part.Name)
        {
            case "tag":
                return context.Tag ?? string.Empty;
            case "previous":
                return context.Previous.Length == 0 ? string.Empty : "[[" + context.Previous + "]]";
            case "open.tasks":
                return OpenTasksOf(context.OpenTasks);
            case "time":
                return Format(part.Format ?? "HH:mm", context.Date, context.Time, context.Language);
        }

        if (DateOf(part.Name, context.Date) is not { } date)
        {
            return null;
        }

        date = date.AddDays(part.Offset);
        if (part.Link)
        {
            return "[[" + Format("yyyy-MM-dd", date, context.Time, context.Language) + "]]";
        }

        if (part.Format is { } format)
        {
            return Format(format, date, context.Time, context.Language);
        }

        return part.Name switch
        {
            "date.long" => Format(context.Language == TemplateLanguage.Slovak ? "d. MMMM yyyy" : "d MMMM yyyy", date, context.Time, context.Language),
            "day" => Format("dddd", date, context.Time, context.Language),
            "day.short" => Format("ddd", date, context.Time, context.Language),
            "day.number" => Format("d", date, context.Time, context.Language),
            "week" => CalendarMath.IsoWeek(date).ToString(CultureInfo.InvariantCulture),
            "month" => Format("MMMM", date, context.Time, context.Language),
            "month.number" => Format("M", date, context.Time, context.Language),
            "quarter" => "Q" + ((date.Month + 2) / 3).ToString(CultureInfo.InvariantCulture),
            "year" => Format("yyyy", date, context.Time, context.Language),
            _ => Format("yyyy-MM-dd", date, context.Time, context.Language),
        };
    }

    /// <summary>The day a date variable starts from; null when the name is no date variable.</summary>
    private static DateOnly? DateOf(string name, DateOnly date)
    {
        switch (name)
        {
            case "date" or "date.long" or "day" or "day.short" or "day.number" or "week" or "month" or "month.number" or "quarter" or "year":
                return date;
            case "yesterday":
                return date.AddDays(-1);
            case "tomorrow":
                return date.AddDays(1);
            case "week.start":
                return CalendarMath.StartOfWeek(date);
            case "week.end":
                return CalendarMath.StartOfWeek(date).AddDays(6);
        }

        var next = name.StartsWith("next.", StringComparison.Ordinal);
        var weekday = Array.IndexOf(WeekdayNames, next ? name[5..] : name);
        if (weekday < 0)
        {
            return null;
        }

        var inWeek = CalendarMath.StartOfWeek(date).AddDays(weekday);
        return next && inWeek <= date ? inWeek.AddDays(7) : inWeek;
    }

    private static int WeekdayIndex(DateOnly date) => ((int)date.DayOfWeek + 6) % 7; // Monday = 0

    /// <summary>
    /// A date written by a pattern: runs of <c>d</c>, <c>M</c>, <c>y</c>, <c>H</c> and <c>m</c> are parts of the date,
    /// everything else is text. The month's full name follows a day number in the form it has there
    /// ("17. decembra") – when the pattern has a day number.
    /// </summary>
    private static string Format(string pattern, DateOnly date, TimeOnly time, TemplateLanguage language)
    {
        var lang = (int)language;
        var hasDayNumber = false;
        for (var i = 0; i < pattern.Length;)
        {
            var run = Run(pattern, i);
            hasDayNumber |= pattern[i] == 'd' && run <= 2;
            i += run;
        }

        var inv = CultureInfo.InvariantCulture;
        var result = new StringBuilder(pattern.Length + 8);
        for (var i = 0; i < pattern.Length;)
        {
            var c = pattern[i];
            var run = Run(pattern, i);
            switch (c)
            {
                case 'd':
                    result.Append(run switch
                    {
                        1 => date.Day.ToString(inv),
                        2 => date.Day.ToString("00", inv),
                        3 => ShortDays[lang][WeekdayIndex(date)],
                        _ => Days[lang][WeekdayIndex(date)],
                    });
                    break;
                case 'M':
                    result.Append(run switch
                    {
                        1 => date.Month.ToString(inv),
                        2 => date.Month.ToString("00", inv),
                        3 => ShortMonths[lang][date.Month - 1],
                        _ => (hasDayNumber ? MonthsOfDate : Months)[lang][date.Month - 1],
                    });
                    break;
                case 'y':
                    result.Append(run == 2 ? (date.Year % 100).ToString("00", inv) : date.Year.ToString("0000", inv));
                    break;
                case 'H':
                    result.Append(run == 1 ? time.Hour.ToString(inv) : time.Hour.ToString("00", inv));
                    break;
                case 'm':
                    result.Append(run == 1 ? time.Minute.ToString(inv) : time.Minute.ToString("00", inv));
                    break;
                default:
                    result.Append(c);
                    run = 1;
                    break;
            }

            i += run;
        }

        return result.ToString();
    }

    private static int Run(string pattern, int at)
    {
        var c = pattern[at];
        if (c is not ('d' or 'M' or 'y' or 'H' or 'm'))
        {
            return 1;
        }

        var end = at + 1;
        while (end < pattern.Length && pattern[end] == c)
        {
            end++;
        }

        return end - at;
    }

    /// <summary>The <c>{{…}}</c> of a text, in order. A pair of braces that holds another opening pair or a line end is text.</summary>
    private static List<Part> Parts(string text)
    {
        var parts = new List<Part>();
        var at = 0;
        while (true)
        {
            var start = text.IndexOf(Open, at, StringComparison.Ordinal);
            if (start < 0)
            {
                return parts;
            }

            var end = text.IndexOf(Close, start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                return parts;
            }

            var inner = text.AsSpan(start + 2, end - start - 2);
            if (inner.Contains(Open, StringComparison.Ordinal) || inner.Contains('\n'))
            {
                at = start + 2;
                continue;
            }

            parts.Add(Parse(inner, start, end + 2));
            at = end + 2;
        }
    }

    private static Part Parse(ReadOnlySpan<char> inner, int start, int end)
    {
        string? format = null;
        var colon = inner.IndexOf(':');
        if (colon >= 0)
        {
            format = inner[(colon + 1)..].ToString();
            inner = inner[..colon];
        }

        var name = inner.Trim().ToString().ToLowerInvariant();
        var link = name.EndsWith(LinkSuffix, StringComparison.Ordinal);
        if (link)
        {
            name = name[..^LinkSuffix.Length];
        }

        var offset = 0;
        var sign = name.LastIndexOfAny(['+', '-']);
        if (sign > 0 && sign < name.Length - 1 && name.Length - sign <= 6 && int.TryParse(name.AsSpan(sign + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var days))
        {
            offset = name[sign] == '-' ? -days : days;
            name = name[..sign].TrimEnd();
        }

        var isDate = DateOf(name, new DateOnly(2000, 1, 3)) is not null;
        var known = isDate
            ? true
            : name is "tag" or "cursor" or "previous" or "open.tasks" or "number" or "time" && !link && offset == 0 && (format is null || name == "time");
        return new Part(known ? name : string.Empty, start, end, offset, link, format, known);
    }

    private readonly record struct Part(string Name, int Start, int End, int Offset, bool Link, string? Format, bool Known);
}
