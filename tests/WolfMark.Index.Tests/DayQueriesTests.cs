using WolfMark.Index.Queries;

namespace WolfMark.Index.Tests;

/// <summary>What the day page (M9-02) asks the index: the notes of a day, the notes changed on it, the next filled day.</summary>
public sealed class DayQueriesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    [Fact]
    public async Task The_notes_of_a_day_come_in_the_order_they_were_created_and_narrow_by_tag()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# A");
        f.Write("2026/10/15/0927.md", "B");
        f.Write("2026/10/15/Praca_1130.md", "C");
        f.Write("2026/10/14/praca_0800.md", "D");
        await f.Indexer.FullScanAsync(null, Ct);

        var all = await f.History.GetDayAsync(Day(10, 15), Ct);
        Assert.Equal(["2026/10/15/0927.md", "2026/10/15/Praca_1130.md", "2026/10/15/praca_1403.md"], all.Select(n => n.RelativePath));

        var tagged = await f.History.GetDayAsync(Day(10, 15), Ct, "PRACA");
        Assert.Equal(["2026/10/15/Praca_1130.md", "2026/10/15/praca_1403.md"], tagged.Select(n => n.RelativePath));
    }

    [Fact]
    public async Task The_adjacent_day_skips_empty_days_crosses_a_year_and_follows_the_tag()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2025/12/30/doma_0900.md", "A");
        f.Write("2026/01/05/praca_0900.md", "B");
        f.Write("2026/01/09/doma_0900.md", "C");
        f.Write("2026/01/09/doma_1000.md", "C2");
        f.Write("2026/02/01/praca_0900.md", "D");
        await f.Indexer.FullScanAsync(null, Ct);

        Assert.Equal(Day(1, 9), await f.History.GetAdjacentDayAsync(Day(1, 5), forward: true, null, Ct));
        Assert.Equal(Day(12, 30, 2025), await f.History.GetAdjacentDayAsync(Day(1, 5), forward: false, null, Ct));
        Assert.Equal(Day(1, 9), await f.History.GetAdjacentDayAsync(Day(1, 7), forward: true, null, Ct)); // from an empty day
        Assert.Equal(Day(1, 5), await f.History.GetAdjacentDayAsync(Day(1, 7), forward: false, null, Ct));

        Assert.Equal(Day(2, 1), await f.History.GetAdjacentDayAsync(Day(1, 5), forward: true, "praca", Ct));
        Assert.Null(await f.History.GetAdjacentDayAsync(Day(1, 5), forward: false, "praca", Ct));

        Assert.Null(await f.History.GetAdjacentDayAsync(Day(2, 1), forward: true, null, Ct));
        Assert.Null(await f.History.GetAdjacentDayAsync(Day(12, 30, 2025), forward: false, null, Ct));
    }

    [Fact]
    public async Task Notes_of_other_days_changed_within_a_span_are_found_without_the_days_own_and_the_sessions()
    {
        await using var f = await IndexFixture.CreateAsync();
        var from = new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc);
        f.Write("2026/10/10/praca_0900.md", "older, changed on the 15th", from.AddHours(15));
        f.Write("2026/10/11/doma_0900.md", "older, changed on the 15th too", from.AddHours(9));
        f.Write("2026/10/12/praca_0900.md", "older, changed on the 16th", from.AddHours(24));
        f.Write("2026/10/15/praca_1403.md", "the day's own", from.AddHours(16));
        f.Write("2026/10/14/ClaudeCode_1120.md", "---\nsource: claudecode\n---\n# p", from.AddHours(10));
        await f.Indexer.FullScanAsync(null, Ct);

        var changed = await f.History.GetChangedOnDayAsync(Day(10, 15), from.Ticks, from.AddDays(1).Ticks, null, 10, Ct);
        Assert.Equal(["2026/10/10/praca_0900.md", "2026/10/11/doma_0900.md"], changed.Select(n => n.RelativePath));

        var tagged = await f.History.GetChangedOnDayAsync(Day(10, 15), from.Ticks, from.AddDays(1).Ticks, "doma", 10, Ct);
        Assert.Equal(["2026/10/11/doma_0900.md"], tagged.Select(n => n.RelativePath));

        var one = await f.History.GetChangedOnDayAsync(Day(10, 15), from.Ticks, from.AddDays(1).Ticks, null, 1, Ct);
        Assert.Equal(["2026/10/10/praca_0900.md"], one.Select(n => n.RelativePath));
    }

    [Fact]
    public async Task Older_notes_of_a_tag_come_newest_first_and_stop_before_the_given_time()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/14/praca_0800.md", "A");
        f.Write("2026/10/15/Praca_1130.md", "B");
        f.Write("2026/10/15/praca_1403.md", "C");
        f.Write("2026/10/15/doma_1200.md", "other tag");
        f.Write("2026/10/15/1300.md", "no tag");
        f.Write("2026/10/16/praca_0900.md", "later");
        await f.Indexer.FullScanAsync(null, Ct);

        var older = await f.History.GetOlderByTagAsync("PRACA", new DateTime(2026, 10, 15, 14, 3, 0), 10, Ct);
        Assert.Equal(["2026/10/15/Praca_1130.md", "2026/10/14/praca_0800.md"], older.Select(n => n.RelativePath));

        var one = await f.History.GetOlderByTagAsync("praca", new DateTime(2026, 10, 17, 0, 0, 0), 1, Ct);
        Assert.Equal(["2026/10/16/praca_0900.md"], one.Select(n => n.RelativePath));
        Assert.Empty(await f.History.GetOlderByTagAsync("nikde", new DateTime(2026, 10, 17, 0, 0, 0), 10, Ct));
    }
}
