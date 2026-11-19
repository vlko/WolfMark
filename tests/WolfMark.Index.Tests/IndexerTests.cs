using System.Diagnostics;
using WolfMark.Core.Events;
using WolfMark.Core.Notes;
using WolfMark.Index.Database;
using WolfMark.Index.Indexing;
using WolfMark.Index.Queries;

namespace WolfMark.Index.Tests;

public sealed class IndexerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Second_scan_reindexes_nothing_and_one_change_reindexes_one()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# A");
        f.Write("2026/10/15/0927.md", "B");
        f.Write("2026/10/14/ClaudeCode_1120.md", "C");

        await f.Indexer.FullScanAsync(null, Ct);
        Assert.Equal(3, f.Indexer.IndexedCount);

        await f.Indexer.FullScanAsync(null, Ct);
        Assert.Equal(3, f.Indexer.IndexedCount);

        f.Write("2026/10/15/0927.md", "B changed", DateTime.UtcNow.AddMinutes(1));
        await f.Indexer.FullScanAsync(null, Ct);
        Assert.Equal(4, f.Indexer.IndexedCount);
    }

    [Fact]
    public async Task Reopening_drops_text_tags_of_an_older_index()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# A #39");
        await f.Indexer.FullScanAsync(null, Ct);
        // As indexed before ADR 0010: the #tag of the text next to the file-name tag.
        await f.Db.WriteAsync(c => c.Execute("INSERT INTO note_tags (note_id, tag, tag_key) SELECT id, '39', '39' FROM notes;"), Ct);

        await f.ReopenAsync();

        Assert.False(f.Db.WasRebuilt);
        Assert.Equal(["praca"], (await f.History.GetAllTagsAsync(Ct)).Select(t => t.Tag));
    }

    [Fact]
    public async Task A_note_knows_which_notes_link_to_it()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# Plan");
        f.Write("2026/10/16/praca_0900.md", "# By path\n\nSee [[2026/10/15/praca_1403]].");
        f.Write("2026/10/17/doma_1000.md", "# By name\n\nAs in [[Praca_1403|the plan]].");
        f.Write("2026/10/18/doma_1100.md", "# Elsewhere\n\n[[2026/10/15/praca_1404]] is another note.");
        await f.Indexer.FullScanAsync(null, Ct);
        Assert.True(WolfMark.Core.Notes.NotePath.TryParse("2026/10/15/praca_1403.md", out var plan));

        var links = await f.History.GetBacklinksAsync(plan, Ct);

        Assert.Equal(["2026/10/17/doma_1000.md", "2026/10/16/praca_0900.md"], links.Select(n => n.RelativePath));

        // The link is removed from the text: the backlink goes with the next indexing.
        f.Write("2026/10/16/praca_0900.md", "# By path\n\nNo link any more.");
        await f.Indexer.FullScanAsync(null, Ct);
        Assert.Equal(["2026/10/17/doma_1000.md"], (await f.History.GetBacklinksAsync(plan, Ct)).Select(n => n.RelativePath));
    }

    [Fact]
    public async Task A_note_is_found_by_its_file_name_alone_the_newest_first()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "old");
        f.Write("2026/10/20/praca_1403.md", "new");
        f.Write("2026/10/21/xpraca_1403.md", "another name");
        await f.Indexer.FullScanAsync(null, Ct);

        Assert.Equal("2026/10/20/praca_1403.md", await f.History.FindByFileNameAsync("praca_1403", Ct));
        Assert.Equal("2026/10/20/praca_1403.md", await f.History.FindByFileNameAsync("PRACA_1403", Ct));
        Assert.Null(await f.History.FindByFileNameAsync("praca_14%", Ct)); // no wildcards
        Assert.Null(await f.History.FindByFileNameAsync("nothing", Ct));
    }

    [Fact]
    public async Task Reopening_database_does_not_reindex()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# A");
        await f.Indexer.FullScanAsync(null, Ct);

        await f.ReopenAsync();
        Assert.False(f.Db.WasRebuilt);
        await f.Indexer.FullScanAsync(null, Ct);
        Assert.Equal(0, f.Indexer.IndexedCount);
    }

    [Fact]
    public async Task Extracts_metadata_and_takes_the_tag_from_the_file_name_only()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# Hotfix pre export\nDetail #finstat\n- [ ] a\n- [x] b");
        await f.Indexer.FullScanAsync(null, Ct);

        var note = await f.History.GetAsync("2026/10/15/praca_1403.md", Ct);
        Assert.NotNull(note);
        Assert.Equal("Hotfix pre export", note.Title);
        Assert.Equal("praca", note.PrimaryTag);
        Assert.Equal(new DateTime(2026, 10, 15, 14, 3, 0), note.CreatedAt);
        Assert.Equal(1, note.OpenTasks);
        Assert.Equal(1, note.DoneTasks);

        // #finstat in the text is not a tag (ADR 0010).
        var tags = await f.History.GetAllTagsAsync(Ct);
        Assert.Equal(["praca"], tags.Select(t => t.Tag));

        var byInlineTag = await f.History.GetPageAsync(new HistoryQuery(Tag: "FINSTAT"), Ct);
        Assert.Empty(byInlineTag.Items);
    }

    [Fact]
    public async Task Calendar_days_aggregate_tags()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_0900.md", "a");
        f.Write("2026/10/15/praca_1000.md", "- [ ] t");
        f.Write("2026/10/15/rodina_1100.md", "c");
        f.Write("2026/10/15/1200.md", "d");
        f.Write("2026/10/16/praca_0900.md", "e");
        await f.Indexer.FullScanAsync(null, Ct);

        var week = await f.Calendar.GetWeekAsync(new DateOnly(2026, 10, 15), Ct);
        var day = week[new DateOnly(2026, 10, 15)];
        Assert.Equal(4, day.NoteCount);
        Assert.Equal(("praca", 2), (day.Tags[0].Tag, day.Tags[0].Count));
        Assert.Equal("praca", day.DominantTag);
        Assert.Equal(1, day.OpenTasks);
        Assert.Contains(day.Tags, t => t is { Tag: "", Count: 1 });
        Assert.Equal(2, week.Count);

        var topics = await f.Calendar.GetWeekTopicsAsync(new DateOnly(2026, 10, 12), Ct);
        Assert.Equal([("praca", 3), ("rodina", 1), ("", 1)], topics.Select(t => (t.Name, t.Count)));
        Assert.Null(topics[2].Tag);
    }

    [Fact]
    public async Task Week_topics_count_claude_notes_per_project()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/13/ClaudeCode_0900.md", "# WolfMark\n\nx");
        f.Write("2026/10/14/ClaudeCode_0900.md", "# WolfMark\n\ny");
        f.Write("2026/10/14/ClaudeCode_1000.md", "# finstat-api\n\nz");
        f.Write("2026/10/15/praca_0900.md", "a");
        await f.Indexer.FullScanAsync(null, Ct);

        var topics = await f.Calendar.GetWeekTopicsAsync(new DateOnly(2026, 10, 15), Ct);
        Assert.Equal([("WolfMark", 2), ("finstat-api", 1), ("praca", 1)], topics.Select(t => (t.Name, t.Count)));
        Assert.All(topics.Take(2), t => Assert.Equal("ClaudeCode", t.Tag, ignoreCase: true));
    }

    [Fact]
    public async Task Events_update_index_and_calendar_within_a_second()
    {
        await using var f = await IndexFixture.CreateAsync();
        await f.Indexer.FullScanAsync(null, Ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var changed = new TaskCompletionSource<IndexChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Indexer.Changed += (_, e) => changed.TrySetResult(e);
        var loop = f.Indexer.RunAsync(f.Hub.Subscribe(), cts.Token);

        var sw = Stopwatch.StartNew();
        var path = await f.Engine.CreateAsync(new DateTime(2026, 10, 15, 8, 0, 0), "praca", "# Nová", Ct);
        var args = await changed.Task.WaitAsync(TimeSpan.FromSeconds(1), Ct);
        sw.Stop();

        Assert.Contains(new DateOnly(2026, 10, 15), args.Days);
        var days = await f.Calendar.GetDaysAsync(new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 15), Ct);
        Assert.Equal(1, days[new DateOnly(2026, 10, 15)].NoteCount);

        // Rename (tag change) moves the note; delete removes it.
        var renamed = await f.Engine.ChangeTagAsync(path, "rodina", Ct);
        await f.Engine.DeleteAsync(renamed, Ct);
        await WaitUntilAsync(async () => (await f.Calendar.GetDaysAsync(new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 15), Ct)).Count == 0);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
    }

    [Fact]
    public async Task Manually_added_file_appears_after_month_resync()
    {
        await using var f = await IndexFixture.CreateAsync();
        await f.Indexer.FullScanAsync(null, Ct);
        f.Write("2026/10/03/0800.md", "added while app was closed");
        await f.Indexer.ScanMonthAsync(2026, 10, Ct);
        var month = await f.Calendar.GetMonthAsync(2026, 10, Ct);
        Assert.True(month.ContainsKey(new DateOnly(2026, 10, 3)));
    }

    [Fact]
    public async Task A_scan_corrects_the_online_only_flag_of_an_unchanged_file()
    {
        // OneDrive downloads a file without touching its time or size: the index still says "online only".
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/03/praca_0800.md", "# Stiahnutá");
        f.Write("2026/10/04/praca_0900.md", "# Iná");
        await f.Indexer.FullScanAsync(null, Ct);
        await f.Db.WriteAsync(
            c =>
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE notes SET is_placeholder = 1 WHERE rel_path = '2026/10/03/praca_0800.md';";
                return cmd.ExecuteNonQuery();
            },
            Ct);
        Assert.Equal(1, (await f.History.GetStatsAsync(Ct)).OnlineOnly);
        var changed = new List<IndexChangedEventArgs>();
        f.Indexer.Changed += (_, e) => changed.Add(e);

        await f.Indexer.ScanMonthAsync(2026, 10, Ct);

        var stats = await f.History.GetStatsAsync(Ct);
        Assert.Equal(new IndexStats(2, 0, 0, stats.LastFullScan), stats);
        Assert.NotNull(stats.LastFullScan);
        Assert.Equal([new DateOnly(2026, 10, 3)], Assert.Single(changed).Days);
        var note = Assert.Single((await f.History.GetPageAsync(new HistoryQuery(Day: new DateOnly(2026, 10, 3)), Ct)).Items);
        Assert.Equal("Stiahnutá", note.Title); // the text the index had is kept
        Assert.False(note.IsPlaceholder);
    }

    [Fact]
    public async Task History_pages_with_keyset_cursor()
    {
        await using var f = await IndexFixture.CreateAsync();
        for (var i = 0; i < 25; i++)
        {
            f.Write($"2026/10/{1 + (i / 10):D2}/{i % 10:D2}{i:D2}.md", $"note {i}");
        }

        await f.Indexer.FullScanAsync(null, Ct);
        var all = new List<NoteSummary>();
        HistoryCursor? cursor = null;
        do
        {
            var page = await f.History.GetPageAsync(new HistoryQuery(After: cursor, Limit: 10), Ct);
            all.AddRange(page.Items);
            cursor = page.Next;
        }
        while (cursor is not null);

        Assert.Equal(25, all.Count);
        Assert.Equal(all.OrderByDescending(n => n.ModifiedUtcTicks).ThenByDescending(n => n.Id).Select(n => n.Id), all.Select(n => n.Id));
        Assert.Equal(25, all.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public async Task History_is_ordered_by_last_modification()
    {
        await using var f = await IndexFixture.CreateAsync();
        var now = DateTime.UtcNow;
        f.Write("2026/10/01/0800.md", "old note", now.AddDays(-14));
        f.Write("2026/10/15/0900.md", "new note", now.AddDays(-1));
        f.Write("2026/10/10/1000.md", "middle note", now.AddDays(-5));
        await f.Indexer.FullScanAsync(null, Ct);

        var before = await f.History.GetPageAsync(new HistoryQuery(), Ct);
        Assert.Equal(["2026/10/15/0900.md", "2026/10/10/1000.md", "2026/10/01/0800.md"], before.Items.Select(n => n.RelativePath));

        // Editing the oldest note moves it to the top; created time stays.
        f.Write("2026/10/01/0800.md", "old note, edited today", now);
        await f.Indexer.FullScanAsync(null, Ct);
        var after = await f.History.GetPageAsync(new HistoryQuery(), Ct);
        Assert.Equal("2026/10/01/0800.md", after.Items[0].RelativePath);
        Assert.Equal(new DateTime(2026, 10, 1, 8, 0, 0), after.Items[0].CreatedAt);
        Assert.Equal(now.ToLocalTime(), after.Items[0].ModifiedAt, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Conflict_copies_are_flagged()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "mine");
        f.Write("2026/10/15/praca_1403-LAPTOP.md", "theirs");
        await f.Indexer.FullScanAsync(null, Ct);
        var conflict = Assert.Single(await f.History.GetConflictsAsync(Ct));
        Assert.Equal("2026/10/15/praca_1403-LAPTOP.md", conflict.RelativePath);
    }

    [Fact]
    public async Task Non_standard_file_uses_file_time()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/nakup.md", "mlieko");
        await f.Indexer.FullScanAsync(null, Ct);
        var note = await f.History.GetAsync("2026/10/15/nakup.md", Ct);
        Assert.False(note!.IsStandard);
        Assert.Equal(new DateOnly(2026, 10, 15), note.Day);
    }

    [Fact]
    public async Task Parallel_writes_are_serialized()
    {
        await using var f = await IndexFixture.CreateAsync();
        var tasks = Enumerable.Range(0, 200).Select(i =>
            Task.Run(() => f.Indexer.ApplyAsync([WriteNote(f, i)], [], Ct), Ct));
        await Task.WhenAll(tasks);
        var page = await f.History.GetPageAsync(new HistoryQuery(Limit: 500), Ct);
        Assert.Equal(200, page.Items.Count);

        static string WriteNote(IndexFixture f, int i)
        {
            var rel = $"2026/09/{1 + (i % 28):D2}/{i % 24:D2}{i % 60:D2}{i / 60:D2}.md";
            f.Write(rel, $"n{i}");
            return NotePath.Parse(rel).RelativePath;
        }
    }

    [Fact]
    public async Task Full_reindex_of_10000_notes_is_fast()
    {
        await using var f = await IndexFixture.CreateAsync();
        for (var d = 0; d < 100; d++)
        {
            var day = new DateOnly(2025, 1, 1).AddDays(d);
            for (var i = 0; i < 100; i++)
            {
                f.Write($"{NotePath.FormatDirectory(day)}/tag{i % 7}_{i / 60:D2}{i % 60:D2}.md", $"# Poznámka {d}-{i}\nText o projekte číslo {i} a deploymente.");
            }
        }

        var sw = Stopwatch.StartNew();
        await f.Indexer.FullScanAsync(null, Ct);
        sw.Stop();
        // Guard against pathological regressions only (~2 s locally): a single full scan of 10 000 files cannot
        // take a best-of-N, and on the shared Windows runner (4 cores, Defender scanning every read) it
        // intermittently exceeded 10 s. The acceptance criterion of M2-03 is the FTS query below.
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"Reindex took {sw.Elapsed}");

        var search = new SearchService(f.Db);
        await search.SearchAsync("poznamka", 20, Ct); // warm-up
        // Best of five (shared CI runners stall single runs).
        var best = long.MaxValue;
        IReadOnlyList<SearchHit> hits = [];
        for (var run = 0; run < 5; run++)
        {
            var sw2 = Stopwatch.StartNew();
            hits = await search.SearchAsync("poznamka deploymente", 20, Ct);
            sw2.Stop();
            best = Math.Min(best, sw2.ElapsedMilliseconds);
        }

        Assert.Equal(20, hits.Count);
        Assert.True(best < 50, $"FTS took {best} ms");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var sw = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), "condition not met in time");
            await Task.Delay(20, Ct);
        }
    }

    /// <summary>M9-01: "Open tasks" lists the tasks themselves, the newest note first, narrowed by tag and day.</summary>
    [Fact]
    public async Task Open_tasks_are_listed_per_note_and_follow_the_file()
    {
        await using var f = await IndexFixture.CreateAsync();
        f.Write("2026/10/15/praca_1403.md", "# Staršia\n- [ ] prvá\n- [x] hotová\n- [ ] druhá");
        f.Write("2026/10/16/rodina_0900.md", "# Novšia\n- [ ] kúpiť chlieb");
        f.Write("2026/10/16/praca_1000.md", "# Bez úloh");
        await f.Indexer.FullScanAsync(null, Ct);

        var all = await f.History.GetOpenTasksAsync(null, null, 100, Ct);
        Assert.Equal(["2026/10/16/rodina_0900.md", "2026/10/15/praca_1403.md"], all.Select(n => n.Note.RelativePath));
        Assert.Equal([new OpenTask(1, "prvá"), new OpenTask(3, "druhá")], all[1].Tasks);
        Assert.Equal(3, await f.History.CountOpenTasksAsync(Ct));

        Assert.Equal("2026/10/15/praca_1403.md", Assert.Single(await f.History.GetOpenTasksAsync("praca", null, 100, Ct)).Note.RelativePath);
        Assert.Equal("2026/10/16/rodina_0900.md", Assert.Single(await f.History.GetOpenTasksAsync(null, new DateOnly(2026, 10, 16), 100, Ct)).Note.RelativePath);

        f.Write("2026/10/15/praca_1403.md", "# Staršia\n- [x] prvá\n- [x] hotová\n- [x] druhá", DateTime.UtcNow.AddMinutes(1));
        await f.Indexer.FullScanAsync(null, Ct);

        Assert.Single(await f.History.GetOpenTasksAsync(null, null, 100, Ct));
        Assert.Equal(1, await f.History.CountOpenTasksAsync(Ct));
    }
}
