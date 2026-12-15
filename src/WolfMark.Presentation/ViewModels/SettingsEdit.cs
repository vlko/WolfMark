using WolfMark.Core.Settings;

namespace WolfMark.App.ViewModels;

/// <summary>
/// What the Settings window of both apps edits, apart from the things only one system has (start with Windows,
/// the global shortcut, file associations). A view fills its controls from <see cref="From"/>, writes them back
/// into the same object and calls <see cref="ApplyTo"/>; a value a view does not show stays as it was.
/// </summary>
internal sealed class SettingsEdit
{
    /// <summary>The languages on offer; null = the system's.</summary>
    public static IReadOnlyList<string?> Languages => LanguageCodes;

    private static readonly string?[] LanguageCodes = [null, "sk-SK", "en-US"];

    public AppTheme Theme { get; set; }

    public string? Language { get; set; }

    public bool DateFormatsFromLanguage { get; set; }

    public bool Use24HourTime { get; set; }

    public bool CloseToTray { get; set; }

    /// <summary>Null = the default icon.</summary>
    public string? AppIcon { get; set; }

    /// <summary>As typed; blank keeps the current font.</summary>
    public string? EditorFontFamily { get; set; }

    public bool EditorMonospace { get; set; }

    public string? EditorMonoFontFamily { get; set; }

    public bool EditorLineNumbers { get; set; }

    public bool EditorColorEmoji { get; set; }

    /// <summary>Null or NaN (an emptied number box) keeps the current size.</summary>
    public double? EditorFontSize { get; set; }

    public int EditorMaxLineLength { get; set; }

    public EditorMode DefaultEditorMode { get; set; }

    /// <summary>Shade the time outside the working hours on the day page.</summary>
    public bool WorkHoursEnabled { get; set; }

    /// <summary>Minutes of the day.</summary>
    public int WorkFrom { get; set; }

    public int WorkTo { get; set; }

    /// <summary>The working days as <see cref="DayOfWeek"/> numbers.</summary>
    public List<int> WorkDays { get; set; } = [];

    public bool ClaudeEnabled { get; set; }

    /// <summary>As typed; blank = the default <c>~/.claude</c>.</summary>
    public string? ClaudeDirectory { get; set; }

    /// <summary>One project path per line, as typed.</summary>
    public string ClaudeExcludedProjects { get; set; } = string.Empty;

    public bool ClaudeRedactSecrets { get; set; }

    public bool ClaudeImportAnswers { get; set; }

    public bool ClaudeImportCompactSummaries { get; set; }

    public bool ClaudeWatchInRealTime { get; set; }

    /// <summary>Null or NaN keeps the current interval.</summary>
    public double? ClaudeIntervalMinutes { get; set; }

    public bool ShareEnabled { get; set; }

    /// <summary>Null or NaN keeps the current port.</summary>
    public double? SharePort { get; set; }

    /// <summary>Replace the key: phones that have the old one read the new one from the notes folder.</summary>
    public bool ShareNewKey { get; set; }

    /// <summary>The times offered for the working hours: every half hour of the day, and what a settings file says besides.</summary>
    public static int[] WorkTimeChoices(params int[] current) =>
        [.. Enumerable.Range(0, 49).Select(i => i * 30).Concat(current.Where(m => m is >= 0 and <= 24 * 60)).Distinct().Order()];

