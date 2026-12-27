using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>Sorting when new books arrive: what counts as that, how long it is given, and that it happens once.</summary>
public class LibraryWatchTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Books_that_were_already_there_start_nothing()
    {
        using var library = new WatchedLibrary();

        await library.Look(minutes: 10);

        Assert.Null(library.Due);
        Assert.Equal(WatchState.Waiting, library.Status.State);
        Assert.Equal(library.Time.GetUtcNow().UtcDateTime, library.Status.LastCheckedUtc);
    }

    [Fact]
    public async Task A_new_book_is_due_once_everything_has_been_still_for_two_minutes()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("dune.m4b", "first half");

        await library.Look();
        var seen = library.UtcNow;
        Assert.Equal(WatchState.Settling, library.Status.State);
        Assert.Equal(seen, library.Status.ChangeSeenUtc);
        Assert.Equal(seen.AddMinutes(2), library.Due);

        // Still growing, so its time starts again.
        library.Workspace.WriteSourceFile("dune.m4b", "first half and second half");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
        Assert.Equal(seen, library.Status.ChangeSeenUtc);

        var due = library.Due;
        await library.Look(minutes: 2);
        Assert.Equal(due, library.Due);
        Assert.Equal(library.UtcNow, due);
    }

    [Theory]
    [InlineData("notes.txt", false, false)]
    [InlineData("cover.jpg", false, false)]
    [InlineData("cover.jpg", true, true)]
    [InlineData("dune.pdf", false, true)]
    [InlineData("dune.mp3", false, true)]
    public async Task Only_files_a_sort_would_use_count(string name, bool copyCovers, bool counts)
    {
        using var library = new WatchedLibrary();
        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { CopyCovers = copyCovers }, out _));
        await library.Look();

        library.Workspace.WriteSourceFile(name);
        await library.Look();

        Assert.Equal(counts, library.Due is not null);
    }

    [Fact]
    public async Task A_fresh_export_counts_and_one_written_back_the_same_does_not()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        var export = File.ReadAllText(library.Export);

        File.WriteAllText(library.Export, export.Replace("The Hobbit", "The Hobbit, or There and Back Again", StringComparison.Ordinal).Replace("The Hobbit, or There and Back Again", "\"The Hobbit, or There and Back Again\"", StringComparison.Ordinal));
        await library.Look();
        Assert.NotNull(library.Due);

        File.WriteAllText(library.Export, export);
        File.SetLastWriteTimeUtc(library.Export, Now.AddMinutes(5));
        await library.Look();
        Assert.Null(library.Due);
        Assert.Equal(WatchState.Waiting, library.Status.State);
    }

    [Theory]
    [InlineData("The Hobbit,Tolkien,the-hobbit,3\nDune,Herbert,dune,4\n", false)]
    [InlineData("Dune,Herbert,dune,4\nThe Hobbit,Tolkien,the-hobbit,3\n", false)]
    [InlineData("The Hobbit,Tolkien,the-hobbit,4.99999\nDune,Herbert,dune,1.5\n", false)]
    [InlineData("The Hobbit,Tolkien,the-hobbit,3\nDune,Herbert,dune,4\nEmma,Austen,emma,4\n", true)]
    [InlineData("The Hobbit,Tolkien,the-hobbit,3\nDune,Frank Herbert,dune,4\n", true)]
    public async Task Exporting_the_same_list_again_is_no_news(string rows, bool isNews)
    {
        const string header = "Title,Author,File name,Ave. Rating\n";
        using var library = new WatchedLibrary(keepsSettings: true);
        File.WriteAllText(library.Export, header + "The Hobbit,Tolkien,the-hobbit,3\nDune,Herbert,dune,4\n");
        library.StartWatchingAnew();
        await library.Look();

        File.WriteAllText(library.Export, header + rows);
        File.SetLastWriteTimeUtc(library.Export, Now.AddDays(1));
        await library.Look(minutes: 5);
        Assert.Equal(isNews, library.Due is not null);

        // Nor is it after a restart.
        library.Restart();
        await library.Look(minutes: 5);
        Assert.Equal(isNews, library.Due is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_description_is_only_news_where_it_is_used(bool writesDetails)
    {
        const string header = "Title,Author,File name,Description\n";
        using var library = new WatchedLibrary(keepsSettings: true);
        File.WriteAllText(library.Export, header + "The Hobbit,Tolkien,the-hobbit,Short\n");
        library.StartWatchingAnew();
        await library.Look();

        // To choose the details files is no news.
        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { WriteDetails = writesDetails }, out _));
        await library.Look(minutes: 5);
        library.Restart();
        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        File.WriteAllText(library.Export, header + "The Hobbit,Tolkien,the-hobbit,Longer than before\n");
        await library.Look(minutes: 5);
        Assert.Equal(writesDetails, library.Due is not null);
    }

    [Fact]
    public async Task What_version_4_0_0_remembered_of_the_export_starts_nothing()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        await library.Look();
        library.Backend.Settings.UpdateSchedule(state => state with { Baseline = state.Baseline! with { Books = null } });
        library.Restart();

        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        // By now it knows what the export says too.
        File.SetLastWriteTimeUtc(library.Export, Now.AddDays(1));
        await library.Look(minutes: 5);
        Assert.Null(library.Due);
    }

    [Fact]
    public async Task A_book_that_arrives_in_a_folder_of_its_own_is_new()
    {
        using var library = new WatchedLibrary();
        File.WriteAllText(library.Export, "Title,Author,File name,M4B\nDune,Herbert,Dune,/data/OpenAudible/books/Herbert/Dune/Dune.m4b\n");
        library.StartWatchingAnew();
        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        library.Workspace.WriteSourceFile("Herbert/Dune/Dune.m4b");
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task A_new_file_with_nothing_in_it_is_waited_for_but_not_for_ever()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("dune.m4b", "");
        library.Workspace.WriteSourceFile("emma.m4b");

        await library.Look();
        Assert.Equal(library.UtcNow.AddHours(1), library.Due);
        Assert.Contains("dune.m4b", library.Status.Message);

        library.Workspace.WriteSourceFile("dune.m4b", "audio");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    /// <summary>A conversion that failed leaves an empty file behind, and OpenAudible goes on with the next book.</summary>
    [Fact]
    public async Task An_empty_file_holds_up_the_books_that_keep_arriving_for_an_hour_and_no_longer()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("failed.m4b", "");
        await library.Look();
        Assert.Null(library.Due);
        var hourIsOver = library.UtcNow.AddHours(1);

        library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look(minutes: 40);
        library.Workspace.WriteSourceFile("emma.m4b");
        await library.Look();
        Assert.Equal(hourIsOver, library.Due);
        Assert.Contains("failed.m4b", library.Status.Message);

        await library.Look(minutes: 25);
        library.Workspace.WriteSourceFile("middlemarch.m4b");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
        Assert.Null(library.Status.Message);

        // Another one is given its own time.
        library.Workspace.WriteSourceFile("walden.m4b", "");
        await library.Look();
        Assert.Equal(library.UtcNow.AddHours(1), library.Due);
        Assert.Contains("walden.m4b", library.Status.Message);
    }

    /// <summary>A large library on a slow share.</summary>
    [Theory]
    [InlineData(35)]
    [InlineData(6 * 60)]
    public async Task New_books_are_sorted_however_long_a_look_takes(int seconds)
    {
        using var library = new WatchedLibrary(lookTakes: TimeSpan.FromSeconds(seconds));
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await PassUntil(() => scheduler.GetStatus().Watch is { LastCheckedUtc: not null, State: WatchState.Waiting }, "the first look");

        library.AddBook("Dune", "dune");
        var wasUnavailable = false;
        await PassUntil(
            () =>
            {
                wasUnavailable |= scheduler.GetStatus().Watch!.State == WatchState.Unavailable;
                return library.Backend.History.Runs.Count == 1;
            },
            "the sort");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.Equal(2, library.Backend.History.Runs[0].Counts.New);
        Assert.Equal(seconds > LibraryWatch.AnswerLimit.TotalSeconds, wasUnavailable);

        async Task PassUntil(Func<bool> condition, string what)
        {
            for (var end = library.UtcNow.AddMinutes(60); !condition(); await Task.Delay(5))
            {
                Assert.True(library.UtcNow < end, $"Waited an hour of the clock for {what}");
                library.Time.Advance(TimeSpan.FromSeconds(10));
            }
        }
    }

    [Fact]
    public async Task What_a_slow_look_saw_says_nothing_about_the_time_since_it_began()
    {
        using var library = new WatchedLibrary(lookTakes: TimeSpan.FromMinutes(4));
        await library.Look();
        library.Workspace.WriteSourceFile("dune.m4b", "first half");
        await library.Look();
        Assert.InRange(library.Due!.Value, library.UtcNow.AddSeconds(110), library.UtcNow.AddMinutes(2));

        // Looked again a minute later, it was the same then. Whether it still is, nobody knows.
        await library.Look();
        Assert.InRange(library.Due!.Value, library.UtcNow.AddSeconds(50), library.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task A_look_that_began_before_a_sort_does_not_make_its_books_new_again()
    {
        using var library = new WatchedLibrary(lookTakes: TimeSpan.FromMinutes(1));
        await library.Look();
        var sorted = new TaskCompletionSource();
        library.NextLookEndsAfter = sorted.Task;
        var look = library.Look();
        await TestBackend.WaitUntil(() => library.HasLookPending, "the look to begin");
        library.Workspace.WriteSourceFile("dune.m4b");
        library.LookTakes = TimeSpan.Zero;
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        await run;
        sorted.SetResult();
        await look;

        await library.Look(minutes: 5);
        Assert.Null(library.Due);
    }

    [Fact]
    public async Task A_new_book_is_given_its_time_again_when_the_source_was_away()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("dune.m4b", "first half");
        await library.Look();
        var elsewhere = library.Workspace.Source + "-unplugged";
        Directory.Move(library.Workspace.Source, elsewhere);
        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        Directory.Move(elsewhere, library.Workspace.Source);
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    [Fact]
    public async Task Books_that_are_only_gone_are_nothing_to_sort_and_their_return_is()
    {
        using var library = new WatchedLibrary();
        var extra = library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();

        File.Delete(extra);
        await library.Look();
        Assert.Null(library.Due);

        library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_source_that_goes_away_and_comes_back_is_not_a_change(bool leavesEmptyFolder)
    {
        using var library = new WatchedLibrary();
        await library.Look();
        var elsewhere = library.Workspace.Source + "-unplugged";

        Directory.Move(library.Workspace.Source, elsewhere);
        if (leavesEmptyFolder)
        {
            Directory.CreateDirectory(library.Workspace.Source);
        }

        await library.Look(minutes: 5);
        Assert.Equal(WatchState.Unavailable, library.Status.State);
        Assert.Contains(library.Workspace.Source, library.Status.Message);
        Assert.Null(library.Due);

        if (leavesEmptyFolder)
        {
            Directory.Delete(library.Workspace.Source);
        }

        Directory.Move(elsewhere, library.Workspace.Source);
        await library.Look(minutes: 5);
        Assert.Equal(WatchState.Waiting, library.Status.State);
        Assert.Null(library.Due);
    }

    /// <summary>
    /// Whether that is a new folder or the place of a drive cannot be told, so it says so, and whatever
    /// comes is sorted: the first download must not be passed over.
    /// </summary>
    [Fact]
    public async Task Watching_from_an_empty_source_says_so_and_takes_what_comes_for_new()
    {
        using var library = new WatchedLibrary();
        var elsewhere = library.Workspace.Source + "-unplugged";
        Directory.Move(library.Workspace.Source, elsewhere);
        Directory.CreateDirectory(library.Workspace.Source);
        library.StartWatchingAnew();

        await library.Look(minutes: 3);
        Assert.Equal(WatchState.Waiting, library.Status.State);
        Assert.Equal($"The source folder {library.Workspace.Source} is empty. Is the drive connected?", library.Status.Message);
        Assert.Null(library.Due);

        library.Workspace.WriteSourceFile("notes.txt");
        await library.Look();
        Assert.Null(library.Status.Message);

        Directory.Delete(library.Workspace.Source, recursive: true);
        Directory.Move(elsewhere, library.Workspace.Source);
        await library.Look();
        Assert.Equal(WatchState.Settling, library.Status.State);
        Assert.Null(library.Status.Message);
        Assert.NotNull(library.Due);
    }

    /// <summary>A sort would find none of the books, and count the new one as seen to.</summary>
    [Fact]
    public async Task A_new_book_waits_while_the_source_may_not_be_opened()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.AddBook("Dune", "dune");
        await library.Look();
        Assert.NotNull(library.Due);

        using (var closed = TempWorkspace.TryClose(library.Workspace.Source))
        {
            if (closed is null)
            {
                return;
            }

            await library.Look(minutes: 5);
            Assert.Equal(WatchState.Unavailable, library.Status.State);
            Assert.StartsWith("The organizer has no permission to open the source folder", library.Status.Message);
            Assert.Null(library.Due);
        }

        await library.Look();
        Assert.Equal(WatchState.Settling, library.Status.State);
        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task Choosing_another_source_starts_nothing()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        var other = Directory.CreateDirectory(Path.Combine(library.Workspace.Root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "the-hobbit.m4b"), "audio");

        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = other, CopyCovers = true }, out _));
        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        File.WriteAllText(Path.Combine(other, "dune.m4b"), "audio");
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Choosing_another_export_starts_nothing_even_when_it_names_books_in_another_folder(bool newBookWaits)
    {
        using var library = new WatchedLibrary();
        await library.Look();
        if (newBookWaits)
        {
            library.Workspace.WriteSourceFile("emma.m4b");
        }

        var other = Directory.CreateDirectory(Path.Combine(library.Workspace.Root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "dune.m4b"), "audio");
        var export = Path.Combine(library.Workspace.Root, "other.csv");
        File.WriteAllText(export, $"Title,Author,File name,File Paths\nDune,Herbert,dune,{Path.Combine(other, "dune.m4b")}\n");

        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { CsvPath = export }, out _));
        await library.Look(minutes: 5);

        Assert.Equal(newBookWaits, library.Due is not null);
    }

    [Fact]
    public async Task A_book_that_arrives_during_a_sort_is_seen_after_it()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("extra.m4b");
        await library.Look();
        Assert.NotNull(library.Due);

        // A person did not wait for it. What was there when their sort began is taken care of.
        using var copy = library.Backend.HoldUpCopying();
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        await TestBackend.WaitUntil(() => copy.IsUnderWay, "the sort to be under way");
        library.Workspace.WriteSourceFile("late.m4b");
        copy.GoOn();
        Assert.Null((await run).Error);

        await library.Look();
        Assert.NotNull(library.Due);

        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out run));
        await run;
        await library.Look();
        Assert.Null(library.Due);
    }

    [Fact]
    public async Task Canceling_an_automatic_sort_starts_no_other_until_a_book_arrives_after_it()
    {
        using var library = new WatchedLibrary();
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => scheduler.GetStatus().Watch?.LastCheckedUtc is not null, "the first look");
        library.AddBook("Walden", "walden");
        await PassMinutes(1);
        await AdvanceUntil(library.Time, () => scheduler.GetStatus().Watch!.State == WatchState.Settling, "the book to be seen");
        var canceled = new TaskCompletionSource();
        library.NextLookOfSortEndsAfter = canceled.Task;
        await AdvanceUntil(library.Time, () => library.Backend.Sort.IsSorting, "the sort");
        await TestBackend.WaitUntil(() => library.NextLookOfSortEndsAfter is null, "it to be under way");

        library.AddBook("Dune", "dune");
        await PassMinutes(4);
        library.Backend.Sort.CancelSort();
        canceled.SetResult();
        await PassMinutes(10);
        Assert.True(Assert.Single(library.Backend.History.Runs).IsCanceled);
        Assert.False(library.Backend.Sort.IsSorting);

        library.AddBook("Emma", "emma");
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 2, "the sort after it");
        await PassMinutes(5);
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(2, library.Backend.History.Runs.Count);
        Assert.Equal(4, library.Backend.History.Runs[0].Counts.New);

        async Task PassMinutes(int minutes)
        {
            for (var minute = 0; minute < minutes; minute++)
            {
                await Task.Delay(50);
                library.Time.Advance(TimeSpan.FromMinutes(1));
            }

            await Task.Delay(50);
        }
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("the app is closed")]
    [InlineData("the schedule was chosen during the sort")]
    [InlineData("a look was going")]
    [InlineData("the source is away")]
    public async Task Books_that_came_before_an_automatic_sort_was_canceled_do_not_start_the_next(string what)
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        await library.Look();
        var canceled = new TaskCompletionSource();
        library.NextLookOfSortEndsAfter = canceled.Task;
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Scheduled, Model.SortOptions.Default, out var run));
        await TestBackend.WaitUntil(() => library.NextLookOfSortEndsAfter is null, "the sort to be under way");
        if (what == "the schedule was chosen during the sort")
        {
            library.StartWatchingAnew();
            await library.Look();
        }

        var look = Task.CompletedTask;
        var ended = new TaskCompletionSource();
        if (what == "a look was going")
        {
            library.LookTakes = TimeSpan.FromMinutes(1);
            library.NextLookEndsAfter = ended.Task;
            look = library.Look();
            await TestBackend.WaitUntil(() => library.HasLookPending, "the look to begin");
            library.LookTakes = TimeSpan.Zero;
        }

        library.Workspace.WriteSourceFile("dune.m4b");
        if (what != "a look was going")
        {
            await library.Look(minutes: 4);
            Assert.NotNull(library.Due);
        }

        library.Backend.Sort.CancelSort();
        canceled.SetResult();
        Assert.True((await run).IsCanceled);
        ended.SetResult();
        await look;
        Assert.Null(library.Due);

        if (what == "the app is closed")
        {
            library.Restart();
        }

        if (what == "the source is away")
        {
            var elsewhere = library.Workspace.Source + "-unplugged";
            Directory.Move(library.Workspace.Source, elsewhere);
            Directory.CreateDirectory(library.Workspace.Source);
            await library.Look(minutes: 2);
            Assert.Equal(WatchState.Unavailable, library.Status.State);
            Directory.Delete(library.Workspace.Source);
            Directory.Move(elsewhere, library.Workspace.Source);
        }

        await library.Look(minutes: 5);
        Assert.Null(library.Due);
        Assert.Equal(WatchState.Waiting, library.Status.State);

        library.Workspace.WriteSourceFile("emma.m4b");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    [Fact]
    public async Task The_scheduler_sorts_new_books_once_and_tries_a_failure_again_after_a_while()
    {
        using var library = new WatchedLibrary();
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => scheduler.GetStatus().Watch?.LastCheckedUtc is not null, "the first look");
        Assert.Null(scheduler.GetStatus().NextRunUtc);

        // The drive with the destination is unplugged.
        Directory.Delete(library.Workspace.Destination);
        library.AddBook("Dune", "dune");
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 1, "the first attempt");
        await TestBackend.WaitUntil(() => scheduler.GetStatus().Retrying, "the retry to be planned");
        var retryAt = scheduler.GetStatus().NextRunUtc;
        Assert.InRange(retryAt!.Value, library.UtcNow.AddMinutes(13), library.UtcNow.AddMinutes(15));

        Directory.CreateDirectory(library.Workspace.Destination);
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 2, "the retry");
        Assert.InRange(library.UtcNow, retryAt.Value, retryAt.Value.AddMinutes(3));
        Assert.Contains(library.Workspace.DestinationFiles(), file => file.Contains("Dune"));

        for (var minute = 0; minute < 10; minute++)
        {
            library.Time.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(20);
        }

        await scheduler.StopAsync(CancellationToken.None);
        Assert.Equal(2, library.Backend.History.Runs.Count);
        Assert.False(scheduler.GetStatus().Retrying);
        Assert.Null(scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task Books_that_arrive_while_the_app_is_closed_are_sorted_after_it_opens()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        var config = new ServerConfig
        {
            CsvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination,
            Schedule = new SchedulePlan { Mode = ScheduleMode.Changes },
            SettingsPath = Path.Combine(workspace.Root, "settings.json")
        };

        using (var first = new TestBackend(config, time))
        {
            await RunFor(first, time, () => first.Settings.Schedule.Baseline is not null);
            Assert.Empty(first.History.Runs);
        }

        File.AppendAllText(config.CsvPath, "Dune,Herbert,dune\n");
        workspace.WriteSourceFile("dune.m4b");
        time.Advance(TimeSpan.FromDays(1));

        using (var second = new TestBackend(config, time))
        {
            await RunFor(second, time, () => second.Settings.Schedule.LastRun is not null);
            Assert.Equal(2, Assert.Single(second.History.Runs).Counts.New);
        }

        time.Advance(TimeSpan.FromDays(1));
        using var third = new TestBackend(config, time);
        var minutes = 0;
        await RunFor(third, time, () => ++minutes > 6);
        Assert.Single(third.History.Runs);
    }

    [Fact]
    public async Task An_export_that_cannot_be_read_as_one_still_leaves_the_source_to_watch()
    {
        using var library = new WatchedLibrary();
        File.WriteAllText(library.Export, "not,an export\n");
        await library.Look();

        library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();

        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task A_book_that_could_not_be_copied_is_tried_again_less_and_less_often_until_it_is()
    {
        using var library = new WatchedLibrary(new ServerConfig { WebhookUrl = new Uri("https://hooks.example.com/x") });
        await library.Backend.Webhook.StartAsync(CancellationToken.None);
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => scheduler.GetStatus().Watch?.LastCheckedUtc is not null, "the first look");

        var obstacle = library.KeepFromBeingCopied("Dune");
        library.AddBook("Dune", "dune");
        await AdvanceUntil(library.Time, () => scheduler.GetStatus().Retrying, "the first attempt");
        var run = Assert.Single(library.Backend.History.Runs);
        Assert.Equal((1, 1, null), (run.Counts.New, run.Counts.Failed, run.Error));

        foreach (var (minutes, tries) in new[] { (15, 1), (60, 2), (360, 3), (1440, 4), (1440, 5) })
        {
            var retryAt = scheduler.GetStatus().NextRunUtc!.Value;
            Assert.InRange(retryAt, library.UtcNow.AddMinutes(minutes - 2), library.UtcNow.AddMinutes(minutes));
            library.Time.Advance(retryAt - library.UtcNow - TimeSpan.FromMinutes(2));
            await Task.Delay(50);
            Assert.Equal(tries - 1, Assert.Single(library.Backend.History.Runs).Repeats);
            await AdvanceUntil(library.Time, () => library.Backend.History.Runs[0].Repeats == tries, "the next attempt");
            await TestBackend.WaitUntil(() => scheduler.GetStatus() is { Retrying: true, NextRunUtc: { } next } && next > retryAt, "the retry to be planned");
        }

        // Room was made for it.
        Directory.Delete(obstacle);
        library.Time.Advance(TimeSpan.FromDays(1));
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 2, "the attempt that works");
        Assert.Contains(library.Workspace.DestinationFiles(), file => file.EndsWith("Dune.m4b"));
        await TestBackend.WaitUntil(() => !scheduler.GetStatus().Retrying, "it to be over");
        await library.Backend.Webhook.StopAsync(CancellationToken.None);
        await scheduler.StopAsync(CancellationToken.None);

        // That it failed, and that it worked, each once.
        Assert.Equal(2, library.Backend.WebhookCalls.Requests.Count);
    }

    [Fact]
    public async Task New_books_do_not_wait_as_long_as_one_that_keeps_failing()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.KeepFromBeingCopied("Dune");
        library.AddBook("Dune", "dune");
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await AdvanceUntil(library.Time, () => scheduler.GetStatus().Retrying, "the first attempt");
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs[0].Repeats == 1, "the second attempt");
        await TestBackend.WaitUntil(() => scheduler.GetStatus().NextRunUtc > library.UtcNow.AddMinutes(50), "the retry to be put off");

        library.AddBook("Emma", "emma");
        library.Time.Advance(TimeSpan.FromMinutes(20));
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 2, "the new book");
        await TestBackend.WaitUntil(() => scheduler.GetStatus().NextRunUtc > library.UtcNow, "the retry to be planned");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.Equal((1, 1), (library.Backend.History.Runs[0].Counts.New, library.Backend.History.Runs[0].Counts.Failed));
        Assert.InRange(scheduler.GetStatus().NextRunUtc!.Value, library.UtcNow.AddMinutes(10), library.UtcNow.AddMinutes(15));
    }

    [Fact]
    public async Task A_sort_by_hand_that_leaves_a_book_behind_is_not_followed_by_an_automatic_one_at_once()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.KeepFromBeingCopied("Dune");
        library.AddBook("Dune", "dune");
        await library.Look();
        Assert.NotNull(library.Due);

        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        Assert.Equal(1, (await run).Counts.Failed);
        await library.Look(minutes: 2);

        Assert.Equal(library.UtcNow.AddMinutes(13), library.Due);
    }

    [Theory]
    [InlineData("covers")]
    [InlineData("export")]
    [InlineData("deleted book")]
    public async Task A_book_that_keeps_failing_is_not_tried_sooner_for_a_choice_or_a_deletion(string what)
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        library.Workspace.WriteSourceFile("cover.jpg");
        library.Workspace.WriteSourceFile("old.m4b");
        await library.Look();
        var due = await library.FailUntilTriedDaily("Dune");

        if (what == "deleted book")
        {
            File.Delete(Path.Combine(library.Workspace.Source, "old.m4b"));
        }
        else
        {
            var export = Path.Combine(library.Workspace.Root, "copy.csv");
            File.Copy(library.Export, export);
            File.SetLastWriteTimeUtc(export, Now.AddDays(-9));
            var choice = what == "covers" ? new AppSettingsPatch { CopyCovers = true } : new AppSettingsPatch { CsvPath = export };
            Assert.True(library.Backend.Settings.TryUpdate(choice, out _));
        }

        await library.Look(minutes: 30);
        Assert.Equal(due, library.Due);

        library.Restart();
        await library.Look(minutes: 5);
        Assert.Equal(due, library.Due);

        library.Workspace.WriteSourceFile("emma.m4b");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_book_that_keeps_failing_is_not_tried_sooner_for_another_folder_that_goes_away_and_comes_back(bool restarts)
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        var other = library.AddFolder("other", "emma.m4b");
        await library.Look();
        var due = await library.FailUntilTriedDaily("Dune");

        Directory.Move(other, other + "-unplugged");
        await library.Look(minutes: 30);
        Assert.Equal(due, library.Due);
        if (restarts)
        {
            library.Restart();
        }

        Directory.Move(other + "-unplugged", other);
        await library.Look(minutes: 30);
        Assert.Equal(due, library.Due);
    }

    [Fact]
    public async Task Turning_covers_on_while_a_book_fails_once_more_does_not_forget_how_often_it_did()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        await library.FailUntilTriedDaily("Dune");
        var settings = library.Backend.Settings;

        // The sort looked before covers were turned on, and ends after they were.
        var seen = library.Backend.Scanner.Scan(settings.Effective).Fingerprint;
        Assert.True(settings.TryUpdate(new AppSettingsPatch { CopyCovers = true }, out _));
        await library.Look();
        settings.RecordUnsorted(settings.Schedule.LastRun!, settings.Schedule.ArmedAtUtc, seen, settings.Schedule.UnsortedBooks!);
        await library.Look(minutes: 3);

        Assert.Equal(5, settings.Schedule.UnsortedTries);
        Assert.Equal(library.UtcNow.AddMinutes(-3).AddDays(1), library.Due);
    }

    [Fact]
    public async Task Another_source_chosen_while_a_book_keeps_failing_is_not_sorted_for_that()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        await library.FailUntilTriedDaily("Dune");
        var other = Directory.CreateDirectory(Path.Combine(library.Workspace.Root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "the-hobbit.m4b"), "audio");

        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = other }, out _));
        await library.Look(minutes: 3);

        Assert.Null(library.Due);
    }

    [Fact]
    public async Task A_book_that_could_not_be_copied_is_not_forgotten_when_the_next_sort_cannot_start()
    {
        using var library = new WatchedLibrary();
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => scheduler.GetStatus().Watch?.LastCheckedUtc is not null, "the first look");
        var obstacle = library.KeepFromBeingCopied("Dune");
        library.AddBook("Dune", "dune");
        await AdvanceUntil(library.Time, () => scheduler.GetStatus().Retrying, "the first attempt");

        // The drive with the destination is unplugged, and comes back with room for the book.
        Directory.Delete(obstacle);
        Directory.Move(library.Workspace.Destination, library.Workspace.Destination + "-unplugged");
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs is [{ Error: not null }, _], "the attempt without a destination");
        Directory.Move(library.Workspace.Destination + "-unplugged", library.Workspace.Destination);
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 3, "the attempt that works");
        await TestBackend.WaitUntil(() => !scheduler.GetStatus().Retrying, "it to be over");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.Contains(library.Workspace.DestinationFiles(), file => file.EndsWith("Dune.m4b"));
    }

    [Fact]
    public async Task A_book_deleted_while_the_app_is_closed_is_nothing_to_sort()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        library.AddBook("Dune", "dune");
        await library.Look(minutes: 2);

        File.Delete(Path.Combine(library.Workspace.Source, "dune.m4b"));
        library.Restart();
        await library.Look(minutes: 5);
        Assert.Null(library.Due);
        Assert.Equal(WatchState.Waiting, library.Status.State);

        library.AddBook("Emma", "emma");
        library.Restart();
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task A_book_deleted_right_after_a_sort_is_nothing_to_sort_either()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        await library.Look();
        library.AddBook("Dune", "dune");
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        Assert.Equal(2, (await run).Counts.New);

        File.Delete(Path.Combine(library.Workspace.Source, "dune.m4b"));
        library.Restart();
        await library.Look(minutes: 5);

        Assert.Null(library.Due);
    }

    [Fact]
    public async Task A_book_deleted_while_the_source_is_away_is_nothing_to_sort()
    {
        using var library = new WatchedLibrary();
        var extra = library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();

        var elsewhere = library.Workspace.Source + "-unplugged";
        Directory.Move(library.Workspace.Source, elsewhere);
        await library.Look(minutes: 3);
        Assert.Equal(WatchState.Unavailable, library.Status.State);

        File.Delete(Path.Combine(elsewhere, Path.GetFileName(extra)));
        Directory.Move(elsewhere, library.Workspace.Source);
        await library.Look(minutes: 5);

        Assert.Null(library.Due);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_folder_with_books_that_goes_away_and_comes_back_is_not_a_change(bool leavesEmptyFolder)
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        var other = library.AddFolder("other", "dune.m4b", "emma.m4b");
        await library.Look();

        var elsewhere = other + "-unplugged";
        Directory.Move(other, elsewhere);
        if (leavesEmptyFolder)
        {
            Directory.CreateDirectory(other);
        }

        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        // Sorted while it was away, and started again, which must not make its books new either.
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        Assert.Null((await run).Error);
        library.Restart();
        await library.Look();
        if (leavesEmptyFolder)
        {
            Directory.Delete(other);
        }

        Directory.Move(elsewhere, other);
        await library.Look(minutes: 5);
        Assert.Null(library.Due);

        File.WriteAllText(Path.Combine(other, "middlemarch.m4b"), "audio");
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task An_empty_source_folder_is_a_missing_drive_even_when_another_folder_has_books()
    {
        using var library = new WatchedLibrary();
        library.AddFolder("other", "dune.m4b");
        await library.Look();
        var book = Path.Combine(library.Workspace.Source, "the-hobbit.m4b");
        var elsewhere = Path.Combine(library.Workspace.Root, "the-hobbit.m4b");

        File.Move(book, elsewhere);
        await library.Look();
        Assert.Equal(WatchState.Unavailable, library.Status.State);

        File.Move(elsewhere, book);
        await library.Look();
        Assert.Null(library.Due);
    }

    [Fact]
    public async Task What_is_remembered_of_the_files_comes_back_when_its_file_is_lost()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        library.Workspace.WriteSourceFile("dune.m4b");
        library.Workspace.WriteSourceFile("emma.m4b");
        await library.Look();

        foreach (var content in new[] { null, "{ not json", """{ "files": "x", "images": null, "marks": { "files": {}, "images": {} } }""" })
        {
            File.Delete(library.MarksPath);
            if (content is not null)
            {
                File.WriteAllText(library.MarksPath, content);
            }

            library.Restart();
            await library.Look();
            Assert.Null(library.Due);
        }

        File.Delete(Path.Combine(library.Workspace.Source, "dune.m4b"));
        library.Restart();
        await library.Look(minutes: 3);
        Assert.Null(library.Due);
    }

    [Fact]
    public async Task Watching_goes_on_without_what_is_remembered_when_all_books_are_in_another_folder()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        var books = library.AddFolder(Path.Combine("source", "books"), "dune.m4b");
        File.Delete(Path.Combine(library.Workspace.Source, "the-hobbit.m4b"));
        library.StartWatchingAnew();
        await library.Look(minutes: 2);
        Assert.Equal(WatchState.Waiting, library.Status.State);

        File.Delete(library.MarksPath);
        library.Restart();
        await library.Look(minutes: 2);
        Assert.Equal(WatchState.Waiting, library.Status.State);
        Assert.True(File.Exists(library.MarksPath));

        File.WriteAllText(Path.Combine(books, "emma.m4b"), "audio");
        await library.Look();
        Assert.NotNull(library.Due);

        // A drive that is not mounted leaves an empty folder, for these books as well.
        Directory.Delete(books, recursive: true);
        await library.Look();
        Assert.Equal(WatchState.Unavailable, library.Status.State);
    }

    [Fact]
    public async Task Turning_covers_on_starts_nothing_and_forgets_no_book_that_has_arrived()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        library.Workspace.WriteSourceFile("cover.jpg");
        library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();

        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { CopyCovers = true }, out _));
        await library.Look(minutes: 3);
        Assert.Null(library.Due);

        File.Delete(Path.Combine(library.Workspace.Source, "cover.jpg"));
        File.Delete(Path.Combine(library.Workspace.Source, "dune.m4b"));
        library.Restart();
        await library.Look(minutes: 3);
        Assert.Null(library.Due);

        library.Workspace.WriteSourceFile("emma.m4b");
        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { CopyCovers = false }, out _));
        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Fact]
    public async Task Books_that_arrive_after_choosing_this_during_a_scheduled_sort_are_new_when_it_ends()
    {
        using var library = new WatchedLibrary();
        using var copy = library.Backend.HoldUpCopying();
        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("interval", 15) }, out _));
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await AdvanceUntil(library.Time, () => copy.IsUnderWay, "the scheduled sort");

        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("changes") }, out _));
        await TestBackend.WaitUntil(() => library.Backend.Settings.Schedule.Baseline is not null, "the first look");
        library.AddBook("Late", "late");
        copy.GoOn();

        await TestBackend.WaitUntil(() => !library.Backend.Sort.IsSorting, "the sort to end");
        Assert.Empty(library.Backend.History.Runs[0].Problems);
        await AdvanceUntil(library.Time, () => library.Backend.History.Runs.Count == 2, "the late book");
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Contains(library.Workspace.DestinationFiles(), file => file.EndsWith("Late.m4b"));
        Assert.Equal(1, library.Backend.History.Runs[0].Counts.New);
    }

    [Fact]
    public async Task Another_source_chosen_during_a_sort_keeps_what_was_there_then()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        using var copy = library.Backend.HoldUpCopying();
        var other = Directory.CreateDirectory(Path.Combine(library.Workspace.Root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "the-hobbit.m4b"), "audio");
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        await TestBackend.WaitUntil(() => copy.IsUnderWay, "the sort to be under way");
        Assert.True(library.Backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = other }, out _));
        await library.Look();
        File.WriteAllText(Path.Combine(other, "dune.m4b"), "audio");
        copy.GoOn();
        await run;

        await library.Look();
        Assert.NotNull(library.Due);
    }

    [Theory]
    [InlineData(-180)]
    [InlineData(180)]
    public async Task Setting_the_clock_changes_nothing_about_how_long_a_new_book_is_given(int minutes)
    {
        using var library = new WatchedLibrary();
        await library.Look();
        library.Workspace.WriteSourceFile("dune.m4b");
        await library.Look();

        library.Time.Set(TimeSpan.FromMinutes(minutes));
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(1), library.Due);
        Assert.InRange(library.Status.ChangeSeenUtc!.Value, DateTime.MinValue, library.UtcNow);

        await library.Look();
        Assert.Equal(library.UtcNow, library.Due);
    }

    [Fact]
    public async Task A_look_that_takes_hours_does_not_put_off_the_next_one_for_days()
    {
        using var library = new WatchedLibrary();
        var watch = new LibraryWatch(library.Backend.Settings, library.Backend.Scanner, new HoursPerLook(), NullLogger<LibraryWatch>.Instance);

        await watch.LookAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(10), watch.NextLook);
    }

    [Fact]
    public async Task What_arrives_after_starting_with_a_clock_in_1970_is_still_new_once_the_clock_is_right()
    {
        using var library = new WatchedLibrary(keepsSettings: true);
        library.Time.Set(DateTime.UnixEpoch.AddMinutes(1) - library.UtcNow);
        library.StartWatchingAnew();
        await library.Look();

        library.AddBook("Dune", "dune");
        library.Time.Set(Now - library.UtcNow);
        library.Restart();
        library.Backend.Settings.EnsureArmed();
        await library.Look();

        Assert.Equal(1970, library.Backend.Settings.Schedule.ArmedAtUtc!.Value.Year);
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sort_by_hand_while_the_source_is_away_settles_nothing(bool bookKeepsFailing)
    {
        using var library = new WatchedLibrary();
        await library.Look();
        DateTime? due = bookKeepsFailing ? await library.FailUntilTriedDaily("Dune") : null;
        var source = library.Workspace.Source;
        Directory.Move(source, source + "-unplugged");
        Directory.CreateDirectory(source);
        await library.Look();
        Assert.Equal(WatchState.Unavailable, library.Status.State);

        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        Assert.Equal((bookKeepsFailing ? 2 : 1, 0), ((await run).Counts.NotFound, (await run).Counts.Failed));
        await library.Look();
        Assert.Equal(WatchState.Unavailable, library.Status.State);

        Directory.Delete(source);
        Directory.Move(source + "-unplugged", source);
        await library.Look(minutes: 10);
        Assert.Equal((WatchState.Waiting, due), (library.Status.State, library.Due));

        library.Workspace.WriteSourceFile("emma.m4b");
        await library.Look();
        Assert.Equal(library.UtcNow.AddMinutes(2), library.Due);
    }

    [Theory]
    [InlineData("nothing", 5)]
    [InlineData("the history is cleared", 5)]
    [InlineData("the history is cleared and the app restarted", 5)]
    [InlineData("the destination is away for a try", 5)]
    [InlineData("a sort by hand", 2)]
    public async Task How_often_a_book_has_failed_is_forgotten_for_a_sort_by_hand_only(string what, int triesAfter)
    {
        using var library = new WatchedLibrary(new ServerConfig { WebhookUrl = new Uri("https://hooks.example.com/x") }, keepsSettings: true);
        await library.Look();
        var due = await library.FailUntilTriedDaily("Dune");
        if (what.Contains("cleared"))
        {
            library.Backend.History.Clear();
        }

        if (what.Contains("restarted"))
        {
            library.Restart();
        }

        await library.Backend.Webhook.StartAsync(CancellationToken.None);
        library.Time.Advance(due - library.UtcNow - TimeSpan.FromMinutes(3));
        using var scheduler = library.Backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        if (what.Contains("destination"))
        {
            Directory.Move(library.Workspace.Destination, library.Workspace.Destination + "-unplugged");
            await AdvanceUntil(library.Time, () => library.Backend.Settings.Schedule.LastRun?.Error is not null, "the try that cannot start");
            Directory.Move(library.Workspace.Destination + "-unplugged", library.Workspace.Destination);
            await TestBackend.WaitUntil(() => scheduler.GetStatus().NextRunUtc is { } next && next <= library.UtcNow.AddMinutes(15), "the retry to be planned");
        }
        else if (what.Contains("by hand"))
        {
            Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
            await run;
            Assert.Equal(1, library.Backend.Settings.Schedule.UnsortedTries);
        }

        var before = library.Backend.Settings.Schedule.LastAttemptUtc;
        await AdvanceUntil(library.Time, () => library.Backend.Settings.Schedule.LastAttemptUtc > before, "the next try");
        await TestBackend.WaitUntil(() => scheduler.GetStatus().NextRunUtc > library.UtcNow, "the one after it to be planned");
        await scheduler.StopAsync(CancellationToken.None);
        await library.Backend.Webhook.StopAsync(CancellationToken.None);

        Assert.Equal((null, triesAfter), (library.Backend.Settings.Schedule.LastRun!.Error, library.Backend.Settings.Schedule.UnsortedTries));
        if (what == "the history is cleared")
        {
            // Told once, when it first failed.
            Assert.Single(library.Backend.WebhookCalls.Requests);
            Assert.Single(library.Backend.History.Runs);
        }
    }

    /// <summary>The computer slept while the folders were looked at, and its timer counts that.</summary>
    private sealed class HoursPerLook : TimeProvider
    {
        private long _hours;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Interlocked.Increment(ref _hours) * 3600;
    }

    private static async Task RunFor(TestBackend backend, FakeTimeProvider time, Func<bool> condition)
    {
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await AdvanceUntil(time, condition, "the scheduler to get there");
        await scheduler.StopAsync(CancellationToken.None);
    }

    /// <summary>Moves the clock on a minute at a time, with a moment in between for the scheduler to look.</summary>
    private static async Task AdvanceUntil(FakeTimeProvider time, Func<bool> condition, string what)
    {
        for (var minute = 0; minute < 60; minute++)
        {
            for (var wait = 0; wait < 10; wait++)
            {
                if (condition())
                {
                    return;
                }

                await Task.Delay(10);
            }

            time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Fail($"Waited an hour of the clock for {what}");
    }

    /// <summary>A library with one book in it, watched for new ones, with a clock that only moves when told.</summary>
    private sealed class WatchedLibrary : IDisposable
    {
        private LibraryWatch _watch;

        /// <param name="keepsSettings">Keep them in a file, for <see cref="Restart"/>.</param>
        /// <param name="lookTakes">How long each look takes, by the clock.</param>
        public WatchedLibrary(ServerConfig? config = null, bool keepsSettings = false, TimeSpan lookTakes = default)
        {
            LookTakes = lookTakes;
            Config = config ?? new ServerConfig();
            if (keepsSettings)
            {
                Config = Config with { SettingsPath = Path.Combine(Workspace.Root, "settings.json") };
            }

            Workspace.WriteSourceFile("the-hobbit.m4b");
            Export = Workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit");
            Backend = NewBackend();
            Assert.True(Backend.Settings.TryUpdate(new AppSettingsPatch
            {
                CsvPath = Export,
                SourcePath = Workspace.Source,
                DestinationPath = Workspace.Destination,
                Schedule = new SchedulePatch("changes")
            }, out var error), error?.Message);
            _watch = NewWatch();
        }

        public TempWorkspace Workspace { get; } = new();
        public SettableClock Time { get; } = new(Now);
        public ServerConfig Config { get; }
        public TestBackend Backend { get; private set; }
        public string Export { get; }
        public TimeSpan LookTakes { get; set; }

        /// <summary>What the next look waits for as well, once it has seen what there is.</summary>
        public Task? NextLookEndsAfter { get; set; }

        /// <summary>The same for the look a sort begins with, which keeps the sort going until then.</summary>
        public Task? NextLookOfSortEndsAfter { get; set; }

        /// <summary>A look has seen what there is, and still has time to take.</summary>
        public bool HasLookPending { get; set; }

        /// <summary>Where what is remembered of the files is kept.</summary>
        public string MarksPath => Config.SettingsPath + ".watched";

        public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;
        public DateTime? Due => _watch.DueUtc(Backend.Settings.Schedule);
        public WatchStatus Status => _watch.StatusFor(Backend.Settings.Schedule);

        public void AddBook(string title, string file, string content = "audio")
        {
            File.AppendAllText(Export, $"{title},Author,{file}\n");
            Workspace.WriteSourceFile($"{file}.m4b", content);
        }

        /// <summary>Another folder with books in it, one of which the export names in full.</summary>
        public string AddFolder(string name, params string[] files)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Workspace.Root, name)).FullName;
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(folder, file), "audio");
            }

            File.WriteAllText(Export, $"Title,Author,File name,File Paths\nThe Hobbit,Tolkien,the-hobbit,\nDune,Herbert,dune,{Path.Combine(folder, files[0])}\n");
            return folder;
        }

        /// <summary>Has every copy of a book fail, until the folder this returns is deleted: it is in the way of the file being written.</summary>
        public string KeepFromBeingCopied(string title) =>
            Directory.CreateDirectory(Path.Combine(Workspace.Destination, "Author", title, $"{title}.m4b.oabo-partial")).FullName;

        /// <summary>Adds a book that cannot be copied, as if it had failed often enough by now to be tried once a day.</summary>
        /// <returns>When it is to be tried again.</returns>
        public async Task<DateTime> FailUntilTriedDaily(string title)
        {
            KeepFromBeingCopied(title);
            AddBook(title, title.ToLowerInvariant());
            Assert.True(Backend.Sort.TryStartSort(RunTrigger.Scheduled, Model.SortOptions.Default, out var run));
            Assert.Equal(1, (await run).Counts.Failed);
            Backend.Settings.UpdateSchedule(state => state with { UnsortedTries = 4 });
            var due = UtcNow.AddDays(1);
            await Look(minutes: 3);
            Assert.Equal(due, Due);
            return due;
        }

        /// <summary>What is there now is what new books are told from.</summary>
        public void StartWatchingAnew()
        {
            foreach (var mode in new[] { "off", "changes" })
            {
                Assert.True(Backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch(mode) }, out _));
            }
        }

        /// <summary>Closes the app and opens it again.</summary>
        public void Restart()
        {
            Backend.Dispose();
            Backend = NewBackend();
            _watch = NewWatch();
        }

        /// <summary>Looks once a minute, as the scheduler does.</summary>
        public async Task Look(int minutes = 1)
        {
            for (var minute = 0; minute < minutes; minute++)
            {
                Time.Advance(TimeSpan.FromMinutes(1));
                var look = _watch.LookAsync(CancellationToken.None);
                while (!look.IsCompleted)
                {
                    await Task.WhenAny(look, Task.Delay(1));
                    if (HasLookPending)
                    {
                        Time.Advance(TimeSpan.FromSeconds(5));
                    }
                }

                await look;
            }
        }

        public void Dispose()
        {
            Backend.Dispose();
            Workspace.Dispose();
        }

        private TestBackend NewBackend() => new(Config, Time, new SlowScanner(Config, this));

        private LibraryWatch NewWatch() => new(Backend.Settings, Backend.Scanner, Time, NullLogger<LibraryWatch>.Instance);
    }

    /// <summary>A scanner whose looks take their time: what they find is what was there when they began.</summary>
    private sealed class SlowScanner(ServerConfig config, WatchedLibrary library) : LibraryScanner(config)
    {
        public override LibraryScan Scan(AppSettings settings)
        {
            var end = library.Time.GetTimestamp() + library.LookTakes.Ticks;
            var scan = base.Scan(settings);
            var endsAfter = library.NextLookEndsAfter;
            library.NextLookEndsAfter = null;
            if (endsAfter is null && library.Backend.Sort.IsSorting)
            {
                endsAfter = library.NextLookOfSortEndsAfter;
                library.NextLookOfSortEndsAfter = null;
            }

            while (library.HasLookPending = library.Time.GetTimestamp() < end)
            {
                Thread.Sleep(1);
            }

            endsAfter?.Wait();
            return scan;
        }
    }
}
