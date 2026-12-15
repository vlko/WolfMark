using WolfMark.Core.Settings;

namespace WolfMark.Core.Calendar;

/// <summary>What of a day lies outside the working hours (<see cref="WorkHoursSettings"/>).</summary>
public static class WorkHours
{
    private const int DayMinutes = 24 * 60;

    /// <summary>
    /// The stretches of a day outside the working hours, in minutes of the day: the whole day when it is no working
    /// day; before the start and after the end otherwise. None when the setting is off – or makes no sense (the end
    /// not after the start, as a settings file edited by hand may say): nothing is shaded then, rather than all.
    /// </summary>
    public static IReadOnlyList<(int From, int To)> OffSpans(WorkHoursSettings settings, DayOfWeek day)
    {
        var from = Math.Clamp(settings.From, 0, DayMinutes);
        var to = Math.Clamp(settings.To, 0, DayMinutes);
        if (!settings.Enabled || from >= to)
        {
            return [];
        }

        if (!settings.Days.Contains((int)day))
        {
            return [(0, DayMinutes)];
        }

        var spans = new List<(int, int)>(2);
        if (from > 0)
        {
            spans.Add((0, from));
        }

        if (to < DayMinutes)
        {
            spans.Add((to, DayMinutes));
        }

        return spans;
    }
}