    /// <summary>"8:00", "17:30", "24:00".</summary>
    public static string WorkTimeText(int minutes) =>
        (minutes / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    public static SettingsEdit From(LocalSettings s) => new()
    {
        Theme = s.Theme,
        Language = s.Language,
        DateFormatsFromLanguage = s.DateFormatsFromLanguage,
        Use24HourTime = s.Use24HourTime,
        CloseToTray = s.CloseToTray,
        AppIcon = s.AppIcon,
        EditorFontFamily = s.EditorFontFamily,
        EditorMonospace = s.EditorMonospace,
        EditorMonoFontFamily = s.EditorMonoFontFamily,
        EditorLineNumbers = s.EditorLineNumbers,
        EditorColorEmoji = s.EditorColorEmoji,
        EditorFontSize = s.EditorFontSize,
        EditorMaxLineLength = s.EditorMaxLineLength,
        DefaultEditorMode = s.DefaultEditorMode,
        WorkHoursEnabled = s.WorkHours.Enabled,
        WorkFrom = s.WorkHours.From,
        WorkTo = s.WorkHours.To,
        WorkDays = [.. s.WorkHours.Days],
        ClaudeEnabled = s.ClaudeCode.Enabled,
        ClaudeDirectory = s.ClaudeCode.ClaudeDirectory,
        ClaudeExcludedProjects = string.Join(Environment.NewLine, s.ClaudeCode.ExcludedProjects),
        ClaudeRedactSecrets = s.ClaudeCode.RedactSecrets,
        ClaudeImportAnswers = s.ClaudeCode.ImportAnswers,
        ClaudeImportCompactSummaries = s.ClaudeCode.ImportCompactSummaries,
        ClaudeWatchInRealTime = s.ClaudeCode.WatchInRealTime,
        ClaudeIntervalMinutes = s.ClaudeCode.IntervalMinutes,
        ShareEnabled = s.Share.Enabled,
        SharePort = s.Share.Port,
    };

    /// <summary>Index of <paramref name="language"/> in <see cref="Languages"/>; an unknown one counts as the system's.</summary>
    public static int LanguageIndex(string? language) => Math.Max(0, Array.IndexOf(LanguageCodes, language));

    /// <summary>The text widths on offer, plus a value written into settings.json by hand; 0 = the whole window.</summary>
    public static int[] TextWidthChoices(LocalSettings s) =>
        [.. LocalSettings.EditorMaxLineLengthChoices.Append(Math.Max(0, s.EditorMaxLineLength)).Distinct().Order()];

    /// <summary>Writes the edit into <paramref name="s"/>.</summary>
    /// <returns>True when a change only applies after a restart (language, formats, Claude Code sync, sharing).</returns>
    public bool ApplyTo(LocalSettings s)
    {
        var cc = s.ClaudeCode;
        var directory = string.IsNullOrWhiteSpace(ClaudeDirectory) ? null : ClaudeDirectory.Trim();
        var excluded = ClaudeExcludedProjects
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var interval = ClaudeIntervalMinutes is { } minutes && !double.IsNaN(minutes)
            ? Math.Clamp((int)minutes, 1, 1440)
            : cc.IntervalMinutes;

        var share = s.Share;
        var port = SharePort is { } p && !double.IsNaN(p) ? Math.Clamp((int)p, 1024, 65535) : share.Port;
        // The key and the id are made when receiving is first switched on, and only then.
        var newKey = ShareEnabled && (ShareNewKey || share.KeyBytes() is null);

        var restart = !string.Equals(Language, s.Language, StringComparison.Ordinal)
                      || s.DateFormatsFromLanguage != DateFormatsFromLanguage
                      || s.Use24HourTime != Use24HourTime
                      || cc.Enabled != ClaudeEnabled
                      || cc.RedactSecrets != ClaudeRedactSecrets
                      || cc.ImportAnswers != ClaudeImportAnswers
                      || cc.ImportCompactSummaries != ClaudeImportCompactSummaries
                      || cc.WatchInRealTime != ClaudeWatchInRealTime
                      || cc.IntervalMinutes != interval
                      || !string.Equals(cc.ClaudeDirectory, directory, StringComparison.Ordinal)
                      || !cc.ExcludedProjects.SequenceEqual(excluded)
                      || share.Enabled != ShareEnabled
                      || (ShareEnabled && (share.Port != port || newKey));

        s.Theme = Theme;
        s.Language = Language;
        s.DateFormatsFromLanguage = DateFormatsFromLanguage;
        s.Use24HourTime = Use24HourTime;
        s.CloseToTray = CloseToTray;
        s.AppIcon = AppIcon;
        s.EditorFontFamily = string.IsNullOrWhiteSpace(EditorFontFamily) ? s.EditorFontFamily : EditorFontFamily.Trim();
        s.EditorMonospace = EditorMonospace;
        s.EditorMonoFontFamily = string.IsNullOrWhiteSpace(EditorMonoFontFamily) ? s.EditorMonoFontFamily : EditorMonoFontFamily;
        s.EditorLineNumbers = EditorLineNumbers;
        s.EditorColorEmoji = EditorColorEmoji;
        s.EditorFontSize = EditorFontSize is { } size && !double.IsNaN(size)
            ? Math.Clamp(size, LocalSettings.EditorFontSizeMin, LocalSettings.EditorFontSizeMax)
            : s.EditorFontSize;
        s.EditorMaxLineLength = Math.Max(0, EditorMaxLineLength);
        s.DefaultEditorMode = DefaultEditorMode;
        s.WorkHours.Enabled = WorkHoursEnabled;
        // Hours that make no sense (the end not after the start) keep what was there.
        var (from, to) = (Math.Clamp(WorkFrom, 0, 24 * 60), Math.Clamp(WorkTo, 0, 24 * 60));
        if (from < to)
        {
            s.WorkHours.From = from;
            s.WorkHours.To = to;
        }

        s.WorkHours.Days = [.. WorkDays.Where(d => d is >= 0 and <= 6).Distinct().Order()];
        cc.Enabled = ClaudeEnabled;
        cc.ClaudeDirectory = directory;
        cc.ExcludedProjects = excluded;
        cc.RedactSecrets = ClaudeRedactSecrets;
        cc.ImportAnswers = ClaudeImportAnswers;
        cc.ImportCompactSummaries = ClaudeImportCompactSummaries;
        cc.WatchInRealTime = ClaudeWatchInRealTime;
        cc.IntervalMinutes = interval;
        share.Enabled = ShareEnabled;
        share.Port = port;
        if (newKey)
        {
            share.Key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        }

        if (ShareEnabled && string.IsNullOrEmpty(share.DeviceId))
        {
            share.DeviceId = Guid.NewGuid().ToString("N");
        }

        return restart;
    }
}
