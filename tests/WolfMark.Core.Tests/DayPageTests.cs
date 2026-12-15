using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

public sealed class DayPageTests
{
    private const string Head = "---\nsource: claudecode\n---\n";

    private static DayNote Note(string path, string time, string? tag, string text) =>
        new(path, Minutes(time), tag, "title of " + path, false, text);

    private static DayNote Session(string path, string project, string body) =>
        new(path, 0, "ClaudeCode", project, true, Head + "# " + project + "\n\n> Claude Code · /src/" + project + "\n" + body);

    private static int Minutes(string time) => (int.Parse(time[..2]) * 60) + int.Parse(time[3..]);

    private static string Turn(string from, string to, string duration, string prompt, string rest = "") =>
        $"\n### {from}\n\n{prompt}\n\n> {from} – {to} · {duration}{rest}\n";

    private static string Lanes(DaySection s) => string.Concat(s.Lanes.Select(l => l switch
    {
        DayLane.Start => 'S',
        DayLane.Run => '|',
        DayLane.End => 'E',
        DayLane.Open => 'O',
        DayLane.Interrupted => 'X',
        _ => '.',
    }));

    private static string[] Shape(DayPage page) =>
        [.. page.Sections.Select(s => $"{s.TimeText} {s.Kind} {Lanes(s)} {page.Text.Split('\n')[s.FirstLine]}")];

    [Fact]
    public void An_empty_day_is_an_empty_page()
    {
        var page = DayPage.Compose([]);
        Assert.True(page.IsEmpty);
        Assert.Equal(string.Empty, page.Text);
        Assert.Null(page.Resolve(0));
    }

    [Fact]
    public void Notes_stand_whole_in_the_order_of_their_time_without_front_matter()
    {
        var page = DayPage.Compose(
        [
            Note("b.md", "14:03", "praca", "---\ntags: [x]\n---\n\n# Hotfix\n\ntext\n\n"),
            Note("a.md", "09:27", null, "Nápady\n- jeden"),
        ]);

        Assert.Equal("no tag\nNápady\n- jeden\n\npraca\n# Hotfix\n\ntext", page.Text);
        Assert.Equal(2, page.NoteCount);
        Assert.Equal(0, page.LaneCount);
        Assert.Equal(["09:27 Note  no tag", "14:03 Note  praca"], Shape(page));
        Assert.Equal(0, page.Sections[0].FirstLine);
        Assert.Equal(4, page.Sections[0].LineCount); // header, two lines, the empty line before the next event
        Assert.Equal(4, page.Sections[1].FirstLine);
    }

