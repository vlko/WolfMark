using WolfMark.Core.Calendar;
using WolfMark.Core.Settings;

namespace WolfMark.Core.Tests;

public sealed class WorkHoursTests
{
    [Fact]
    public void A_working_day_is_off_before_the_start_and_after_the_end()
    {
        var spans = WorkHours.OffSpans(new WorkHoursSettings(), DayOfWeek.Wednesday);
        Assert.Equal([(0, 480), (1020, 1440)], spans);
    }

    [Fact]
    public void A_day_that_is_no_working_day_is_off_whole()
    {
        Assert.Equal([(0, 1440)], WorkHours.OffSpans(new WorkHoursSettings(), DayOfWeek.Saturday));
        Assert.Equal([(0, 1440)], WorkHours.OffSpans(new WorkHoursSettings(), DayOfWeek.Sunday));
        Assert.Equal([(0, 480), (1020, 1440)], WorkHours.OffSpans(new WorkHoursSettings { Days = [0, 6] }, DayOfWeek.Sunday));
    }

    [Fact]
    public void Switched_off_nothing_is_off()
    {
        Assert.Empty(WorkHours.OffSpans(new WorkHoursSettings { Enabled = false }, DayOfWeek.Saturday));
    }

    [Theory]
    [InlineData(600, 600)]
    [InlineData(1020, 480)]
    [InlineData(-50, -10)]
    public void Hours_that_make_no_sense_shade_nothing(int from, int to)
    {
        Assert.Empty(WorkHours.OffSpans(new WorkHoursSettings { From = from, To = to }, DayOfWeek.Monday));
    }

    [Fact]
    public void Work_around_the_clock_leaves_nothing_off_and_the_edges_are_clamped()
    {
        Assert.Empty(WorkHours.OffSpans(new WorkHoursSettings { From = 0, To = 1440 }, DayOfWeek.Monday));
        Assert.Equal([(0, 360)], WorkHours.OffSpans(new WorkHoursSettings { From = 360, To = 5000 }, DayOfWeek.Monday));
        Assert.Equal([(600, 1440)], WorkHours.OffSpans(new WorkHoursSettings { From = -5, To = 600 }, DayOfWeek.Monday));
    }

    [Fact]
    public void The_settings_survive_the_settings_file()
    {
        var settings = new LocalSettings { WorkHours = new WorkHoursSettings { Enabled = false, From = 420, To = 930, Days = [1, 3, 6] } };
        var json = System.Text.Json.JsonSerializer.Serialize(settings, WolfMarkJsonContext.Default.LocalSettings);
        var back = System.Text.Json.JsonSerializer.Deserialize(json, WolfMarkJsonContext.Default.LocalSettings)!;

        Assert.Equal((false, 420, 930), (back.WorkHours.Enabled, back.WorkHours.From, back.WorkHours.To));
        Assert.Equal([1, 3, 6], back.WorkHours.Days);

        // A settings file of an older version: the defaults.
        var old = System.Text.Json.JsonSerializer.Deserialize("{}", WolfMarkJsonContext.Default.LocalSettings)!;
        Assert.Equal((true, 480, 1020), (old.WorkHours.Enabled, old.WorkHours.From, old.WorkHours.To));
        Assert.Equal([1, 2, 3, 4, 5], old.WorkHours.Days);
    }
}
