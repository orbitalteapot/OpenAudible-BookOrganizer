using AudioFileSorter.Model;
using ManagerApi.Services;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

public class SortScheduleTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("off", null)]
    [InlineData("0", null)]
    [InlineData("6", 360)]
    [InlineData("6h", 360)]
    [InlineData(" 12H ", 720)]
    [InlineData("30m", 30)]
    [InlineData("1d", 1440)]
    public void Interval_parses_the_spellings_documented_for_sort_interval(string? value, int? expected)
    {
        Assert.True(SortSchedule.TryParseInterval(value, out var minutes));
        Assert.Equal(expected, minutes);
    }

    [Theory]
    [InlineData("5m")]
    [InlineData("soon")]
    [InlineData("6 weeks")]
    [InlineData("-1h")]
    [InlineData("99999999999d")]
    public void Interval_rejects_what_it_cannot_read_or_would_run_too_often(string value)
    {
        Assert.False(SortSchedule.TryParseInterval(value, out _));
    }

    [Fact]
    public void A_schedule_that_is_off_or_waits_for_new_books_is_never_due_by_the_clock()
    {
        foreach (var mode in new[] { ScheduleMode.Off, ScheduleMode.Changes })
        {
            Assert.Null(SortSchedule.NextRunUtc(new SchedulePlan { Mode = mode }, Succeeded(Now.AddYears(-1)), Now, TimeZoneInfo.Utc));
        }
    }

    [Fact]
    public void A_schedule_that_has_just_been_set_waits_a_whole_interval()
    {
        Assert.Equal(Now.AddHours(6), NextRunUtc(360, new ScheduleState { ArmedAtUtc = Now }));
        // Also when the last sort was longer ago than that: it was not this schedule's to follow.
        Assert.Equal(Now.AddHours(6), NextRunUtc(360, Succeeded(Now.AddDays(-9)) with { ArmedAtUtc = Now }));
    }

    [Fact]
    public void A_schedule_that_has_just_been_set_follows_a_sort_less_than_an_interval_ago()
    {
        Assert.Equal(Now.AddHours(2), NextRunUtc(360, Succeeded(Now.AddHours(-4)) with { ArmedAtUtc = Now }));
    }

    [Fact]
    public void A_time_missed_while_the_app_was_closed_is_due_now()
    {
        Assert.True(NextRunUtc(360, new ScheduleState { ArmedAtUtc = Now.AddDays(-3) }) < Now);
        Assert.True(NextRunUtc(360, Succeeded(Now.AddDays(-2))) < Now);
        Assert.True(Daily("03:00", new ScheduleState { ArmedAtUtc = Now.AddDays(-3) }) < Now);
    }

    [Fact]
    public void After_a_success_the_next_run_is_one_interval_after_it_started()
    {
        var lastRun = Now.AddHours(-1);

        Assert.Equal(lastRun.AddHours(6), NextRunUtc(360, Succeeded(lastRun)));
    }

    [Fact]
    public void After_a_failure_the_next_run_is_a_retry_fifteen_minutes_later()
    {
        var state = Succeeded(Now.AddHours(-3)) with { LastAttemptUtc = Now.AddMinutes(-1) };

        Assert.True(SortSchedule.LastAttemptFailed(state));
        Assert.Equal(Now.AddMinutes(14), NextRunUtc(360, state));
    }

    [Fact]
    public void A_retry_never_comes_later_than_the_regular_run_would_have()
    {
        var state = Succeeded(Now.AddMinutes(-355)) with { LastAttemptUtc = Now };

        Assert.Equal(Now.AddMinutes(5), NextRunUtc(360, state));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(3 * 1440)]
    public void A_failed_regular_run_is_retried_fifteen_minutes_later_not_at_once(int minutesSinceSuccess)
    {
        var state = Succeeded(Now.AddMinutes(-minutesSinceSuccess)) with { LastAttemptUtc = Now };

        Assert.Equal(Now.AddMinutes(15), NextRunUtc(1440, state));
    }

    [Fact]
    public void A_last_run_in_the_future_after_the_clock_was_set_back_counts_as_now()
    {
        var state = Succeeded(Now.AddDays(2));

        Assert.Equal(Now.AddHours(6), NextRunUtc(360, state));
    }

    [Fact]
    public void A_failed_run_stays_failed_when_the_clock_goes_back_past_it_and_the_last_success()
    {
        var state = Succeeded(Now.AddDays(2)) with { LastAttemptUtc = Now.AddDays(3) };

        var clamped = SortSchedule.ClampToNow(state, Now);

        // Both clamped to now, the two times matched and the failure read as a success a day away.
        Assert.True(SortSchedule.LastAttemptFailed(clamped));
        Assert.Equal(Now, clamped.LastAttemptUtc);
        Assert.Equal(Now.AddMinutes(15), NextRunUtc(1440, state));
        Assert.Equal(clamped, SortSchedule.ClampToNow(clamped, Now));
    }

    [Fact]
    public void A_sort_started_by_hand_after_a_failed_attempt_makes_a_retry_unnecessary()
    {
        var state = new ScheduleState { ArmedAtUtc = Now.AddDays(-1), LastAttemptUtc = Now.AddMinutes(-10), LastSuccessUtc = Now.AddMinutes(-5) };

        Assert.False(SortSchedule.LastAttemptFailed(state));
        Assert.Equal(Now.AddMinutes(355), NextRunUtc(360, state));
        Assert.Equal(new DateTime(2026, 3, 2, 3, 0, 0, DateTimeKind.Utc), Daily("03:00", state));
    }

    [Fact]
    public void A_daily_time_comes_once_a_day_whatever_was_sorted_by_hand()
    {
        var armed = new ScheduleState { ArmedAtUtc = Now };
        var tomorrow = new DateTime(2026, 3, 2, 3, 0, 0, DateTimeKind.Utc);

        Assert.Equal(tomorrow, Daily("03:00", armed));
        Assert.Equal(Now.AddHours(1), Daily("13:00", armed));
        // Set at that very minute, it waits for the next one.
        Assert.Equal(Now.AddDays(1), Daily("12:00", armed));
        Assert.Equal(tomorrow, Daily("03:00", armed with { LastSuccessUtc = Now.AddHours(1) }));

        // Done at, or late in, the morning: not again the same day.
        Assert.Equal(tomorrow.AddDays(1), Daily("03:00", Succeeded(tomorrow) with { ArmedAtUtc = Now }, tomorrow));
        Assert.Equal(tomorrow.AddDays(1), Daily("03:00", Succeeded(tomorrow.AddHours(6)) with { ArmedAtUtc = Now }, tomorrow.AddHours(6)));
    }

    [Fact]
    public void A_weekly_time_comes_on_its_day()
    {
        // Now is Sunday noon.
        var plan = new SchedulePlan { Mode = ScheduleMode.Weekly, Day = DayOfWeek.Sunday, Time = new TimeOnly(11, 0) };
        var armed = new ScheduleState { ArmedAtUtc = Now };

        Assert.Equal(Now.AddDays(7).AddHours(-1), SortSchedule.NextRunUtc(plan, armed, Now, TimeZoneInfo.Utc));
        Assert.Equal(Now.AddHours(1), SortSchedule.NextRunUtc(plan with { Time = new TimeOnly(13, 0) }, armed, Now, TimeZoneInfo.Utc));
        Assert.Equal(Now.AddDays(6).AddHours(-1), SortSchedule.NextRunUtc(plan with { Day = DayOfWeek.Saturday }, armed, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void A_daily_time_is_the_local_one_and_the_clocks_change_around_it()
    {
        var oslo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");

        // 29 March 2026: 02:00 becomes 03:00, so 02:30 never comes, and is taken as 03:00.
        Assert.Equal(Utc(2026, 3, 28, 1, 30), NextLocal("02:30", Utc(2026, 3, 27, 12, 0)));
        Assert.Equal(Utc(2026, 3, 29, 1, 0), NextLocal("02:30", Utc(2026, 3, 28, 12, 0)));
        Assert.Equal(Utc(2026, 3, 30, 0, 30), NextLocal("02:30", Utc(2026, 3, 29, 1, 0)));

        // 25 October 2026: 03:00 becomes 02:00, so 02:30 comes twice, and only the first counts.
        Assert.Equal(Utc(2026, 10, 25, 0, 30), NextLocal("02:30", Utc(2026, 10, 24, 12, 0)));
        Assert.Equal(Utc(2026, 10, 26, 1, 30), NextLocal("02:30", Utc(2026, 10, 25, 0, 30)));

        // Behind UTC: still today there when it is tomorrow in UTC.
        var losAngeles = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        Assert.Equal(
            Utc(2026, 3, 3, 7, 0),
            SortSchedule.NextRunUtc(DailyAt("23:00"), new ScheduleState { ArmedAtUtc = Utc(2026, 3, 3, 2, 0) }, Utc(2026, 3, 3, 2, 0), losAngeles));

        DateTime? NextLocal(string timeOfDay, DateTime after) =>
            SortSchedule.NextRunUtc(DailyAt(timeOfDay), Succeeded(after), after, oslo);
    }

    [Theory]
    [MemberData(nameof(ChangesOfSchedule))]
    public async Task No_change_of_schedule_ever_starts_a_sort(string from, string to, bool hasOldHistory)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        SetSchedule(backend, from);
        if (hasOldHistory)
        {
            // Long overdue by any interval, and the last attempt failed.
            backend.Settings.UpdateSchedule(state => state with { LastSuccessUtc = Now.AddYears(-1), LastAttemptUtc = Now.AddTicks(-1) });
        }

        SetSchedule(backend, to);
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        // And once more while the scheduler is running, which it wakes up for.
        await Task.Delay(15);
        SetSchedule(backend, from);
        await Task.Delay(15);
        SetSchedule(backend, to);
        await Task.Delay(15);
        for (var look = 0; look < 4; look++)
        {
            time.Advance(TimeSpan.FromMinutes(3));
            await Task.Delay(15);
        }

        await scheduler.StopAsync(CancellationToken.None);

        Assert.Null(backend.Settings.Schedule.LastRun);
        Assert.Equal(RunState.Idle, backend.Sort.GetStatus().State);
        Assert.Empty(workspace.DestinationFiles());
    }

    public static TheoryData<string, string, bool> ChangesOfSchedule()
    {
        string[] schedules = ["off", "changes", "15m", "1d", "daily 11:59", "daily 03:00", "weekly sunday 12:00"];
        var data = new TheoryData<string, string, bool>();
        foreach (var from in schedules)
        {
            foreach (var to in schedules)
            {
                data.Add(from, to, false);
                data.Add(from, to, true);
            }
        }

        return data;
    }

    [Theory]
    [InlineData("15m", 15)]
    [InlineData("1d", 1440)]
    [InlineData("daily 13:30", 90)]
    [InlineData("daily 12:00", 1440)]
    [InlineData("weekly monday 12:00", 1440)]
    public async Task A_schedule_set_on_the_page_sorts_once_when_its_time_comes(string schedule, int minutes)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        SetSchedule(backend, schedule);
        await Task.Delay(100);
        Assert.Equal(Now.AddMinutes(minutes), scheduler.GetStatus().NextRunUtc);

        await AdvanceAndSettle(time, TimeSpan.FromMinutes(minutes - 1));
        Assert.Null(backend.Settings.Schedule.LastRun);

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastRun is not null, "the sort");
        for (var minute = 0; minute < 5; minute++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        }

        await scheduler.StopAsync(CancellationToken.None);
        var run = Assert.Single(backend.History.Runs);
        Assert.Equal(RunTrigger.Scheduled, run.Trigger);
        Assert.Equal(1, run.Counts.New);
        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now.AddMinutes(minutes), Now.AddMinutes(minutes + 2));
    }

    [Fact]
    public async Task A_schedule_the_environment_sets_waits_for_its_time_on_the_first_start_and_goes_on_after_a_restart()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        var config = new ServerConfig
        {
            CsvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination,
            Schedule = TestBackend.Every(360),
            SettingsPath = Path.Combine(workspace.Root, "settings.json")
        };

        using (var first = new TestBackend(config, time))
        {
            await RunFor(first, time, minutes: 3);
            Assert.Null(first.Settings.Schedule.LastRun);
            Assert.Equal(Now, first.Settings.Schedule.ArmedAtUtc);
        }

        // Restarted after hours, but before its time: that is still when it was.
        time.Advance(TimeSpan.FromHours(5));
        using (var restarted = new TestBackend(config, time))
        {
            await RunFor(restarted, time, minutes: 3);
            Assert.Null(restarted.Settings.Schedule.LastRun);
            Assert.Equal(Now, restarted.Settings.Schedule.ArmedAtUtc);
        }

        // The variable was changed, which is choosing a schedule: it starts from now.
        using (var changed = new TestBackend(config with { Schedule = TestBackend.Every(120) }, time))
        {
            var before = time.GetUtcNow().UtcDateTime;
            await RunFor(changed, time, minutes: 3);
            Assert.Null(changed.Settings.Schedule.LastRun);
            Assert.Equal(before, changed.Settings.Schedule.ArmedAtUtc);
        }

        // Closed over several of its times, it sorts once.
        time.Advance(TimeSpan.FromDays(2));
        using (var late = new TestBackend(config with { Schedule = TestBackend.Every(120) }, time))
        {
            await RunFor(late, time, minutes: 3);
            Assert.Single(late.History.Runs);
        }
    }

    /// <summary>As when TZ is added to a container that has been running on UTC.</summary>
    [Theory]
    [InlineData("daily 03:00", true)]
    [InlineData("daily 03:00", false)]
    [InlineData("weekly monday 03:00", true)]
    [InlineData("weekly monday 03:00", false)]
    public async Task Another_time_zone_moves_the_next_sort_and_starts_none(string schedule, bool restarts)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time, config);
        SetSchedule(backend, schedule);
        await RunFor(backend, time, minutes: 1);
        time.SetUtcNow(Utc(2026, 3, 2, 3, 0));
        await RunFor(backend, time, minutes: 2);
        Assert.Single(backend.History.Runs);

        // At 10:00 UTC, 03:00 in New York was two hours ago. Nobody was waiting for it then.
        time.SetUtcNow(Utc(2026, 3, 2, 10, 0));
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        using var second = restarts ? new TestBackend(config, time) : backend;
        using var scheduler = second.CreateScheduler();
        if (!restarts)
        {
            await scheduler.StartAsync(CancellationToken.None);
            await Task.Delay(100);
        }

        time.SetLocalTimeZone(newYork);
        var next = Utc(2026, 3, schedule.StartsWith("daily") ? 3 : 9, schedule.StartsWith("daily") ? 8 : 7, 0);
        Assert.Equal(next, scheduler.GetStatus().NextRunUtc);
        if (restarts)
        {
            await scheduler.StartAsync(CancellationToken.None);
        }

        for (var look = 0; look < 3; look++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(5));
        }

        Assert.Single(second.History.Runs);
        Assert.Equal(next, scheduler.GetStatus().NextRunUtc);
        Assert.Equal(next, second.Settings.Schedule.WaitingForUtc);
        time.SetUtcNow(next);
        await AdvanceUntil(time, () => second.History.Runs.Count == 2, "the sort at the time in New York");
        await scheduler.StopAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(20)]
    [InlineData(-20)]
    public async Task A_time_that_comes_just_after_the_time_zone_changed_is_not_skipped(int secondsBefore)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        SetSchedule(backend, "daily 10:00");

        // 10:00 in New York is 15:00 UTC, and the looks are on the half minutes.
        time.SetUtcNow(Utc(2026, 3, 1, 14, 57).AddSeconds(30));
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        for (var isChanged = false; time.GetUtcNow() < Utc(2026, 3, 1, 15, 3); await AdvanceAndSettle(time, TimeSpan.FromSeconds(10)))
        {
            if (!isChanged && time.GetUtcNow() >= Utc(2026, 3, 1, 15, 0).AddSeconds(-secondsBefore))
            {
                Assert.Empty(backend.History.Runs);
                time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
                isChanged = true;
            }
        }

        await TestBackend.WaitUntil(() => backend.History.Runs.Count == 1, "the sort at the time in New York");
        Assert.Equal(Utc(2026, 3, 2, 15, 0), scheduler.GetStatus().NextRunUtc);
        await scheduler.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_time_missed_while_the_app_was_closed_is_not_lost_when_it_opens_in_another_time_zone()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        using (var first = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time, config))
        {
            SetSchedule(first, "daily 03:00");
            await RunFor(first, time, minutes: 1);
        }

        // 04:00 UTC: an hour late there, and four hours early in New York.
        time.SetUtcNow(Utc(2026, 3, 2, 4, 0));
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        using var second = new TestBackend(config, time);
        await RunFor(second, time, minutes: 3);

        Assert.Single(second.History.Runs);
        using var scheduler = second.CreateScheduler();
        Assert.Equal(Utc(2026, 3, 2, 8, 0), scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task A_schedule_set_while_the_one_before_it_was_failing_does_not_retry_that()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteEndlessLibrary(), time);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        SetSchedule(backend, "1d");
        MakeOverdue(backend);
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Sort.GetStatus().CurrentBook > 0, "the run to start");

        // Changed during the run, which then ends badly.
        SetSchedule(backend, "daily 03:00");
        Assert.True(backend.Sort.CancelSort(appClosing: true));
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the run to be recorded");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.Null(backend.Settings.Schedule.LastAttemptUtc);
        Assert.False(scheduler.GetStatus().Retrying);
        Assert.Equal(new DateTime(2026, 3, 2, 3, 0, 0, DateTimeKind.Utc), scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task A_sort_started_by_hand_puts_off_the_next_interval()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        SetSchedule(backend, "1d");
        using var scheduler = backend.CreateScheduler();
        time.Advance(TimeSpan.FromHours(20));

        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var run));
        await run;

        Assert.Equal(Now.AddHours(44), scheduler.GetStatus().NextRunUtc);
        SetSchedule(backend, "daily 03:00");
        Assert.Equal(new DateTime(2026, 3, 3, 3, 0, 0, DateTimeKind.Utc), scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task A_run_missed_while_the_app_was_closed_starts_as_soon_as_it_opens()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 60, time: time);
        MakeOverdue(backend);
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the missed run");
        await scheduler.StopAsync(CancellationToken.None);

        var state = backend.Settings.Schedule;
        Assert.Equal(Now, state.LastAttemptUtc);
        Assert.Equal(Now, state.LastSuccessUtc);
        Assert.Equal(RunTrigger.Scheduled, state.LastRun!.Trigger);
        Assert.Equal(1, state.LastRun.Counts.New);
        Assert.Equal(["Tolkien/The Hobbit/The Hobbit.m4b"], workspace.DestinationFiles());
        Assert.True(File.Exists(Path.Combine(workspace.Destination, LibraryManifest.FileName)));
        Assert.Equal(workspace.Destination, state.MarkedDestinationPath);
    }

    [Fact]
    public async Task An_automatic_run_leaves_an_empty_stand_in_for_an_unmounted_destination_alone()
    {
        // Docker recreated the unmounted drive behind /destination as an empty folder on the system disk.
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteLargeLibrary(20), 1440, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-1)) with { MarkedDestinationPath = workspace.Destination });
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the regular run");
        await scheduler.StopAsync(CancellationToken.None);

        var status = scheduler.GetStatus();
        Assert.Equal("destinationUnmounted", status.LastRun!.ErrorCode);
        Assert.True(status.Retrying);
        Assert.Contains(LibraryManifest.FileName, status.BlockedReason);
        Assert.Empty(workspace.DestinationFiles());

        // A person who emptied it on purpose sorts once by hand, which marks it again, once they have
        // said so: Start sorting alone is refused like the automatic run.
        var refused = Assert.Throws<SortPathException>(() => backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out _));
        Assert.Equal(SortPathProblemCode.DestinationUnmounted, refused.Problem.Code);
        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var manual, confirmUnmounted: true));
        Assert.Null((await manual).Error);
        Assert.Equal(20, workspace.DestinationFiles().Length);
        Assert.Null(scheduler.GetStatus().BlockedReason);
    }

    /// <summary>With every book "not found", it would count as done until the next one, and nobody would hear of it.</summary>
    [Fact]
    public async Task An_automatic_run_that_may_not_open_the_source_has_failed_and_is_tried_again()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteLargeLibrary(3), 1440, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-1)));
        using var closed = TempWorkspace.TryClose(workspace.Source);
        if (closed is null)
        {
            return;
        }

        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the regular run");
        await scheduler.StopAsync(CancellationToken.None);

        var status = scheduler.GetStatus();
        Assert.Equal("notReadable", status.LastRun!.ErrorCode);
        Assert.True(status.Retrying);
        Assert.Contains("Set PUID and PGID", status.BlockedReason);
        Assert.Equal("notReadable", Assert.Single(backend.History.Runs).ErrorCode);
        Assert.True(WebhookNotifier.Wants(WebhookTrigger.Problems, RunStatus.Rejected(
            RunTrigger.Scheduled, SortPathValidator.ValidateSource(workspace.Source)!, Now)));

        var response = SettingsResponse.From(backend.Settings);
        Assert.Equal(new PathStatus("ok", "notReadable", "ok"), response.PathStatus);
        Assert.Contains("Set PUID and PGID", response.PathMessages.Source);
    }

    /// <summary>A drive that is not mounted leaves an empty folder in its place, in which no book is found.</summary>
    [Theory]
    [InlineData("interval")]
    [InlineData("daily")]
    [InlineData("weekly")]
    public async Task An_automatic_run_that_finds_an_empty_source_has_failed_and_is_tried_again(string mode)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("book.m4b", "audio");
        var time = new FakeTimeProvider(Now);
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        using var backend = new TestBackend(new ServerConfig(), time);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            CsvPath = workspace.WriteCsv("A Book,An Author,book"),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination,
            Schedule = new SchedulePatch(mode, 60, "13:00", "sunday")
        }, out var error), error?.Message);
        var elsewhere = workspace.Source + "-unmounted";
        Directory.Move(workspace.Source, elsewhere);
        Directory.CreateDirectory(workspace.Source);

        time.Advance(TimeSpan.FromMinutes(60));
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc is not null, "the regular run");
        var status = scheduler.GetStatus();
        Assert.Equal($"The source folder {workspace.Source} is empty. Is the drive connected?", status.LastRun!.Error);
        Assert.True(status.Retrying);
        Assert.Null(backend.Settings.Schedule.LastSuccessUtc);
        Assert.Equal(Now.AddMinutes(75), status.NextRunUtc);

        Directory.Delete(workspace.Source);
        Directory.Move(elsewhere, workspace.Source);
        time.Advance(TimeSpan.FromMinutes(14));
        await AdvanceUntil(time, () => backend.Settings.Schedule.LastRun is { Error: null }, "the retry");
        Assert.Equal(1, backend.Settings.Schedule.LastRun!.Counts.New);
        await scheduler.StopAsync(CancellationToken.None);
    }

    /// <summary>Pressing Start while the drive is still away sorts nothing, and must not end the retries.</summary>
    [Theory]
    [InlineData("interval", false)]
    [InlineData("daily", false)]
    [InlineData("weekly", false)]
    [InlineData("weekly", true)]
    public async Task A_sort_started_by_hand_that_finds_an_empty_source_leaves_the_retry_standing(string mode, bool joined)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("book.m4b", "audio");
        var time = new FakeTimeProvider(Now);
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        using var backend = new TestBackend(new ServerConfig(), time);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            CsvPath = workspace.WriteCsv("A Book,An Author,book"),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination,
            Schedule = new SchedulePatch(mode, 60, "13:00", "sunday")
        }, out var error), error?.Message);
        var elsewhere = workspace.Source + "-unmounted";
        Directory.Move(workspace.Source, elsewhere);
        Directory.CreateDirectory(workspace.Source);

        time.Advance(TimeSpan.FromMinutes(60));
        using var scheduler = backend.CreateScheduler();
        Task<RunStatus> manual;
        if (joined)
        {
            // The regular time finds a sort started by hand running, which counts for both.
            using var start = backend.HoldUpSorting();
            Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out manual));
            await scheduler.StartAsync(CancellationToken.None);
            await WaitForSlotToJoin(backend);
            start.GoOn();
        }
        else
        {
            await scheduler.StartAsync(CancellationToken.None);
            await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc is not null, "the regular run");
            time.Advance(TimeSpan.FromMinutes(5));
            Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out manual));
        }

        // The person who started it is told what it found, not that it failed.
        Assert.Null((await manual).Error);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc is not null, "the slot to be recorded");
        var status = scheduler.GetStatus();
        Assert.True(status.Retrying);
        Assert.Equal(Now.AddMinutes(75), status.NextRunUtc);

        Directory.Delete(workspace.Source);
        Directory.Move(elsewhere, workspace.Source);
        time.Advance(TimeSpan.FromMinutes(joined ? 14 : 9));
        await AdvanceUntil(time, () => backend.Settings.Schedule.LastRun is { Error: null, Counts.New: 1 }, "the retry");
        Assert.False(scheduler.GetStatus().Retrying);
        await scheduler.StopAsync(CancellationToken.None);
    }

    /// <summary>The export can name each book's file in full, and then the source folder does not matter.</summary>
    [Fact]
    public async Task An_automatic_run_with_an_empty_source_that_finds_its_books_elsewhere_is_done()
    {
        using var workspace = new TempWorkspace();
        var other = Directory.CreateDirectory(Path.Combine(workspace.Root, "other")).FullName;
        File.WriteAllText(Path.Combine(other, "dune.m4b"), "audio");
        var export = Path.Combine(workspace.Root, "export.csv");
        File.WriteAllText(export, $"Title,Author,File name,File Paths\nDune,Herbert,dune,{Path.Combine(other, "dune.m4b")}\n");
        using var backend = new TestBackend(new ServerConfig
        {
            CsvPath = export, SourcePath = workspace.Source, DestinationPath = workspace.Destination
        });

        for (var i = 0; i < 2; i++)
        {
            Assert.True(backend.Sort.TryStartSort(RunTrigger.Scheduled, SortOptions.Default, out var run));
            var result = await run;
            Assert.Null(result.Error);
            Assert.Equal(0, result.Counts.NotFound);
        }
    }

    [Fact]
    public async Task An_automatic_run_sorts_into_a_destination_chosen_since_the_last_one_was_marked()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 1440, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-1)) with { MarkedDestinationPath = workspace.Root });
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the regular run");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.Null(backend.Settings.Schedule.LastRun!.Error);
        Assert.Equal(["Tolkien/The Hobbit/The Hobbit.m4b"], workspace.DestinationFiles());
        Assert.Equal(workspace.Destination, backend.Settings.Schedule.MarkedDestinationPath);
    }

    [Fact]
    public async Task The_next_run_comes_one_interval_after_the_last()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 60, time: time);
        MakeOverdue(backend);
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the first run");

        await AdvanceAndSettle(time, TimeSpan.FromMinutes(59));
        Assert.Equal(Now, backend.Settings.Schedule.LastAttemptUtc);

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastAttemptUtc > Now, "the second run");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now.AddMinutes(60), Now.AddMinutes(62));
        Assert.Equal(1, backend.Settings.Schedule.LastRun!.Counts.UpToDate);
    }

    [Fact]
    public async Task A_failed_run_is_retried_after_fifteen_minutes_and_never_creates_the_destination()
    {
        using var workspace = new TempWorkspace();
        var unplugged = Path.Combine(workspace.Root, "unplugged");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(
            workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 360, destination: unplugged, time: time);
        MakeOverdue(backend);
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the first attempt");

        var status = scheduler.GetStatus();
        Assert.Equal("destinationMissing", status.LastRun!.ErrorCode);
        Assert.True(status.Retrying);
        Assert.Equal(Now.AddMinutes(15), status.NextRunUtc);
        Assert.True(backend.Settings.Schedule.LastSuccessUtc < Now);
        Assert.False(Directory.Exists(unplugged));

        await AdvanceAndSettle(time, TimeSpan.FromMinutes(14));
        Assert.Equal(Now, backend.Settings.Schedule.LastAttemptUtc);

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastAttemptUtc > Now, "the retry");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now.AddMinutes(15), Now.AddMinutes(17));
        Assert.False(Directory.Exists(unplugged));
    }

    [Fact]
    public async Task A_failed_regular_run_is_tried_once_until_fifteen_minutes_pass()
    {
        using var workspace = new TempWorkspace();
        var unplugged = Path.Combine(workspace.Root, "unplugged");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(
            workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 1440, destination: unplugged, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-1)));
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastAttemptUtc == Now, "the regular run");

        // Lets the scheduler start its wait first: a wait worked out before the jump but started after
        // it would end up to five minutes late.
        await Task.Delay(200);

        // Due again at once, the failed run was repeated in a tight loop, so the clock moving on
        // moved the last attempt with it.
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(14));
        Assert.Equal(Now, backend.Settings.Schedule.LastAttemptUtc);
        Assert.Equal(Now.AddMinutes(15), scheduler.GetStatus().NextRunUtc);

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastAttemptUtc > Now, "the retry");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now.AddMinutes(15), Now.AddMinutes(17));
    }

    [Fact]
    public async Task Closing_the_app_cancels_a_scheduled_run_and_it_is_tried_again()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteEndlessLibrary(), 1440, time: time);
        MakeOverdue(backend);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Sort.GetStatus().CurrentBook > 0, "the run to start");

        backend.Lifetime.StopApplication();
        await scheduler.StopAsync(CancellationToken.None);

        var state = backend.Settings.Schedule;
        Assert.True(state.LastRun!.IsCanceled);
        Assert.Equal("Canceled because the app closed.", state.LastRun.Error);
        Assert.True(SortSchedule.LastAttemptFailed(state));
        Assert.False(backend.Sort.IsSorting);
    }

    [Fact]
    public async Task Stopping_a_scheduled_run_to_quit_the_desktop_app_is_tried_again()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteEndlessLibrary(), 1440, time: time);
        MakeOverdue(backend);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(() => backend.Sort.GetStatus().CurrentBook > 0, "the run to start");

        // "Stop sorting and quit": the app asks before it closes, so the backend is not stopping yet.
        Assert.True(backend.Sort.CancelSort(appClosing: true));
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the run to be recorded");
        await scheduler.StopAsync(CancellationToken.None);

        // Counted as done, the rest of the library would wait a whole interval.
        var state = backend.Settings.Schedule;
        Assert.Equal("Canceled because the app closed.", state.LastRun!.Error);
        Assert.True(SortSchedule.LastAttemptFailed(state));
        Assert.True(state.LastSuccessUtc < Now);
    }

    [Fact]
    public async Task A_run_due_during_a_manual_sort_counts_as_done_when_that_sort_finishes()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteLargeLibrary(2), 1440, time: time);
        MakeOverdue(backend);
        using var copy = backend.HoldUpCopying();
        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var manual));
        using var scheduler = backend.CreateScheduler();

        // Due at once, the scheduler finds the manual sort running and waits for it.
        await scheduler.StartAsync(CancellationToken.None);
        await WaitForSlotToJoin(backend);
        copy.GoOn();
        await manual;
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the slot to be recorded");
        await scheduler.StopAsync(CancellationToken.None);

        var state = backend.Settings.Schedule;
        Assert.Equal(RunTrigger.Manual, state.LastRun!.Trigger);
        Assert.Equal(Now, state.LastSuccessUtc);
        Assert.False(SortSchedule.LastAttemptFailed(state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_run_due_during_a_manual_sort_that_is_cut_short_is_tried_again(bool appClosing)
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteEndlessLibrary(), 1440, time: time);
        MakeOverdue(backend);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out _));
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await WaitForSlotToJoin(backend);
        Assert.True(backend.Sort.CancelSort(appClosing));
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the slot to be recorded");
        await scheduler.StopAsync(CancellationToken.None);

        // Counted as done, the rest of the library would wait a whole interval.
        var state = backend.Settings.Schedule;
        Assert.True(state.LastRun!.IsCanceled);
        Assert.True(SortSchedule.LastAttemptFailed(state));
        Assert.True(state.LastSuccessUtc < Now);
        Assert.Equal(Now.AddMinutes(15), scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task Cancelling_a_manual_sort_a_slot_joined_long_ago_does_not_start_another_at_once()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteEndlessLibrary(), 1440, time: time);
        MakeOverdue(backend);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var manual));
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await WaitForSlotToJoin(backend);

        // Half an hour into the manual sort, the person cancels it.
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.True(backend.Sort.CancelSort());
        await manual;
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the slot to be recorded");
        await Task.Delay(200);
        await scheduler.StopAsync(CancellationToken.None);

        // Timed from when the slot joined, the retry was already due and a new sort started at once.
        Assert.Equal(RunTrigger.Manual, backend.Sort.GetStatus().Trigger);
        Assert.Equal(Now.AddMinutes(30), backend.Settings.Schedule.LastAttemptUtc);
        Assert.Equal(Now.AddMinutes(45), scheduler.GetStatus().NextRunUtc);
    }

    [Theory]
    [InlineData(ScheduleMode.Interval, 10, 0)]
    [InlineData(ScheduleMode.Interval, 60, 60)]
    [InlineData(ScheduleMode.Interval, 185, 185)]
    [InlineData(ScheduleMode.Interval, -10, 0)]
    [InlineData(ScheduleMode.Daily, 10, 10)]
    [InlineData(ScheduleMode.Weekly, 185, 185)]
    [InlineData(ScheduleMode.Daily, -10, 0)]
    [InlineData(ScheduleMode.Changes, 185, 0)]
    public void The_times_that_come_during_a_sort_are_used_up_by_it(ScheduleMode mode, int minutes, int countsAs)
    {
        var plan = new SchedulePlan { Mode = mode, IntervalMinutes = 60 };

        Assert.Equal(Now.AddMinutes(countsAs), SortSchedule.CountsAsUtc(plan, Now, Now.AddMinutes(minutes)));
    }

    [Theory]
    [InlineData("15m", RunTrigger.Scheduled, true, 35, 50)]
    [InlineData("15m", RunTrigger.Scheduled, true, 5, 15)]
    [InlineData("15m", RunTrigger.Scheduled, false, 35, 50)]
    [InlineData("15m", RunTrigger.Manual, false, 35, 50)]
    [InlineData("daily 12:00", RunTrigger.Scheduled, true, 25 * 60, 48 * 60)]
    [InlineData("daily 12:00", RunTrigger.Scheduled, false, 25 * 60, 48 * 60)]
    [InlineData("daily 12:00", RunTrigger.Manual, false, 25 * 60, 48 * 60)]
    [InlineData("weekly sunday 12:00", RunTrigger.Scheduled, true, 8 * 1440, 14 * 1440)]
    public async Task A_sort_that_takes_longer_than_the_schedule_is_not_followed_by_another_at_once(
        string schedule, RunTrigger trigger, bool isCanceled, int minutes, int nextAfterMinutes)
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(Now);
        using var backend = Unlocked(workspace, workspace.WriteEndlessLibrary(isCanceled ? 300 : 200), time);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        SetSchedule(backend, schedule);
        MakeOverdue(backend);
        if (trigger == RunTrigger.Manual)
        {
            Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out _));
        }

        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await (trigger == RunTrigger.Manual
            ? WaitForSlotToJoin(backend)
            : TestBackend.WaitUntil(() => backend.Sort.GetStatus().CurrentBook > 0, "the sort to start"));

        time.Advance(TimeSpan.FromMinutes(minutes));
        Assert.True(backend.Sort.IsSorting);
        if (isCanceled)
        {
            backend.Sort.CancelSort();
        }

        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the sort to be recorded");
        await Task.Delay(300);
        Assert.False(backend.Sort.IsSorting);
        Assert.Single(backend.History.Runs);
        Assert.Equal(Now.AddMinutes(nextAfterMinutes), scheduler.GetStatus().NextRunUtc);
        await scheduler.StopAsync(CancellationToken.None);
    }

    /// <summary>Waits until the scheduler, finding the manual sort running, has joined it.</summary>
    private static Task WaitForSlotToJoin(TestBackend backend)
    {
        return TestBackend.WaitUntil(
            () => backend.SchedulerLog.Messages.Any(message => message.Contains("waits for the sort already running")),
            "the slot to join the manual sort");
    }

    [Fact]
    public async Task A_schedule_set_at_a_time_the_clock_has_since_gone_back_past_counts_from_now_once()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 1440, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-2)) with { ArmedAtUtc = Now.AddHours(1) });
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        Assert.Equal(Now.AddDays(1), scheduler.GetStatus().NextRunUtc);

        // Clamped afresh on every look, the time it was set slid along with the clock, and so did its due time.
        for (var minute = 0; minute < 4; minute++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        }

        await scheduler.StopAsync(CancellationToken.None);
        Assert.Null(backend.Settings.Schedule.LastRun);
        Assert.Equal(Now.AddDays(1), scheduler.GetStatus().NextRunUtc);

        // Not given up yet: the clock may still be put right.
        Assert.Equal(Now.AddHours(1), backend.Settings.Schedule.ArmedAtUtc);
    }

    [Fact]
    public async Task After_the_clock_is_set_back_the_next_run_still_comes_one_interval_later()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 60, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(2)));
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(200);

        // Counted as "now" afresh on every wake, the due time slid along with the clock and never came.
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(30));
        Assert.Equal(Now.AddMinutes(60), scheduler.GetStatus().NextRunUtc);
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(29));

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastRun is not null, "the run an interval later");
        await scheduler.StopAsync(CancellationToken.None);

        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now.AddMinutes(60), Now.AddMinutes(62));
    }

    [Fact]
    public async Task A_daily_sort_is_not_repeated_because_the_clock_was_wrong_for_a_moment_at_start()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var threeOClock = Utc(2026, 3, 2, 3, 0);
        var time = new SettableClock(threeOClock);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        SetSchedule(backend, "daily 03:00");
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, threeOClock));

        // A NAS without a battery for its clock, until it hears the time from the network.
        time.Set(TimeSpan.FromMinutes(-43));
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        time.Set(TimeSpan.FromMinutes(71));
        for (var look = 0; look < 3; look++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(5));
        }

        await scheduler.StopAsync(CancellationToken.None);
        Assert.Null(backend.Settings.Schedule.LastRun);
        Assert.Equal(threeOClock.AddDays(1), scheduler.GetStatus().NextRunUtc);
    }

    [Fact]
    public async Task A_clock_put_right_by_a_few_seconds_during_a_daily_sort_does_not_start_it_again()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var threeOClock = Utc(2026, 3, 2, 3, 0);
        var time = new SettableClock(threeOClock);
        using var backend = Unlocked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), time);
        SetSchedule(backend, "daily 03:00");
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, threeOClock.AddSeconds(1)));

        time.Set(TimeSpan.FromSeconds(-3));
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        await AdvanceAndSettle(time, TimeSpan.FromSeconds(3));
        for (var minute = 0; minute < 6; minute++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        }

        await scheduler.StopAsync(CancellationToken.None);
        Assert.Null(backend.Settings.Schedule.LastRun);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sorts_made_while_the_clock_is_behind_are_counted_from_as_well(bool succeeds)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var destination = Path.Combine(workspace.Root, "drive");
        var time = new FakeTimeProvider(Now);
        using var backend = TestBackend.LockedTo(
            workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 20, destination: destination, time: time);
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(2)));
        if (succeeds)
        {
            Directory.CreateDirectory(destination);
        }

        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(Now.AddMinutes(20), scheduler.GetStatus().NextRunUtc);
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(19));
        Assert.Null(backend.Settings.Schedule.LastRun);

        await AdvanceUntil(time, () => backend.Settings.Schedule.LastRun is not null, "the run");
        await Task.Delay(200);
        var ranAt = backend.Settings.Schedule.LastRun!.StartedUtc!.Value;
        Assert.Equal(!succeeds, scheduler.GetStatus().Retrying);
        Assert.InRange(scheduler.GetStatus().NextRunUtc!.Value, ranAt.AddMinutes(succeeds ? 20 : 15), ranAt.AddMinutes(succeeds ? 21 : 16));

        // Once it has stayed behind for an hour, that is what the time is.
        for (var step = 0; step < 12; step++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(5));
        }

        await scheduler.StopAsync(CancellationToken.None);
        Assert.InRange(backend.Settings.Schedule.LastAttemptUtc!.Value, Now, time.GetUtcNow().UtcDateTime);
        Assert.InRange(backend.Settings.Schedule.ArmedAtUtc!.Value, DateTime.MinValue, time.GetUtcNow().UtcDateTime);
        Assert.Equal(!succeeds, scheduler.GetStatus().Retrying);
    }

    [Fact]
    public async Task An_unexpected_error_neither_ends_automatic_sorting_nor_repeats_without_a_pause()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new BrokenClock(Now);
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), 60, time: time);
        MakeOverdue(backend);
        using var scheduler = backend.CreateScheduler();

        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        Assert.False(scheduler.ExecuteTask!.IsCompleted);
        Assert.Contains("goes on", Assert.Single(backend.SchedulerLog.Messages));

        time.IsBroken = false;
        await AdvanceAndSettle(time, TimeSpan.FromMinutes(5));
        await TestBackend.WaitUntil(() => backend.Settings.Schedule.LastRun is not null, "the run");
        await scheduler.StopAsync(CancellationToken.None);
        Assert.Null(backend.Settings.Schedule.LastRun!.Error);
    }

    private sealed class BrokenClock(DateTime now) : SettableClock(now)
    {
        public bool IsBroken { get; set; } = true;

        public override TimeZoneInfo LocalTimeZone => IsBroken ? throw new InvalidOperationException("No time zone") : base.LocalTimeZone;
    }

    [Fact]
    public async Task A_destination_that_cannot_be_written_is_one_entry_and_one_message_however_often_it_is_tried()
    {
        // Not even root can write there.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var time = new FakeTimeProvider(Now);
        using var backend = new TestBackend(
            new ServerConfig
            {
                CsvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
                SourcePath = workspace.Source,
                DestinationPath = "/proc",
                Schedule = TestBackend.Every(60),
                WebhookUrl = new Uri("https://hooks.example.com/x")
            },
            time);
        MakeOverdue(backend);
        await backend.Webhook.StartAsync(CancellationToken.None);
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        for (var look = 0; look < 10; look++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(5));
        }

        await scheduler.StopAsync(CancellationToken.None);
        await backend.Webhook.StopAsync(CancellationToken.None);
        var run = Assert.Single(backend.History.Runs);
        Assert.Equal("notWritable", run.ErrorCode);
        Assert.InRange(run.Repeats, 2, 4);
        Assert.Single(backend.WebhookCalls.Requests);
    }

    [Fact]
    public void Clamping_brings_only_the_times_in_the_future_back_to_now()
    {
        var state = new ScheduleState { ArmedAtUtc = Now.AddDays(-1), LastAttemptUtc = Now.AddHours(3), LastSuccessUtc = null };

        var clamped = SortSchedule.ClampToNow(state, Now);

        Assert.Equal(Now.AddDays(-1), clamped.ArmedAtUtc);
        Assert.Equal(Now, clamped.LastAttemptUtc);
        Assert.Null(clamped.LastSuccessUtc);
    }

    [Fact]
    public void The_schedule_says_why_it_cannot_run_naming_the_server_setting()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SourcePath = workspace.Source, DestinationPath = workspace.Destination, Schedule = TestBackend.Every(360) };
        using var backend = new TestBackend(config);
        using var scheduler = backend.CreateScheduler();

        var status = scheduler.GetStatus();

        Assert.True(status.Locked);
        Assert.Equal(360, status.IntervalMinutes);
        Assert.Equal("CSV_PATH is not set.", status.BlockedReason);
    }

    [Fact]
    public void A_missing_mount_is_explained_in_container_terms_not_as_an_unplugged_drive()
    {
        using var workspace = new TempWorkspace();
        var destination = Path.Combine(workspace.Root, "destination-not-mounted", "Audiobooks");
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            CsvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
            SourcePath = workspace.Source,
            DestinationPath = destination,
            Schedule = TestBackend.Every(360)
        };
        using var backend = new TestBackend(config);
        using var scheduler = backend.CreateScheduler();

        Assert.Equal(
            $"The destination folder {destination} was not found inside the container. Check the volume mapping for DESTINATION_PATH.",
            scheduler.GetStatus().BlockedReason);
    }

    [Fact]
    public void A_missing_subfolder_of_a_working_mount_is_not_blamed_on_the_mapping()
    {
        using var workspace = new TempWorkspace();
        var destination = Path.Combine(workspace.Destination, "Audiobooks");
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            CsvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
            SourcePath = workspace.Source,
            DestinationPath = destination,
            Schedule = TestBackend.Every(360),
            MountPointOf = folder => folder == workspace.Destination ? workspace.Destination : null
        };
        using var backend = new TestBackend(config);
        using var scheduler = backend.CreateScheduler();

        Assert.Equal(
            $"The folder Audiobooks does not exist inside {workspace.Destination}. Create it on the host (in the folder mapped to {workspace.Destination}), then try again.",
            scheduler.GetStatus().BlockedReason);
    }

    [Fact]
    public void A_missing_subfolder_of_a_plain_folder_inside_a_mount_is_blamed_on_a_drive_that_is_not_mounted()
    {
        // docker-compose.yml's layout: host /mnt bound to /destination, the NAS mounted at /mnt/nas.
        // While the NAS is down, /destination/nas is the host's empty mount point on its system disk.
        using var workspace = new TempWorkspace();
        var nas = Directory.CreateDirectory(Path.Combine(workspace.Destination, "nas")).FullName;
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            DestinationPath = Path.Combine(nas, "Audiobooks"),
            MountPointOf = folder => folder.StartsWith(workspace.Destination, StringComparison.Ordinal) ? workspace.Destination : null
        };

        Assert.Equal(
            $"The folder Audiobooks does not exist inside {nas}. If a drive or share is meant to be mounted there on the host, " +
            "it is probably not mounted right now: mount it, then try again. Otherwise create " +
            $"{Path.Combine("nas", "Audiobooks")} on the host, inside the folder mapped to {workspace.Destination}.",
            config.Explain(new SortPathProblem(SortPathField.Destination, SortPathProblemCode.DestinationMissing, "")).Message);
    }

    [Fact]
    public void A_missing_mount_under_a_folder_the_image_already_has_is_blamed_on_the_mapping()
    {
        // The image has /mnt and /media of its own, with nothing mapped to them.
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            CsvPath = "/data/books.csv",
            SourcePath = "/media/audiobooks",
            DestinationPath = "/mnt/organized",
            MountPointOf = _ => null
        };

        Assert.Equal(
            "The destination folder /mnt/organized was not found inside the container. Check the volume mapping for DESTINATION_PATH.",
            config.Explain(new SortPathProblem(SortPathField.Destination, SortPathProblemCode.DestinationMissing, "")).Message);
        Assert.Equal(
            "The source folder /media/audiobooks was not found inside the container. Check the volume mapping for SOURCE_PATH.",
            config.Explain(new SortPathProblem(SortPathField.Source, SortPathProblemCode.NotFound, "")).Message);
    }

    [Fact]
    public void A_missing_source_is_never_one_to_create()
    {
        // An empty folder made on the host would leave every book "Not found".
        using var workspace = new TempWorkspace();
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            SourcePath = Path.Combine(workspace.Source, "Books"),
            MountPointOf = folder => folder
        };

        Assert.StartsWith(
            "The source folder",
            config.Explain(new SortPathProblem(SortPathField.Source, SortPathProblemCode.NotFound, "")).Message);
    }

    /// <summary>A schedule set long ago whose last run started then.</summary>
    private static ScheduleState Succeeded(DateTime startedUtc) => new()
    {
        ArmedAtUtc = startedUtc.AddYears(-1),
        LastAttemptUtc = startedUtc,
        LastSuccessUtc = startedUtc
    };

    /// <summary>The same, for the schedule <paramref name="backend"/> has.</summary>
    private static ScheduleState WithHistory(ScheduleState state, TestBackend backend, DateTime startedUtc) => state with
    {
        ArmedAtUtc = startedUtc.AddYears(-1),
        ArmedCondition = backend.Settings.Effective.Schedule.Condition,
        LastAttemptUtc = startedUtc,
        LastSuccessUtc = startedUtc,
        WaitingForUtc = null
    };

    /// <summary>Has the backend's schedule due, as after a few days with the app closed.</summary>
    private static void MakeOverdue(TestBackend backend)
    {
        backend.Settings.UpdateSchedule(state => WithHistory(state, backend, Now.AddDays(-3)));
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static SchedulePlan DailyAt(string timeOfDay) => new() { Mode = ScheduleMode.Daily, Time = TimeOnly.Parse(timeOfDay) };

    private static DateTime? NextRunUtc(int intervalMinutes, ScheduleState state) =>
        SortSchedule.NextRunUtc(TestBackend.Every(intervalMinutes), state, Now, TimeZoneInfo.Utc);

    private static DateTime? Daily(string timeOfDay, ScheduleState state, DateTime? now = null) =>
        SortSchedule.NextRunUtc(DailyAt(timeOfDay), state, now ?? Now, TimeZoneInfo.Utc);

    /// <summary>A backend with its paths chosen on the page, whose schedule can be changed.</summary>
    private static TestBackend Unlocked(TempWorkspace workspace, string csvPath, TimeProvider time, ServerConfig? config = null)
    {
        var backend = new TestBackend(config ?? new ServerConfig(), time);
        Assert.True(backend.Settings.TryUpdate(
            new AppSettingsPatch { CsvPath = csvPath, SourcePath = workspace.Source, DestinationPath = workspace.Destination }, out var error), error?.Message);
        return backend;
    }

    private static void SetSchedule(TestBackend backend, string schedule)
    {
        Assert.True(SortSchedule.TryParsePlan(schedule, out var plan));
        var patch = new SchedulePatch(
            SortSchedule.Format(plan!.Mode), plan.IntervalMinutes, SortSchedule.Format(plan.Time), SortSchedule.Format(plan.Day));
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = patch }, out var error), error?.Message);
    }

    /// <summary>Runs the backend's scheduler while so many minutes pass.</summary>
    private static async Task RunFor(TestBackend backend, FakeTimeProvider time, int minutes)
    {
        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await TestBackend.WaitUntil(
            () => backend.Settings.Schedule.ArmedCondition == backend.Settings.Effective.Schedule.Condition, "the scheduler to start");
        for (var minute = 0; minute < minutes; minute++)
        {
            await AdvanceAndSettle(time, TimeSpan.FromMinutes(1));
        }

        await scheduler.StopAsync(CancellationToken.None);
    }

    /// <summary>Moves the fake clock on and gives the scheduler a moment to react to it.</summary>
    private static async Task AdvanceAndSettle(FakeTimeProvider time, TimeSpan by)
    {
        time.Advance(by);
        await Task.Delay(200);
    }

    /// <summary>
    /// Moves the fake clock a minute at a time until <paramref name="condition"/> holds. Stepping
    /// rather than jumping keeps the test independent of whether the scheduler had started its
    /// next wait before the clock moved. The clock then stands still for up to ten seconds, so that
    /// a sort on a busy machine does not seem to have started, or to have taken, minutes longer.
    /// </summary>
    private static async Task AdvanceUntil(FakeTimeProvider time, Func<bool> condition, string what)
    {
        for (var step = 0; step < 10 && !condition(); step++)
        {
            time.Advance(TimeSpan.FromMinutes(1));
            for (var look = 0; look < 1000 && !condition(); look++)
            {
                await Task.Delay(10);
            }
        }

        await TestBackend.WaitUntil(condition, what);
    }
}
