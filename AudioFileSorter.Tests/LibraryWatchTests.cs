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
        var modified = File.GetLastWriteTimeUtc(library.Export);

        File.SetLastWriteTimeUtc(library.Export, modified.AddMinutes(5));
        await library.Look();
        Assert.NotNull(library.Due);

        File.SetLastWriteTimeUtc(library.Export, modified);
        await library.Look();
        Assert.Null(library.Due);
        Assert.Equal(WatchState.Waiting, library.Status.State);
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

    [Fact]
    public async Task A_book_that_arrives_during_a_sort_is_seen_after_it()
    {
        using var library = new WatchedLibrary();
        await library.Look();
        for (var i = 0; i < 300; i++)
        {
            library.Workspace.WriteSourceFile($"extra-{i}.m4b", new string('x', 100_000));
        }

        await library.Look();
        Assert.NotNull(library.Due);

        // A person did not wait for it. What was there when their sort began is taken care of.
        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out var run));
        await TestBackend.WaitUntil(() => library.Backend.Sort.GetStatus().CurrentBook > 0, "the sort to be under way");
        library.Workspace.WriteSourceFile("late.m4b");
        Assert.Null((await run).Error);

        await library.Look();
        Assert.NotNull(library.Due);

        Assert.True(library.Backend.Sort.TryStartSort(RunTrigger.Manual, Model.SortOptions.Default, out run));
        await run;
        await library.Look();
        Assert.Null(library.Due);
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
        private readonly LibraryWatch _watch;

        public WatchedLibrary()
        {
            Workspace.WriteSourceFile("the-hobbit.m4b");
            Export = Workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit");
            Backend = new TestBackend(new ServerConfig(), Time);
            Assert.True(Backend.Settings.TryUpdate(new AppSettingsPatch
            {
                CsvPath = Export,
                SourcePath = Workspace.Source,
                DestinationPath = Workspace.Destination,
                Schedule = new SchedulePatch("changes")
            }, out var error), error?.Message);
            _watch = new LibraryWatch(Backend.Settings, Backend.Scanner, Time, NullLogger<LibraryWatch>.Instance);
        }

        public TempWorkspace Workspace { get; } = new();
        public FakeTimeProvider Time { get; } = new(Now);
        public TestBackend Backend { get; }
        public string Export { get; }

        public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;
        public DateTime? Due => _watch.DueUtc(Backend.Settings.Schedule);
        public WatchStatus Status => _watch.StatusFor(Backend.Settings.Schedule);

        public void AddBook(string title, string file)
        {
            File.AppendAllText(Export, $"{title},Author,{file}\n");
            Workspace.WriteSourceFile($"{file}.m4b");
        }

        /// <summary>Looks once a minute, as the scheduler does.</summary>
        public async Task Look(int minutes = 1)
        {
            for (var minute = 0; minute < minutes; minute++)
            {
                Time.Advance(TimeSpan.FromMinutes(1));
                await _watch.LookAsync(CancellationToken.None);
            }
        }

        public void Dispose()
        {
            Backend.Dispose();
            Workspace.Dispose();
        }
    }
}
