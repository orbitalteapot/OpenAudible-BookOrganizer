using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AudioFileSorter.Model;
using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

public class SettingsServiceTests
{
    [Fact]
    public void Settings_are_saved_and_read_back_after_a_restart()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };

        using (var first = new TestBackend(config))
        {
            Assert.True(first.Settings.TryUpdate(new AppSettingsPatch
            {
                SourcePath = workspace.Source,
                ComparisonMode = "full",
                CopySpeed = "gentle",
                KeepRunningInBackground = true
            }, out var error), error?.Message);
        }

        using var restarted = new TestBackend(config);
        var settings = restarted.Settings.Effective;

        Assert.Equal(workspace.Source, settings.SourcePath);
        Assert.Equal(FileComparisonMode.Full, settings.ComparisonMode);
        Assert.Equal(CopySpeed.Gentle, settings.CopySpeed);
        Assert.True(settings.KeepRunningInBackground);
        Assert.False(File.Exists(config.SettingsPath + ".tmp"));
    }

    [Fact]
    public void The_settings_file_is_versioned_and_spells_choices_as_words()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        using var backend = new TestBackend(config);

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));

        var file = JsonNode.Parse(File.ReadAllText(config.SettingsPath!))!;
        Assert.Equal(1, file["version"]!.GetValue<int>());
        Assert.Equal("gentle", file["settings"]!["copySpeed"]!.GetValue<string>());
        // Nobody picked an update check, so none is saved and COMPARISON_MODE keeps deciding.
        Assert.Null(file["settings"]!["comparisonMode"]);
        Assert.NotNull(file["schedule"]);
    }

    [Fact]
    public void A_value_in_the_file_that_makes_no_sense_falls_back_on_its_own()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, """
            { "version": 1,
              "settings": { "sourcePath": "/books", "comparisonMode": "thorough", "copySpeed": "gentle", "scheduleIntervalMinutes": 5 },
              "schedule": { "lastAttemptUtc": "2026-01-01T00:00:00Z" } }
            """);

        var state = new SettingsStore(path, NullLogger<SettingsStore>.Instance).Load();

        Assert.Equal("/books", state.Settings.SourcePath);
        Assert.Null(state.Settings.ComparisonMode);
        Assert.Equal(CopySpeed.Gentle, state.Settings.CopySpeed);
        Assert.Equal(new SchedulePlan(), state.Settings.Schedule);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), state.Schedule.LastAttemptUtc);
    }

    [Fact]
    public void An_unreadable_file_starts_from_the_defaults()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, "{ not json");

        var state = new SettingsStore(path, NullLogger<SettingsStore>.Instance).Load();

        Assert.Equal(new AppSettings(), state.Settings);
        Assert.Equal(new ScheduleState(), state.Schedule);
    }

    [Fact]
    public void An_unreadable_file_is_kept_aside_before_the_defaults_are_saved_and_the_page_is_told()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        const string handEdited = """{ "version": 1, "settings": { "csvPath": "/data/books.csv", }, }""";
        File.WriteAllText(config.SettingsPath, handEdited);
        using var backend = new TestBackend(config);

        // What a scheduled run does first; it used to write the defaults over the user's file.
        backend.Settings.UpdateSchedule(state => state);

        var kept = Assert.Single(Directory.GetFiles(workspace.Root, "settings.json.unreadable-*"));
        Assert.Equal(handEdited, File.ReadAllText(kept));
        Assert.Contains(
            SettingsResponse.From(backend.Settings).ServerWarnings,
            warning => warning.StartsWith("The saved settings could not be read") && warning.Contains(kept));
    }

    [Fact]
    public void An_unreadable_file_that_cannot_be_moved_aside_is_never_saved_over()
    {
        // Permission bits do not stop root, and Windows has no Unix modes to set.
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            return;
        }

        using var workspace = new TempWorkspace();
        var folder = Path.Combine(workspace.Root, "settings");
        Directory.CreateDirectory(folder);
        var config = new ServerConfig { SettingsPath = Path.Combine(folder, "settings.json") };
        File.WriteAllText(config.SettingsPath, "{ not json");
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            using var backend = new TestBackend(config);

            Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out var error));

            Assert.StartsWith("Could not save the settings: ", error!.Message);
            Assert.Equal("{ not json", File.ReadAllText(config.SettingsPath));
            Assert.Contains(
                SettingsResponse.From(backend.Settings).ServerWarnings,
                warning => warning.Contains("will not save over that file"));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("5")]
    public void A_file_that_is_not_a_settings_object_starts_from_the_defaults(string content)
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        File.WriteAllText(config.SettingsPath, content);

        // This used to throw from the constructor, and the backend never started.
        using var backend = new TestBackend(config);

        Assert.Equal(CopySpeed.Normal, backend.Settings.Effective.CopySpeed);
    }

    [Fact]
    public void A_switch_saved_as_null_does_not_throw_away_the_other_settings()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, """
            { "version": 1, "settings": { "csvPath": "/data/books.csv", "openAtLogin": null, "keepRunningInBackground": true } }
            """);

        var state = new SettingsStore(path, NullLogger<SettingsStore>.Instance).Load();

        Assert.Equal("/data/books.csv", state.Settings.CsvPath);
        Assert.False(state.Settings.OpenAtLogin);
        Assert.True(state.Settings.KeepRunningInBackground);
    }

    [Theory]
    [InlineData("\"keepRunningInBackground\": \"true\"")]
    [InlineData("\"openAtLogin\": 1")]
    [InlineData("\"scheduleIntervalMinutes\": 1440.0")]
    [InlineData("\"copySpeed\": 2")]
    public void A_setting_of_the_wrong_kind_falls_back_on_its_own_and_the_rest_is_saved_again(string mistyped)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, $$"""
            { "version": 1, "settings": { "sourcePath": "/books", "csvPath": "/x.csv", {{mistyped}} } }
            """);
        var store = new SettingsStore(path, NullLogger<SettingsStore>.Instance);

        var state = store.Load();

        // This used to throw the whole block away, and the next save wrote the defaults over the file.
        Assert.Equal("/books", state.Settings.SourcePath);
        Assert.Equal("/x.csv", state.Settings.CsvPath);
        Assert.True(store.TrySave(state, out _));
        Assert.Contains("/books", File.ReadAllText(path));
    }

    [Fact]
    public void A_settings_entry_that_is_not_an_object_is_kept_aside_and_the_page_is_told()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, """{ "version": 1, "settings": ["/books"] }""");
        var store = new SettingsStore(path, NullLogger<SettingsStore>.Instance);

        Assert.Equal(new AppSettings(), store.Load().Settings);

        Assert.Single(Directory.GetFiles(workspace.Root, "settings.json.unreadable-*"));
        Assert.StartsWith("The saved settings could not be read", store.LoadWarning);
    }

    [Theory]
    [InlineData("2026-01-01T13:00:00+01:00", true)]
    [InlineData("2026-01-01T12:00:00Z", true)]
    [InlineData("2026-01-01T12:00:00", true)]
    [InlineData("0001-01-01T00:00:00Z", false)]
    [InlineData("0001-01-01T00:00:00+14:00", false)]
    [InlineData("1969-12-31T23:59:59Z", false)]
    [InlineData("9999-12-31T23:59:59Z", false)]
    [InlineData("yesterday", false)]
    public async Task A_saved_time_is_read_as_the_moment_it_is_and_one_that_makes_no_sense_stops_nothing(string saved, bool isRead)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, $$"""
            { "settings": { "schedule": { "mode": "daily" } },
              "schedule": { "armedAtUtc": "{{saved}}", "lastAttemptUtc": "{{saved}}", "armedCondition": "daily 03:00" } }
            """);
        using var backend = new TestBackend(new ServerConfig { SettingsPath = path });

        DateTime? expected = isRead ? new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc) : null;
        Assert.Equal(expected, backend.Settings.Schedule.ArmedAtUtc);
        Assert.Equal(expected, backend.Settings.Schedule.LastAttemptUtc);

        using var scheduler = backend.CreateScheduler();
        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.False(scheduler.ExecuteTask!.IsCompleted);
        Assert.NotNull(scheduler.GetStatus().NextRunUtc);
        await scheduler.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void A_last_run_this_version_cannot_read_keeps_the_schedule_times()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, """
            { "version": 1, "settings": {},
              "schedule": { "lastAttemptUtc": "2026-01-01T00:00:00Z", "lastSuccessUtc": "2026-01-01T00:00:00Z",
                            "lastRun": { "trigger": "api" } } }
            """);

        var schedule = new SettingsStore(path, NullLogger<SettingsStore>.Instance).Load().Schedule;

        // Losing the times would put off the next automatic sort by a whole interval.
        var expected = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, schedule.LastAttemptUtc);
        Assert.Equal(expected, schedule.LastSuccessUtc);
        Assert.Null(schedule.LastRun);
    }

    [Fact]
    public void The_marked_destination_survives_a_restart()
    {
        // Forgotten, an unmounted drive's empty stand-in would pass for the library after every restart.
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        var store = new SettingsStore(path, NullLogger<SettingsStore>.Instance);
        Assert.True(store.TrySave(
            new SavedState(new AppSettings(), new ScheduleState { MarkedDestinationPath = "/destination" }), out _));

        Assert.Equal("/destination", new SettingsStore(path, NullLogger<SettingsStore>.Instance).Load().Schedule.MarkedDestinationPath);
    }

    [Fact]
    public void A_change_that_cannot_be_saved_is_refused_with_the_reason_and_not_kept()
    {
        using var workspace = new TempWorkspace();
        using var backend = WithUnwritableSettings(workspace);

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out var error));

        Assert.StartsWith("Could not save the settings: ", error!.Message);
        Assert.Equal(CopySpeed.Normal, backend.Settings.Effective.CopySpeed);

        // The page's warning says so, and which folder has to be fixed; it used to promise that
        // changes were kept until a restart.
        var warning = Assert.Single(SettingsResponse.From(backend.Settings).ServerWarnings);
        Assert.Contains("changes to them are refused", warning);
        Assert.Contains($"Check that the folder {Path.Combine(workspace.Root, "not-a-folder")} can be written", warning);
    }

    [Fact]
    public void Automatic_sorting_history_that_cannot_be_saved_is_kept_and_the_page_is_told()
    {
        using var workspace = new TempWorkspace();
        using var backend = WithUnwritableSettings(workspace);

        backend.Settings.UpdateSchedule(state => state with { LastAttemptUtc = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc) });

        // Forgetting it would run the same slot again at once.
        Assert.NotNull(backend.Settings.Schedule.LastAttemptUtc);
        Assert.Contains(
            SettingsResponse.From(backend.Settings).ServerWarnings,
            warning => warning.StartsWith("The settings could not be saved"));
    }

    [Fact]
    public void A_later_save_that_works_clears_the_warning()
    {
        using var workspace = new TempWorkspace();
        var settingsPath = Path.Combine(workspace.Root, "settings.json");
        using var backend = new TestBackend(new ServerConfig { SettingsPath = settingsPath });
        Directory.CreateDirectory(settingsPath + ".tmp");

        backend.Settings.UpdateSchedule(state => state with { LastAttemptUtc = DateTime.UtcNow });
        Assert.NotNull(backend.Settings.SaveWarning);

        Directory.Delete(settingsPath + ".tmp");
        backend.Settings.UpdateSchedule(state => state with { LastSuccessUtc = DateTime.UtcNow });
        Assert.Null(backend.Settings.SaveWarning);
    }

    [Fact]
    public void Comparison_mode_from_the_environment_still_applies_after_other_settings_were_saved()
    {
        using var workspace = new TempWorkspace();
        var settingsPath = Path.Combine(workspace.Root, "settings.json");

        using (var first = new TestBackend(new ServerConfig { SettingsPath = settingsPath, DefaultComparisonMode = FileComparisonMode.Quick }))
        {
            // An automatic run's history is saved without anyone picking an update check.
            first.Settings.UpdateSchedule(state => state with { LastAttemptUtc = DateTime.UtcNow });
        }

        using var restarted = new TestBackend(new ServerConfig { SettingsPath = settingsPath, DefaultComparisonMode = FileComparisonMode.Full });

        Assert.Equal(FileComparisonMode.Full, restarted.Settings.Effective.ComparisonMode);
    }

    [Fact]
    public void Comparison_mode_from_the_environment_is_only_the_first_run_default()
    {
        using var backend = new TestBackend(new ServerConfig { DefaultComparisonMode = FileComparisonMode.Full });

        Assert.Equal(FileComparisonMode.Full, backend.Settings.Effective.ComparisonMode);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { ComparisonMode = "quick" }, out _));
        Assert.Equal(FileComparisonMode.Quick, backend.Settings.Effective.ComparisonMode);
    }

    [Fact]
    public void Paths_and_interval_from_the_environment_are_in_force_but_never_saved()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig
        {
            CsvPath = "/data/books.csv",
            SourcePath = "/source",
            DestinationPath = "/destination",
            Schedule = TestBackend.Every(360),
            SettingsPath = Path.Combine(workspace.Root, "settings.json")
        };
        using var backend = new TestBackend(config);

        Assert.Equal("/source", backend.Settings.Effective.SourcePath);
        Assert.Equal(TestBackend.Every(360), backend.Settings.Effective.Schedule);

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        backend.Settings.UpdateSchedule(state => state with { LastAttemptUtc = DateTime.UtcNow });

        var saved = JsonNode.Parse(File.ReadAllText(config.SettingsPath))!["settings"]!;
        Assert.Null(saved["sourcePath"]);
        Assert.Equal("off", saved["schedule"]!["mode"]!.GetValue<string>());
        Assert.Equal("gentle", saved["copySpeed"]!.GetValue<string>());
    }

    [Fact]
    public void A_locked_path_cannot_be_changed_but_may_be_sent_unchanged()
    {
        var config = new ServerConfig { CsvPath = "/data/books.csv", SourcePath = "/source", DestinationPath = "/destination" };
        using var backend = new TestBackend(config);

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = "/elsewhere" }, out var error));
        Assert.Equal("sourcePath", error!.Field);
        Assert.Contains("SOURCE_PATH", error.Message);

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = "/source", CopySpeed = "gentle" }, out _));
    }

    [Fact]
    public void A_locked_path_is_read_the_same_way_from_the_environment_and_from_the_page()
    {
        // One rule (SettingText) for both: a padded variable must not refuse the page sending it back.
        var config = ServerConfig.FromEnvironment(Env(("SOURCE_PATH", "  /source "), ("CSV_PATH", "   ")));
        using var backend = new TestBackend(config);

        Assert.Equal("/source", config.SourcePath);
        Assert.Null(config.CsvPath);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = " /source" }, out var error), error?.Message);
    }

    [Fact]
    public void Every_change_to_the_schedule_starts_it_from_now_and_saving_it_unchanged_does_not()
    {
        using var workspace = new TempWorkspace();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        using var backend = new TestBackend(new ServerConfig(), time);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            CsvPath = workspace.WriteCsv(),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination
        }, out _));

        var changes = 0;
        backend.Settings.Changed += (_, _) => changes++;

        foreach (var patch in new[]
                 {
                     new SchedulePatch("interval", 360), new SchedulePatch(IntervalMinutes: 720), new SchedulePatch("daily", Time: "04:30"),
                     new SchedulePatch("weekly", Day: "friday"), new SchedulePatch(Day: "saturday"), new SchedulePatch(Time: "05:00"),
                     new SchedulePatch("changes"), new SchedulePatch("off"), new SchedulePatch("interval")
                 })
        {
            time.Advance(TimeSpan.FromHours(1));
            Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = patch }, out var error), error?.Message);
            Assert.Equal(time.GetUtcNow().UtcDateTime, backend.Settings.Schedule.ArmedAtUtc);
        }

        Assert.Equal(9, changes);
        Assert.Equal(
            new SchedulePlan { Mode = ScheduleMode.Interval, IntervalMinutes = 720, Time = new TimeOnly(5, 0), Day = DayOfWeek.Saturday },
            backend.Settings.Effective.Schedule);

        var armedAt = backend.Settings.Schedule.ArmedAtUtc;
        time.Advance(TimeSpan.FromHours(1));
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("interval", 720) }, out _));
        // Nor does a value that only another mode uses.
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch(Time: "06:00") }, out _));
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out _));
        Assert.Equal(armedAt, backend.Settings.Schedule.ArmedAtUtc);
    }

    [Theory]
    [InlineData("""{ "mode": "sometimes" }""")]
    [InlineData("""{ "mode": "3" }""")]
    [InlineData("""{ "time": "25:00" }""")]
    [InlineData("""{ "time": "3 pm" }""")]
    [InlineData("""{ "day": "caturday" }""")]
    [InlineData("""{ "day": "" }""")]
    public void A_schedule_that_makes_no_sense_is_refused_under_the_schedule(string patch)
    {
        using var backend = new TestBackend(new ServerConfig());

        Assert.False(backend.Settings.TryUpdate(
            new AppSettingsPatch { Schedule = JsonSerializer.Deserialize<SchedulePatch>(patch, JsonSerializerOptions.Web) }, out var error));

        Assert.Equal("schedule", error!.Field);
        Assert.Equal(new SchedulePlan(), backend.Settings.Effective.Schedule);
    }

    [Fact]
    public void A_schedule_set_by_the_server_cannot_be_changed_but_the_rest_of_it_is_remembered()
    {
        using var workspace = new TempWorkspace();
        var settingsPath = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(settingsPath, """{ "settings": { "schedule": { "mode": "daily", "intervalMinutes": 720, "time": "04:30", "day": "friday" } } }""");
        var config = ServerConfig.FromEnvironment(Env(("SORT_SCHEDULE", "changes"), ("OABO_SETTINGS_PATH", settingsPath)));
        using var backend = new TestBackend(config);

        Assert.Equal(
            new SchedulePlan { Mode = ScheduleMode.Changes, IntervalMinutes = 720, Time = new TimeOnly(4, 30), Day = DayOfWeek.Friday },
            backend.Settings.Effective.Schedule);
        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("off") }, out var error));
        Assert.Equal("schedule", error!.Field);
        Assert.Contains("SORT_SCHEDULE", error.Message);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("changes"), CopySpeed = "gentle" }, out _));

        // The person's own choice is still there for when the variable goes.
        using var freed = new TestBackend(new ServerConfig { SettingsPath = settingsPath });
        Assert.Equal(ScheduleMode.Daily, freed.Settings.Effective.Schedule.Mode);
    }

    [Fact]
    public void A_file_from_before_there_was_more_than_an_interval_keeps_its_schedule()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, """
            { "version": 1, "settings": { "sourcePath": "/books", "scheduleIntervalMinutes": 360 },
              "schedule": { "enabledAtUtc": "2026-01-01T00:00:00Z", "lastSuccessUtc": "2026-01-02T00:00:00Z", "lastAttemptUtc": "2026-01-02T00:00:00Z" } }
            """);
        using var backend = new TestBackend(new ServerConfig { SettingsPath = path });

        backend.Settings.EnsureArmed();

        Assert.Equal(TestBackend.Every(360), backend.Settings.Effective.Schedule);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), backend.Settings.Schedule.ArmedAtUtc);
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), backend.Settings.Schedule.LastSuccessUtc);

        var saved = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("interval", saved["settings"]!["schedule"]!["mode"]!.GetValue<string>());
        Assert.Null(saved["settings"]!["scheduleIntervalMinutes"]);
        Assert.Null(saved["schedule"]!["enabledAtUtc"]);
    }

    [Fact]
    public void The_new_settings_are_saved_and_read_back()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        using (var first = new TestBackend(config))
        {
            Assert.True(first.Settings.TryUpdate(
                new AppSettingsPatch { FolderLayout = "seriesTitle", CopyCovers = true, WriteDetails = true, CheckForUpdates = false }, out _));
        }

        using var restarted = new TestBackend(config);
        var options = restarted.Settings.SortOptionsFor(createDestination: false);

        Assert.Equal(FolderLayout.SeriesTitle, options.Layout);
        Assert.True(options.CopyCovers);
        Assert.True(options.WriteDetails);
        Assert.False(restarted.Settings.Effective.CheckForUpdates);
    }

    [Theory]
    [InlineData("flat")]
    [InlineData("")]
    public void An_unknown_folder_layout_is_refused(string layout)
    {
        using var backend = new TestBackend(new ServerConfig());

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { FolderLayout = layout }, out var error));

        Assert.Equal("folderLayout", error!.Field);
        Assert.Contains("bookNumberTitle", error.Message);
    }

    [Fact]
    public void The_environments_defaults_apply_until_one_is_picked_on_the_page()
    {
        var config = ServerConfig.FromEnvironment(Env(("FOLDER_LAYOUT", "AuthorTitle"), ("COPY_COVERS", "yes"), ("WRITE_DETAILS", "1")));
        using var backend = new TestBackend(config);

        Assert.Equal(FolderLayout.AuthorTitle, backend.Settings.Effective.FolderLayout);
        Assert.True(backend.Settings.Effective.CopyCovers);
        Assert.True(backend.Settings.Effective.WriteDetails);

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { FolderLayout = "bookNumber", CopyCovers = false }, out _));
        Assert.Equal(FolderLayout.BookNumber, backend.Settings.Effective.FolderLayout);
        Assert.False(backend.Settings.Effective.CopyCovers);
        Assert.True(backend.Settings.Effective.WriteDetails);
    }

    [Fact]
    public void Looking_for_releases_can_be_fixed_by_the_environment()
    {
        using var backend = new TestBackend(ServerConfig.FromEnvironment(Env(("CHECK_FOR_UPDATES", "off"))));

        Assert.False(backend.Settings.Effective.CheckForUpdates);
        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { CheckForUpdates = true }, out var error));
        Assert.Equal("checkForUpdates", error!.Field);
        Assert.True(SettingsResponse.From(backend.Settings).Locks.CheckForUpdates);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CheckForUpdates = false }, out _));
    }

    [Theory]
    [InlineData("FOLDER_LAYOUT", "flat")]
    [InlineData("COPY_COVERS", "maybe")]
    [InlineData("WRITE_DETAILS", "2")]
    [InlineData("CHECK_FOR_UPDATES", "weekly")]
    [InlineData("SORT_SCHEDULE", "hourly")]
    [InlineData("SORT_SCHEDULE", "daily 3")]
    [InlineData("SORT_SCHEDULE", "weekly 03:00")]
    [InlineData("SORT_SCHEDULE", "5m")]
    [InlineData("WEBHOOK_URL", "ftp://example.com/secret")]
    [InlineData("WEBHOOK_URL", "example.com/secret")]
    [InlineData("WEBHOOK_ON", "sometimes")]
    public void An_unreadable_variable_is_ignored_with_a_warning_that_names_it(string variable, string value)
    {
        var config = ServerConfig.FromEnvironment(Env((variable, value)));

        var warning = Assert.Single(config.Warnings);
        Assert.StartsWith(variable, warning);
        Assert.DoesNotContain("secret", warning);
        Assert.False(config.ScheduleLocked);
        Assert.Null(config.WebhookUrl);
    }

    [Theory]
    [InlineData("Europe/Olso")]
    [InlineData("europe/oslo")]
    [InlineData("CEST")]
    [InlineData("GMT+2")]
    [InlineData(" Europe/Oslo")]
    [InlineData("\"Europe/Oslo\"")]
    [InlineData("CET-1CEST,M3.5.0,M10.5.0/3")]
    [InlineData("W. Europe Standard Time")]
    [InlineData("/no/such/zone")]
    [InlineData(":")]
    public void A_time_zone_that_is_taken_for_utc_is_warned_about(string value)
    {
        // Windows does not go by TZ, and a Mac's disk does not mind capitals.
        if (OperatingSystem.IsWindows() || (OperatingSystem.IsMacOS() && value == "europe/oslo"))
        {
            return;
        }

        var warning = Assert.Single(ServerConfig.FromEnvironment(Env(("TZ", value), ("SORT_SCHEDULE", "daily 03:00"))).Warnings);

        Assert.StartsWith($"TZ=\"{value}\" was ignored", warning);
        Assert.Contains("UTC", warning);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Europe/Oslo")]
    [InlineData(":Europe/Oslo")]
    [InlineData("/usr/share/zoneinfo/Europe/Oslo")]
    [InlineData("EST5EDT")]
    [InlineData("Etc/GMT+2")]
    [InlineData("UTC")]
    [InlineData("UTC0")]
    public void A_time_zone_that_works_is_not_warned_about(string? value)
    {
        Assert.Empty(ServerConfig.FromEnvironment(Env(("TZ", value))).Warnings);
    }

    /// <summary>The real program, as .NET looks for the time zones only once. "Use a name like Europe/London" is no help here.</summary>
    [Theory]
    [InlineData("Europe/London", true)]
    [InlineData("Etc/UTC", false)]
    [InlineData("GMT", false)]
    public async Task Without_any_time_zones_on_the_computer_it_says_what_to_install(string value, bool isWarnedAbout)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var workspace = new TempWorkspace();
        using var program = Process.Start(new ProcessStartInfo("dotnet", [typeof(ServerConfig).Assembly.Location, "serve"])
        {
            Environment =
            {
                ["TZ"] = value, ["TZDIR"] = workspace.Root, ["ASPNETCORE_URLS"] = "http://127.0.0.1:0", ["CHECK_FOR_UPDATES"] = "false"
            },
            RedirectStandardOutput = true
        })!;
        var log = new List<string>();
        try
        {
            while (await program.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)) is { } line && !line.Contains("Application started"))
            {
                log.Add(line);
            }
        }
        finally
        {
            program.Kill();
        }

        Assert.NotEmpty(log);
        var warnings = log.Where(line => line.Contains("TZ=")).ToList();
        if (isWarnedAbout)
        {
            Assert.Contains("was ignored — this computer has no time zone data. Install the package tzdata.", Assert.Single(warnings));
        }
        else
        {
            Assert.Empty(warnings);
        }
    }

    [Theory]
    [InlineData("off", "off")]
    [InlineData("Changes", "changes")]
    [InlineData("6h", "interval 360")]
    [InlineData("30m", "interval 30")]
    [InlineData("1d", "interval 1440")]
    [InlineData("daily 03:00", "daily 03:00")]
    [InlineData(" Daily  3:05 ", "daily 03:05")]
    [InlineData("weekly sunday 03:00", "weekly sunday 03:00")]
    [InlineData("weekly Wed 23:59", "weekly wednesday 23:59")]
    public void Sort_schedule_takes_every_kind_of_schedule_and_fixes_it(string value, string condition)
    {
        var config = ServerConfig.FromEnvironment(Env(("SORT_SCHEDULE", value)));

        Assert.Empty(config.Warnings);
        Assert.True(config.ScheduleLocked);
        Assert.Equal(condition, config.Schedule!.Condition);
    }

    [Fact]
    public void Sort_schedule_wins_over_sort_interval_and_says_so()
    {
        var config = ServerConfig.FromEnvironment(Env(("SORT_SCHEDULE", "changes"), ("SORT_INTERVAL", "6h")));

        Assert.Equal(ScheduleMode.Changes, config.Schedule!.Mode);
        Assert.Contains("SORT_INTERVAL was ignored", Assert.Single(config.Warnings));
        Assert.Equal(TestBackend.Every(360), ServerConfig.FromEnvironment(Env(("SORT_INTERVAL", "6h"))).Schedule);
    }

    [Fact]
    public void The_password_and_the_webhooks_address_are_kept_out_of_the_log()
    {
        var config = ServerConfig.FromEnvironment(Env(
            ("OABO_PASSWORD", "hunter2 "), ("WEBHOOK_URL", "https://hooks.example.com/services/T0/secret"), ("ASPNETCORE_URLS", "http://0.0.0.0:5123")));
        var log = new RecordingLogger<ServerConfig>();

        config.Log(log);

        Assert.Equal("hunter2 ", config.Password);
        Assert.Equal("admin", config.Username);
        Assert.Contains("Password required: yes", log.Messages);
        Assert.Contains(log.Messages, message => message.Contains("hooks.example.com"));
        Assert.DoesNotContain(log.Messages, message => message.Contains("hunter2") || message.Contains("secret"));
        Assert.DoesNotContain("hunter2", config.ToString());
    }

    [Fact]
    public void A_server_others_can_reach_without_a_password_says_so_in_the_log()
    {
        var open = new RecordingLogger<ServerConfig>();
        new ServerConfig { BindUrl = "http://0.0.0.0:5123" }.Log(open);
        var local = new RecordingLogger<ServerConfig>();
        new ServerConfig().Log(local);

        // Not only the people on the network: a site one of them opens can point its own name at this server.
        Assert.Contains(open.Messages, message => message.Contains("web sites") && message.Contains("OABO_PASSWORD") && message.Contains("ALLOWED_HOSTS"));
        Assert.DoesNotContain(local.Messages, message => message.Contains("OABO_PASSWORD"));
    }

    [Fact]
    public void A_server_that_answers_to_chosen_names_only_says_which_and_no_longer_warns_of_web_sites()
    {
        var log = new RecordingLogger<ServerConfig>();
        ServerConfig.FromEnvironment(Env(("ALLOWED_HOSTS", "books.example.com,nas"), ("ASPNETCORE_URLS", "http://0.0.0.0:5123"))).Log(log);

        Assert.Contains(log.Messages, message => message.Contains("books.example.com, nas"));
        Assert.DoesNotContain(log.Messages, message => message.Contains("web sites"));
        Assert.Contains(log.Messages, message => message.Contains("OABO_PASSWORD"));
    }

    [Theory]
    [InlineData("books.example.com", "books.example.com")]
    [InlineData(" Books.Example.com. ,, nas ", "books.example.com nas")]
    [InlineData("https://books.example.com/, nas.local:5123", "books.example.com nas.local")]
    [InlineData("book_organizer,bücher.example", "book_organizer xn--bcher-kva.example")]
    [InlineData("Bu\u0308cher.example,xn--bcher-kva.example,faß.example", "xn--bcher-kva.example xn--bcher-kva.example xn--fa-hia.example")]
    [InlineData("xn--a", "xn--a")]
    public void Allowed_hosts_are_read_as_people_write_them(string value, string names)
    {
        var config = ServerConfig.FromEnvironment(Env(("ALLOWED_HOSTS", value)));

        Assert.Empty(config.Warnings);
        Assert.Equal(names.Split(' '), config.AllowedHosts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Without_allowed_hosts_no_name_is_refused(string? value)
    {
        Assert.Null(ServerConfig.FromEnvironment(Env(("ALLOWED_HOSTS", value))).AllowedHosts);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("*.example.com")]
    [InlineData("books.example.com nas.local")]
    public void An_allowed_host_that_is_no_name_is_warned_about_and_lets_nobody_else_in(string value)
    {
        var config = ServerConfig.FromEnvironment(Env(("ALLOWED_HOSTS", value)));

        Assert.StartsWith($"\"{value}\" in ALLOWED_HOSTS was ignored", Assert.Single(config.Warnings));
        Assert.Empty(config.AllowedHosts!);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("desktop")]
    [InlineData(null)]
    public void Outside_of_docker_nobody_is_told_about_containers(string? edition)
    {
        var config = ServerConfig.FromEnvironment(Env(("SOURCE_PATH", "/not/there"), ("OABO_EDITION", edition)));

        var problem = config.Explain(new SortPathProblem(
            SortPathField.Source, SortPathProblemCode.NotFound, "The source folder was not found: /not/there"));

        Assert.Equal("The source folder was not found: /not/there (set by SOURCE_PATH).", problem.Message);
        Assert.Equal("CSV_PATH is not set.", config.Explain(new SortPathProblem(SortPathField.Csv, SortPathProblemCode.NotSet, "")).Message);
    }

    [Fact]
    public void In_docker_a_folder_that_is_closed_is_a_matter_of_which_user_it_runs_as()
    {
        var config = ServerConfig.FromEnvironment(Env(("SOURCE_PATH", "/source"), ("OABO_EDITION", "docker")));

        var problem = config.Explain(new SortPathProblem(
            SortPathField.Source, SortPathProblemCode.NotReadable, "The organizer has no permission to open the source folder: /source"));

        Assert.Equal(
            "The organizer has no permission to open the source folder: /source. " +
            "Set PUID and PGID to a user and group who may open it on the host.", problem.Message);
        Assert.Equal(SortPathProblemCode.NotReadable, problem.Code);
    }

    /// <summary>The defaults would quietly stand in for settings that are there, another folder layout included.</summary>
    [Fact]
    public void Settings_in_a_folder_that_is_closed_are_not_taken_for_none()
    {
        using var workspace = new TempWorkspace();
        var folder = Directory.CreateDirectory(Path.Combine(workspace.Root, "settings")).FullName;
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, """{"settings":{"folderLayout":"authorTitle"}}""");
        using (var closed = TempWorkspace.TryClose(folder))
        {
            if (closed is null)
            {
                return;
            }

            using var backend = new TestBackend(new ServerConfig { SettingsPath = path });
            Assert.Contains(SettingsResponse.From(backend.Settings).ServerWarnings, warning => warning.Contains("could not be read"));
        }

        Assert.Equal([path], Directory.GetFiles(folder));
    }

    [Fact]
    public void A_store_that_only_reads_leaves_the_file_alone_whatever_is_in_it()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "settings.json");
        File.WriteAllText(path, "{ not json");
        var store = new SettingsStore(path, NullLogger<SettingsStore>.Instance, readOnly: true);

        Assert.Equal(new AppSettings(), store.Load().Settings);
        Assert.True(store.TrySave(new SavedState(new AppSettings { SourcePath = "/x" }, new ScheduleState()), out _));

        Assert.Equal("{ not json", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(workspace.Root));
        Assert.Contains("could not be read", store.LoadWarning);
    }

    [Fact]
    public void Automatic_sorting_cannot_be_turned_on_with_a_destination_that_is_not_there()
    {
        using var workspace = new TempWorkspace();
        var unplugged = Path.Combine(workspace.Root, "unplugged");
        using var backend = new TestBackend(new ServerConfig());
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            CsvPath = workspace.WriteCsv(),
            SourcePath = workspace.Source,
            DestinationPath = unplugged
        }, out _));

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("interval", 360) }, out var error));

        Assert.Equal("destinationPath", error!.Field);
        Assert.Equal("destinationMissing", error.Code);
        Assert.False(backend.Settings.Effective.Schedule.IsOn);
        Assert.False(Directory.Exists(unplugged));
    }

    [Fact]
    public void A_destination_inside_the_source_is_refused_even_with_automatic_sorting_off()
    {
        using var workspace = new TempWorkspace();
        using var backend = new TestBackend(new ServerConfig());

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            SourcePath = workspace.Source,
            DestinationPath = Path.Combine(workspace.Source, "sorted")
        }, out var error));

        Assert.Equal("destinationPath", error!.Field);
        Assert.Null(backend.Settings.Effective.SourcePath);
    }

    [Fact]
    public void A_source_picked_around_the_destination_is_refused_under_the_source_and_named()
    {
        using var workspace = new TempWorkspace();
        using var backend = new TestBackend(new ServerConfig());
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { DestinationPath = workspace.Destination }, out _));

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = workspace.Root }, out var error));

        // The destination was not touched, so blaming it sent people to fix the wrong folder.
        Assert.Equal("sourcePath", error!.Field);
        Assert.Contains(workspace.Root, error.Message);
        Assert.Equal(workspace.Destination, backend.Settings.Effective.DestinationPath);
    }

    [Fact]
    public void Overlapping_server_paths_do_not_block_other_changes_or_turning_automatic_sorting_off()
    {
        using var workspace = new TempWorkspace();
        var settingsPath = Path.Combine(workspace.Root, "settings.json");
        var csv = workspace.WriteCsv();
        using (var before = new TestBackend(new ServerConfig { SettingsPath = settingsPath }))
        {
            Assert.True(before.Settings.TryUpdate(new AppSettingsPatch
            {
                CsvPath = csv,
                SourcePath = workspace.Source,
                DestinationPath = workspace.Destination,
                Schedule = new SchedulePatch("interval", 360)
            }, out var saveError), saveError?.Message);
        }

        // The container's variables were changed since, so that they overlap.
        using var backend = new TestBackend(new ServerConfig
        {
            CsvPath = csv,
            SourcePath = workspace.Source,
            DestinationPath = Path.Combine(workspace.Source, "Organized"),
            SettingsPath = settingsPath
        });

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out var error), error?.Message);
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("off") }, out error), error?.Message);
        Assert.False(backend.Settings.Effective.Schedule.IsOn);

        // Turning it on again would only fail every 15 minutes.
        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch("interval", 360) }, out error));
        Assert.Equal("destinationPath", error!.Field);
    }

    [Fact]
    public void Unrelated_changes_are_saved_while_the_drive_is_unplugged()
    {
        using var workspace = new TempWorkspace();
        using var backend = new TestBackend(new ServerConfig());
        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch
        {
            CsvPath = workspace.WriteCsv(),
            SourcePath = workspace.Source,
            DestinationPath = workspace.Destination,
            Schedule = new SchedulePatch("interval", 360)
        }, out var error), error?.Message);

        Directory.Delete(workspace.Destination);

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { CopySpeed = "gentle" }, out error), error?.Message);
    }

    [Fact]
    public void Blank_paths_clear_and_omitted_ones_stay()
    {
        using var workspace = new TempWorkspace();
        using var backend = new TestBackend(new ServerConfig());
        Assert.True(backend.Settings.TryUpdate(
            new AppSettingsPatch { SourcePath = workspace.Source, DestinationPath = workspace.Destination }, out _));

        Assert.True(backend.Settings.TryUpdate(new AppSettingsPatch { SourcePath = "" }, out _));

        Assert.Null(backend.Settings.Effective.SourcePath);
        Assert.Equal(workspace.Destination, backend.Settings.Effective.DestinationPath);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    public void An_interval_below_the_minimum_is_refused(int minutes)
    {
        using var backend = new TestBackend(new ServerConfig());

        Assert.False(backend.Settings.TryUpdate(new AppSettingsPatch { Schedule = new SchedulePatch(IntervalMinutes: minutes) }, out var error));
        Assert.Equal("schedule", error!.Field);
    }

    [Fact]
    public void Server_config_listens_on_loopback_unless_told_otherwise()
    {
        Assert.Equal("http://127.0.0.1:5123", ServerConfig.FromEnvironment(_ => null).BindUrl);
        Assert.Equal(
            "http://0.0.0.0:5123",
            ServerConfig.FromEnvironment(Env(("ASPNETCORE_URLS", "http://0.0.0.0:5123"))).BindUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("off")]
    [InlineData(" ")]
    public void Sort_interval_off_or_unset_leaves_the_schedule_to_the_page(string? value)
    {
        var config = ServerConfig.FromEnvironment(Env(("SORT_INTERVAL", value)));

        Assert.False(config.ScheduleLocked);
        Assert.Empty(config.Warnings);
    }

    [Fact]
    public void An_unreadable_sort_interval_is_ignored_with_a_warning_and_does_not_lock()
    {
        var config = ServerConfig.FromEnvironment(Env(("SORT_INTERVAL", "6x")));

        Assert.False(config.ScheduleLocked);
        Assert.Contains(config.Warnings, warning => warning.StartsWith("SORT_INTERVAL=\"6x\" was ignored"));
    }

    [Fact]
    public void Any_path_variable_locks_the_paths_and_parallelism_is_read_once()
    {
        var config = ServerConfig.FromEnvironment(Env(("DESTINATION_PATH", "/destination"), ("OABO_MAX_PARALLELISM", "3")));

        Assert.True(config.PathsLocked);
        Assert.Null(config.CsvPath);
        Assert.Equal(3, config.NormalParallelism);
    }

    /// <summary>A backend whose settings file cannot be written: its folder is a file.</summary>
    private static TestBackend WithUnwritableSettings(TempWorkspace workspace)
    {
        var notAFolder = Path.Combine(workspace.Root, "not-a-folder");
        File.WriteAllText(notAFolder, "");
        return new TestBackend(new ServerConfig { SettingsPath = Path.Combine(notAFolder, "settings.json") });
    }

    [Fact]
    public void Only_a_backend_that_listens_on_this_computer_alone_counts_as_the_desktop_one()
    {
        Assert.True(new ServerConfig { BindUrl = "http://127.0.0.1:5123" }.IsLoopbackOnly);
        Assert.True(new ServerConfig { BindUrl = "http://localhost:5123;http://[::1]:5123" }.IsLoopbackOnly);
        Assert.False(new ServerConfig { BindUrl = "http://0.0.0.0:5123" }.IsLoopbackOnly);
        Assert.False(new ServerConfig { BindUrl = "http://+:5123" }.IsLoopbackOnly);
        Assert.False(new ServerConfig { BindUrl = "http://127.0.0.1:5123;http://0.0.0.0:5124" }.IsLoopbackOnly);
    }

    [Fact]
    public void The_app_that_started_the_backend_is_read_from_the_environment()
    {
        Assert.Equal(4242, ServerConfig.FromEnvironment(Env(("OABO_PARENT_PID", "4242"))).ParentProcessId);
        Assert.Null(ServerConfig.FromEnvironment(Env(("OABO_PARENT_PID", "soon"))).ParentProcessId);
        Assert.Null(ServerConfig.FromEnvironment(_ => null).ParentProcessId);
    }

    private static Func<string, string?> Env(params (string Name, string? Value)[] variables)
    {
        var map = variables.ToDictionary(v => v.Name, v => v.Value);
        return name => map.GetValueOrDefault(name);
    }
}