    [Fact]
    public void A_line_leads_back_to_its_note_and_line()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:27", null, "Nápady\n- jeden"),
            Note("b.md", "14:03", "praca", "---\ntags: [x]\n---\n\n# Hotfix\n\ntext\n"),
        ]);

        Assert.Equal(("a.md", 0), page.Resolve(0)); // the header
        Assert.Equal(("a.md", 1), page.Resolve(2));
        Assert.Equal(("a.md", 0), page.Resolve(3)); // the empty line under it
        Assert.Equal(("b.md", 4), page.Resolve(4)); // the header leads to the first line of the text
        Assert.Equal(("b.md", 6), page.Resolve(7));
        Assert.Null(page.Resolve(8));
        Assert.Same(page.Sections[1], page.HeaderAt(4));
        Assert.Null(page.HeaderAt(5));
    }

    [Fact]
    public void A_turn_is_two_events_and_what_happened_meanwhile_stands_between_them()
    {
        var page = DayPage.Compose(
        [
            Note("praca.md", "11:45", "praca", "Hotfix"),
            Session("wm.md", "WolfMark", Turn("11:20", "11:58", "38 min", "Zrefaktoruj indexer.", " · súbory 2\n> - súbory: `a.cs`, `b.cs`\n>\n> Hotovo.")),
            Session("api.md", "billing-api", Turn("11:41", "11:49", "8 min", "Prečo padá import?")),
        ]);

        Assert.Equal(
        [
            "11:20 TurnStart S. ClaudeCode · WolfMark",
            "11:41 TurnStart |S ClaudeCode · billing-api",
            "11:45 Note || praca",
            "11:49 TurnEnd |E billing-api · finished · 8 min",
            "11:58 TurnEnd E. WolfMark · finished · 38 min",
        ], Shape(page));
        Assert.Equal(2, page.LaneCount);
        Assert.Equal(1, page.NoteCount);
        Assert.Equal(2, page.TurnCount);
        Assert.Equal(46 * 60, page.WorkedSeconds);
        Assert.All(page.Sections, s => Assert.False(s.Joined));

        // The end keeps the counts, the names and the answer – not the times its header already says.
        var end = page.Sections[4];
        Assert.Equal(
            "WolfMark · finished · 38 min\n> súbory 2\n> - súbory: `a.cs`, `b.cs`\n>\n> Hotovo.",
            string.Join('\n', page.Text.Split('\n').Skip(end.FirstLine).Take(end.LineCount)));
        Assert.Equal("wm.md", page.Resolve(end.FirstLine)!.Value.Path);
        Assert.Equal(page.Resolve(end.FirstLine)!.Value.Line + 1, page.Resolve(end.FirstLine + 2)!.Value.Line);

        // The prompt's header leads to its heading in the session note.
        var start = page.Sections[0];
        Assert.Equal(("wm.md", 7), page.Resolve(start.FirstLine));
        Assert.Equal(("wm.md", 9), page.Resolve(start.FirstLine + 1));
    }

    [Fact]
    public void An_end_right_under_its_prompt_is_joined_to_it_and_the_lane_is_free_again()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark",
                Turn("10:00", "10:05", "5 min", "Prvý.") + Turn("10:10", "10:10", "12 s", "Druhý.", "\n>\n> Odpoveď.")),
        ]);

        Assert.Equal(
        [
            "10:00 TurnStart S ClaudeCode · WolfMark",
            "10:05 TurnEnd E WolfMark · finished · 5 min",
            "10:10 TurnStart S ClaudeCode · WolfMark",
            "10:10 TurnEnd E WolfMark · finished · 12 s",
        ], Shape(page));
        Assert.Equal([false, true, false, true], page.Sections.Select(s => s.Joined));
        Assert.Equal(1, page.LaneCount);

        // No counts: the answer follows the header without the empty quote line.
        var end = page.Sections[3];
        Assert.Equal("> Odpoveď.", page.Text.Split('\n')[end.FirstLine + 1]);
    }

    [Fact]
    public void Quick_turns_of_one_minute_stand_one_after_another_not_side_by_side()
    {
        // Three turns of a session within 10:05, the first begun a minute before: in minutes they all "end at 10:05".
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark",
                Turn("10:04", "10:05", "40 s", "Prvý.") + Turn("10:05", "10:05", "8 s", "Druhý.") + Turn("10:05", "10:05", "5 s", "Tretí.") + Turn("10:05", "10:07", "2 min", "Štvrtý.")),
            Note("n.md", "10:05", "praca", "Poznámka"),
        ]);

        Assert.Equal(
        [
            "10:04 TurnStart S ClaudeCode · WolfMark",
            "10:05 TurnEnd E WolfMark · finished · 40 s",   // what began earlier ends first
            "10:05 Note . praca",
            "10:05 TurnStart S ClaudeCode · WolfMark",
            "10:05 TurnEnd E WolfMark · finished · 8 s",    // its own end right under it …
            "10:05 TurnStart S ClaudeCode · WolfMark",      // … before the next prompt of the same minute
            "10:05 TurnEnd E WolfMark · finished · 5 s",
            "10:05 TurnStart S ClaudeCode · WolfMark",
            "10:07 TurnEnd E WolfMark · finished · 2 min",
        ], Shape(page));
        Assert.Equal(1, page.LaneCount); // one session: one lane, however quick its turns
        Assert.Equal(1, DayStrip.From(page, null).TurnRows);
    }

    [Fact]
    public void A_prompt_that_is_in_two_session_notes_is_shown_once_from_the_one_that_knows_most()
    {
        // Claude Code carried the session on in a new transcript: the newer note has the whole history of the older
        // one, which stops in the middle of the last turn.
        var older = Session("ClaudeCode_2023.md", "WolfMark",
            Turn("20:57", "21:04", "7 min", "Prvý.") + "\n### 21:05\n\nDruhý.\n\n> 21:05 – … · nedokončené\n");
        var newer = Session("ClaudeCode_202315.md", "WolfMark",
            Turn("20:57", "21:04", "7 min", "Prvý.") + Turn("21:05", "21:09", "4 min", "Druhý.") + Turn("21:20", "21:21", "30 s", "Tretí."));
        var other = Session("deck.md", "WolfDeck", Turn("21:05", "21:06", "10 s", "Druhý."));

        var page = DayPage.Compose([older, newer, other]);

        Assert.Equal(
        [
            "20:57 TurnStart S. ClaudeCode · WolfMark",
            "21:04 TurnEnd E. WolfMark · finished · 7 min",
            "21:05 TurnStart S. ClaudeCode · WolfMark",
            "21:05 TurnStart |S ClaudeCode · WolfDeck", // the same words in another project are another prompt
            "21:06 TurnEnd |E WolfDeck · finished · 10 s",
            "21:09 TurnEnd E. WolfMark · finished · 4 min",
            "21:20 TurnStart S. ClaudeCode · WolfMark",
            "21:21 TurnEnd E. WolfMark · finished · 30 s",
        ], Shape(page));
        Assert.Equal(4, page.TurnCount);
        Assert.Equal((7 * 60) + (4 * 60) + 10 + 30, page.WorkedSeconds);

        // The first of two equal copies is the one shown; of an open and a finished one, the finished.
        Assert.Equal("ClaudeCode_2023.md", page.Sections[0].Path);
        Assert.Equal("ClaudeCode_202315.md", page.Sections[2].Path);
        Assert.Equal(1, DayStrip.From(page, null).Bands.Count(b => b.Start == Minutes("20:57")));
    }

    [Fact]
    public void An_open_turn_has_no_end_and_holds_no_lane()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark", "\n### 14:10\n\nPridaj test.\n\n> 14:10 – … · nedokončené\n"),
            Note("n.md", "14:30", "praca", "Medzitým"),
        ]);

        Assert.Equal(["14:10 TurnStart O ClaudeCode · WolfMark · nedokončené", "14:30 Note . praca"], Shape(page));
        Assert.Equal(0, page.WorkedSeconds);
    }

    [Fact]
    public void An_interrupted_turn_is_its_prompt_alone_and_a_turn_over_midnight_ends_last()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark",
                Turn("09:00", "09:11", "11 min · prerušené · príkazy 2", "Prvý.", "\n> - príkazy: Run tests · Build") + Turn("23:50", "00:20", "30 min", "Dlhá úloha.")),
            Note("n.md", "23:55", null, "Neskoro"),
        ]);

        Assert.Equal(
        [
            "09:00 TurnStart X ClaudeCode · WolfMark · prerušené · 11 min", // no end of its own, no lane: a mark alone
            "23:50 TurnStart S ClaudeCode · WolfMark",
            "23:55 Note | no tag",
            "00:20 TurnEnd E WolfMark · finished · 30 min",
        ], Shape(page));

        // What it did before it was stopped stands under its prompt; the time it took still counts.
        var stopped = page.Sections[0];
        Assert.Equal(
            "ClaudeCode · WolfMark · prerušené · 11 min\nPrvý.\n\n> príkazy 2\n> - príkazy: Run tests · Build\n",
            string.Join('\n', page.Lines.Skip(stopped.FirstLine).Take(stopped.LineCount)));
        Assert.Equal((-1, Minutes("09:11")), (stopped.Partner, stopped.Until));
        Assert.Equal(41 * 60, page.WorkedSeconds);

        // On the strip it runs to where it was stopped, marked as interrupted.
        var band = DayStrip.From(page, null).Bands.First(b => b.Kind == DayBandKind.Turn);
        Assert.Equal((Minutes("09:00"), Minutes("09:11"), true, false), (band.Start, band.End, band.Interrupted, band.Open));
    }

    [Fact]
    public void A_prompt_without_a_turn_has_no_lane_and_keeps_what_follows_it()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark", "\n### 08:00\n\n/compact\n\n> kontext zhrnutý (ručne)\n>\n> Zhrnutie.\n"),
        ]);

        Assert.Equal(["08:00 TurnStart  ClaudeCode · WolfMark"], Shape(page));
        Assert.Equal("ClaudeCode · WolfMark\n/compact\n\n> kontext zhrnutý (ručne)\n>\n> Zhrnutie.", page.Text);
    }

    [Fact]
    public void More_sessions_than_lanes_run_without_one()
    {
        var notes = Enumerable.Range(0, DayPage.MaxLanes + 1)
            .Select(i => Session($"s{i}.md", $"p{i}", Turn($"10:0{i}", "11:00", "1 h", "Prompt.")))
            .ToList();

        var page = DayPage.Compose(notes);

        Assert.Equal(DayPage.MaxLanes, page.LaneCount);
        Assert.Equal("||||", Lanes(page.Sections[DayPage.MaxLanes])); // the fifth prompt: four run, none is its own
        Assert.Equal(DayPage.MaxLanes, page.Sections.Count(s => s.Lanes.Contains(DayLane.End)));
    }

    [Fact]
    public void A_note_changed_later_that_day_has_a_second_event_where_it_was_changed()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:00", "praca", "# Plán\n\ntext") with { Modified = Minutes("15:30") },
            Note("b.md", "11:00", null, "Krátka") with { Modified = Minutes("11:0" + (DayPage.MinEditGap - 1)) }, // still being written
            Session("wm.md", "WolfMark", Turn("15:00", "16:00", "1 h", "Prompt.")) with { Modified = Minutes("16:00") },
            new DayNote("old.md", Minutes("08:00"), "praca", "Včerajšia", false, "Včerajšia\n\ndlhý text", Minutes("15:45"), CreatedToday: false),
        ]);

        Assert.Equal(
        [
            "09:00 Note . praca",
            "11:00 Note . no tag",
            "15:00 TurnStart S ClaudeCode · WolfMark",
            "15:30 NoteEdit | praca · edited",
            "15:45 NoteEdit | praca · edited",
            "16:00 TurnEnd E WolfMark · finished · 1 h",
        ], Shape(page));
        Assert.Equal(2, page.NoteCount); // the notes created that day

        // The change shows the title only and leads to the note; the text stands where the note was created.
        var edit = page.Sections[3];
        Assert.Equal("praca · edited\ntitle of a.md\n", string.Join('\n', page.Text.Split('\n').Skip(edit.FirstLine).Take(edit.LineCount)));
        Assert.Equal(("a.md", 0), page.Resolve(edit.FirstLine + 1));
        Assert.Equal(("old.md", 0), page.Resolve(page.Sections[4].FirstLine));
        Assert.DoesNotContain("dlhý text", page.Text);
    }

    private static string Lines(int count, string prefix = "riadok ") => string.Join('\n', Enumerable.Range(1, count).Select(i => prefix + i));

    [Fact]
    public void A_long_note_and_a_long_prompt_fold_to_their_first_lines()
    {
        var page = DayPage.Compose(
        [
            Note("short.md", "08:00", null, Lines(DayPage.FoldFrom - 1)),
            Note("long.md", "09:00", "praca", Lines(DayPage.FoldFrom)),
            Session("wm.md", "WolfMark", Turn("10:00", "10:30", "30 min", Lines(12, "prompt "), " · súbory 1\n" + Lines(9, "> odpoveď "))),
            Note("edit.md", "07:00", null, Lines(20)) with { Modified = Minutes("11:00"), CreatedToday = false },
        ]);

        var lines = page.Text.Split('\n');
        Assert.Equal(lines.Length, page.LineCount);
        Assert.Equal(2, page.Folds.Count);

        // The note of eight lines: five stay, three wait. The fold starts under the header and ends before the empty line.
        var note = page.Folds[0];
        var section = page.Sections.Single(s => s.Path == "long.md");
        Assert.Equal((section.FirstLine + 1, DayPage.FoldFrom, DayPage.FoldShown), (note.FirstLine, note.LineCount, note.ShownCount));
        Assert.Equal("riadok 1", lines[note.FirstLine]);
        Assert.Equal("riadok 8", lines[note.LastLine]);
        Assert.Equal(string.Empty, lines[note.LastLine + 1]);
        Assert.Same(note, page.FoldStartingAt(section.FirstLine + 1));
        Assert.Null(page.FoldStartingAt(section.FirstLine));

        // The prompt folds; the end of its turn does not – its quote folds by the rule of quotes.
        var prompt = page.Folds[1];
        Assert.Equal("prompt 1", lines[prompt.FirstLine]);
        Assert.Equal((12, DayPage.FoldShown), (prompt.LineCount, prompt.ShownCount));
        var end = page.Sections.Single(s => s.Kind == DayEventKind.TurnEnd);
        Assert.DoesNotContain(page.Folds, f => f.FirstLine > end.FirstLine && f.FirstLine <= end.LastLine);

        // The quote of the end is still found, beside the page's folds.
        var merged = WolfMark.Core.Markdown.QuoteFold.Merge(page.Folds, WolfMark.Core.Markdown.QuoteFold.Find(lines));
        Assert.Equal(3, merged.Count);
        Assert.Equal(end.FirstLine + 1, merged[2].FirstLine);
    }

    [Fact]
    public void A_fold_does_not_cut_a_table()
    {
        string Table(int rows) => "| a | b |\n|---|---|\n" + string.Join('\n', Enumerable.Range(1, rows).Select(i => $"| {i} | x |"));

        // A table over the edge: the fold ends before it.
        var before = DayPage.Compose([Note("a.md", "09:00", null, "jeden\ndva\ntri\n" + Table(6))]);
        Assert.Equal(3, Assert.Single(before.Folds).ShownCount);

        // The text starts with it: the table stays whole.
        var whole = DayPage.Compose([Note("a.md", "09:00", null, Table(4) + "\n" + Lines(6))]);
        Assert.Equal(6, Assert.Single(whole.Folds).ShownCount);

        // Shown whole, too little is left to hide: no fold.
        var none = DayPage.Compose([Note("a.md", "09:00", null, Table(5) + "\nposledný")]);
        Assert.Empty(none.Folds);
    }

    [Fact]
    public void A_quote_inside_a_folded_note_is_not_a_fold_of_its_own()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:00", null, "úvod\n" + Lines(9, "> citát ")),
            Note("b.md", "10:00", null, "krátka\n" + Lines(5, "> citát ")),
        ]);

        var merged = WolfMark.Core.Markdown.QuoteFold.Merge(page.Folds, WolfMark.Core.Markdown.QuoteFold.Find(page.Text.Split('\n')));

        Assert.Equal(2, merged.Count);
        Assert.Same(page.Folds[0], merged[0]); // the note's fold; the quote inside it went
        Assert.Equal(WolfMark.Core.Markdown.QuoteFold.ShownLines, merged[1].ShownCount); // the short note's quote folds as ever
        Assert.True(merged[0].LastLine < merged[1].FirstLine);
        Assert.Same(merged[1], WolfMark.Core.Markdown.QuoteFold.At(merged, merged[1].FirstLine + 1));
    }

    [Fact]
    public void A_code_block_left_open_does_not_take_the_next_note_with_it()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:00", null, "```cs\nvar x = 1;"),
            Note("b.md", "10:00", null, "# Nadpis"),
        ]);

        Assert.Equal("no tag\n```cs\nvar x = 1;\n```\n\nno tag\n# Nadpis", page.Text);
        Assert.Equal(("a.md", 0), page.Resolve(3)); // the added fence is no line of the note
    }

    [Fact]
    public void A_note_that_was_not_read_and_a_session_without_headings_are_shown_as_notes()
    {
        var page = DayPage.Compose(
        [
            new DayNote("cloud.md", 600, "praca", "Len v cloude", false, null),
            new DayNote("old.md", 660, "ClaudeCode", "billing-api", true, Head + "# billing-api\n\nPrompt bez času."),
        ], new DayPageLabels("bez tagu", "nedokončené", "dokončené", "upravené"));

        Assert.Equal("praca\nLen v cloude\n\nClaudeCode\n# billing-api\n\nPrompt bez času.", page.Text);
        Assert.Equal(2, page.NoteCount);
        Assert.Equal(0, page.TurnCount);
    }
}
