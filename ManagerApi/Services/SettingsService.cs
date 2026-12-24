using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>
/// Owns the settings and the schedule history: what is saved, and what is in force once the
/// server's environment has had its say.
/// </summary>
public sealed class SettingsService
{
    private readonly ServerConfig _config;
    private readonly SettingsStore _store;
    private readonly TimeProvider _time;
    private readonly SetBackClock _clock;
    private readonly object _lock = new();

    /// <summary>What the user chose. Never holds a value that came from the environment.</summary>
    private AppSettings _saved;

    private ScheduleState _schedule;

    /// <summary>Why the last save failed, or null when it worked.</summary>
    private string? _saveProblem;

    public SettingsService(ServerConfig config, SettingsStore store, TimeProvider time)
    {
        _config = config;
        _store = store;
        _time = time;
        _clock = new SetBackClock(time);

        var state = store.Load();
        _saved = state.Settings;
        _schedule = state.Schedule;
    }

    /// <summary>Raised after a change is saved, so automatic sorting can pick up a new schedule now.</summary>
    public event EventHandler? Changed;

    public ServerConfig Config => _config;

    /// <summary>
    /// Why the settings could not be saved last time, worded for the user, or null when they were.
    /// Automatic runs record their history without anyone watching, so this is how a read-only or
    /// full disk reaches the page. It says what that means: a change is refused (see
    /// <see cref="TryUpdate"/>), while the schedule's history is kept, but only until a restart.
    /// </summary>
    public string? SaveWarning
    {
        get
        {
            lock (_lock)
            {
                return _saveProblem is null
                    ? null
                    : "The settings could not be saved, so changes to them are refused until they can be, and when " +
                      $"automatic sorting last ran will be forgotten when the app restarts: {_saveProblem}";
            }
        }
    }

    /// <summary>
    /// Everything the page should warn about the settings: the environment's, what happened to a
    /// settings file that could not be read at startup, and the last failed save.
    /// </summary>
    public IReadOnlyList<string> Warnings =>
        [.. _config.Warnings, .. new[] { _store.LoadWarning, SaveWarning }.OfType<string>()];

    /// <summary>
    /// The settings in force: the saved ones, with the paths and the schedule replaced by the
    /// environment's wherever it sets them, and the environment's defaults for what nobody has picked yet.
    /// </summary>
    public AppSettings Effective
    {
        get
        {
            lock (_lock)
            {
                return Overlay(_saved);
            }
        }
    }

    /// <summary>The schedule's history as it was recorded.</summary>
    public ScheduleState Schedule
    {
        get
        {
            lock (_lock)
            {
                return _schedule;
            }
        }
    }

    /// <summary>The same as the clock has it now, to work out the next sort from (see <see cref="SetBackClock"/>).</summary>
    public ScheduleState ScheduleByClock
    {
        get
        {
            lock (_lock)
            {
                return _clock.Read(_schedule);
            }
        }
    }

    /// <summary>
    /// The options a run uses under the current settings. Shared by manual and automatic runs, so a
    /// run behaves the same whichever way it was started.
    /// </summary>
    /// <param name="comparisonMode">An update check for this run only, or null for the saved one.</param>
    public SortOptions SortOptionsFor(bool createDestination, FileComparisonMode? comparisonMode = null)
    {
        var settings = Effective;
        return new SortOptions
        {
            ComparisonMode = comparisonMode ?? settings.ComparisonMode!.Value,
            Layout = settings.FolderLayout!.Value,
            CopyCovers = settings.CopyCovers!.Value,
            WriteDetails = settings.WriteDetails!.Value,
            MaxParallelism = SortOptions.ParallelismFor(settings.CopySpeed, _config.NormalParallelism),

            // Paths set by the server are container mounts: a missing destination is a mount that was
            // forgotten or mistyped, and creating it would copy the library into the container, to be
            // lost when it is recreated (see the Dockerfile). Enforced here, not only on the page, so
            // no client can ask for it.
            CreateDestination = createDestination && !_config.PathsLocked
        };
    }

    /// <summary>Applies <paramref name="patch"/> and saves it, or refuses it with a reason for the user.</summary>
    public bool TryUpdate(AppSettingsPatch patch, out SettingsError? error)
    {
        lock (_lock)
        {
            error = Check(patch, out var next);
            if (error is not null)
            {
                return false;
            }

            var condition = Overlay(next).Schedule.Condition;
            var schedule = Overlay(_saved).Schedule.Condition == condition ? _schedule : Armed(condition);

            // Kept only once it is on disk: a change that is reported as saved but gone after a
            // restart is worse than one that is refused with the reason.
            if (!TrySave(next, schedule))
            {
                error = new SettingsError($"Could not save the settings: {_saveProblem}", null);
                return false;
            }

            _saved = next;
            _schedule = schedule;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Arms the schedule in force unless it already is: on the first start with one the environment sets,
    /// or one it has changed since. The same one as before is left alone, so restarting a container does
    /// not put off its next sort. Also notes the daily or weekly time that is waited for from now on (see
    /// <see cref="ScheduleState.WaitingForUtc"/>).
    /// </summary>
    public void EnsureArmed()
    {
        lock (_lock)
        {
            var plan = Overlay(_saved).Schedule;
            var next = _schedule;
            if (next.ArmedAtUtc is null || next.ArmedCondition != plan.Condition)
            {
                // A version that did not note the condition has only ever been told by the page, where it
                // recorded when: that is this schedule.
                var isFromOlderVersion = next is { ArmedAtUtc: not null, ArmedCondition: null } && !_config.ScheduleLocked;
                next = isFromOlderVersion ? next with { ArmedCondition = plan.Condition } : Armed(plan.Condition);
            }

            next = WithTimeWaitedFor(next);
            if (next != _schedule)
            {
                _schedule = next;
                TrySave(_saved, _schedule);
            }
        }
    }

    /// <summary><paramref name="state"/> with the daily or weekly time to wait for from now on.</summary>
    private ScheduleState WithTimeWaitedFor(ScheduleState state)
    {
        var plan = Overlay(_saved).Schedule;
        var now = _time.GetUtcNow().UtcDateTime;
        if (SortSchedule.IsAheadOf(state, now))
        {
            // Worked out by a clock that is behind it would be a guess. The one there is counts once that is put right.
            return state;
        }

        return state with
        {
            WaitingForUtc = plan.Mode is ScheduleMode.Daily or ScheduleMode.Weekly
                ? SortSchedule.SlotUtc(plan, state, now, _time.LocalTimeZone)
                : null
        };
    }

    /// <summary>
    /// The history with a new schedule set now. Attempts made under the one before are forgotten, or a
    /// failed one would have the new schedule retry it, and so sort soon after being chosen.
    /// </summary>
    private ScheduleState Armed(string condition) => _schedule with
    {
        ArmedAtUtc = _time.GetUtcNow().UtcDateTime,
        ArmedCondition = condition,
        LastAttemptUtc = null,
        WaitingForUtc = null,
        Baseline = null,
        UnsortedTries = null,
        UnsortedBooks = null
    };

    /// <summary>
    /// Settles for the clock's time once it has been behind the history for long enough. Not during a sort,
    /// which is recorded under the schedule there was when it started.
    /// </summary>
    public void AcceptSetBackClock()
    {
        lock (_lock)
        {
            if (_clock.IsRight(_schedule))
            {
                UpdateSchedule(_clock.Read);
            }
        }
    }

    /// <summary>
    /// Records a run that has just sorted the library, whoever started it: the next interval counts from it, and
    /// what the folders held just before it is no longer new.
    /// </summary>
    /// <param name="startedUtc">When the run started.</param>
    /// <param name="armedAtUtc">
    /// <see cref="ScheduleState.ArmedAtUtc"/> as it was then. When the schedule was set anew during the
    /// run, <paramref name="seen"/> is older than what it starts from, and is left out.
    /// </param>
    /// <param name="seen">What the folders held before the run, or null when that is not being watched.</param>
    /// <param name="isCanceled">
    /// It was an automatic one a person canceled. Books that came during it have had their time to settle, and
    /// would start another at once, so they are no news either (see <see cref="LibraryFingerprint.HoldsUntilNextLook"/>).
    /// </param>
    public void RecordSorted(DateTime startedUtc, DateTime? armedAtUtc, LibraryFingerprint? seen, bool isCanceled)
    {
        lock (_lock)
        {
            if (!isCanceled && seen is not null && _schedule.ArmedAtUtc == armedAtUtc &&
                _schedule.Baseline is { } known && seen.HasEmptySourceSince(known))
            {
                // The drive was away, so no book in the source was looked at. Nothing is settled by that: neither
                // what is new, nor what is still to be tried again.
                return;
            }

            var atUtc = CountsAsUtc(startedUtc);
            _clock.CountFrom(atUtc);
            UpdateSchedule(state =>
            {
                var baseline = seen is not null && state.ArmedAtUtc == armedAtUtc ? AsBaseline(seen, state.Baseline) : state.Baseline;
                return state with
                {
                    LastSuccessUtc = Latest(atUtc, state.LastSuccessUtc, state.LastAttemptUtc),
                    Baseline = isCanceled && baseline is not null ? baseline with { HoldsUntilNextLook = true } : baseline,
                    UnsortedTries = null,
                    UnsortedBooks = null
                };
            });
        }
    }

    /// <summary>
    /// Records a run that left some of the books that had arrived unsorted, whoever started it. They are tried
    /// again after a while, however little happens in the folders (see <see cref="ScheduleState.UnsortedTries"/>).
    /// </summary>
    /// <param name="armedAtUtc">As for <see cref="RecordSorted"/>. Under another schedule they are not its to try again.</param>
    /// <param name="seen">What the folders held before the run, or null when that could not be seen.</param>
    /// <param name="books">Which books they are (see <see cref="ScheduleState.UnsortedBooks"/>).</param>
    public void RecordUnsorted(RunRecord run, DateTime? armedAtUtc, LibraryFingerprint? seen, string books)
    {
        lock (_lock)
        {
            if (_schedule.ArmedAtUtc != armedAtUtc)
            {
                return;
            }

            RecordAttempt(run, armedAtUtc, run.StartedUtc ?? _time.GetUtcNow().UtcDateTime, succeeded: false);
            var known = _schedule.Baseline;
            if (seen is not null && known is not null && seen.SourcePath != known.SourcePath)
            {
                // Another source folder was chosen during the run, and there is nothing to try again in that one.
                return;
            }

            var next = seen is null ? known : AsBaseline(seen, known);
            var isSameBooks =
                run.Trigger == RunTrigger.Scheduled && _schedule.UnsortedBooks == books && known is not null && next!.HasNothingNewSince(known);
            UpdateSchedule(state => state with
            {
                Baseline = next,
                UnsortedTries = isSameBooks ? (state.UnsortedTries ?? 0) + 1 : 1,
                UnsortedBooks = books
            });
        }
    }

    /// <summary>
    /// Records how an automatic run that has just ended went, or one started by hand that did its job.
    ///
    /// The retry of one that failed is timed from now, which may be hours after it started or the slot joined it:
    /// timed from the start, it was due at once, and a person's Cancel started a whole new sort straight away.
    ///
    /// What is recorded last stays the last, also when the clock has been set back since what was there: the
    /// times then stay as they are, and count from this run (see <see cref="SetBackClock"/>).
    /// </summary>
    /// <param name="armedAtUtc">
    /// As for <see cref="RecordSorted"/>. An attempt under another schedule is not recorded as one: retrying a
    /// failure of the schedule before would have choosing one start a sort. Unless a time of the new one came
    /// while it was running, which makes it that one's attempt as well.
    /// </param>
    /// <param name="startedUtc">When the run started, or the slot joined it.</param>
    public void RecordAttempt(RunRecord run, DateTime? armedAtUtc, DateTime startedUtc, bool succeeded)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var atUtc = succeeded ? CountsAsUtc(startedUtc) : now;
            var isItsAttempt =
                _schedule.ArmedAtUtc == armedAtUtc ||
                SortSchedule.NextRunUtc(Overlay(_saved).Schedule, _clock.Read(_schedule), now, _time.LocalTimeZone) <= now;
            _clock.CountFrom(atUtc);
            UpdateSchedule(state =>
            {
                var attempt = !isItsAttempt
                    ? state.LastAttemptUtc
                    : succeeded ? Latest(atUtc, state.LastAttemptUtc) : Latest(atUtc, state.LastAttemptUtc, state.LastSuccessUtc?.AddTicks(1));
                return state with
                {
                    LastAttemptUtc = attempt,
                    LastSuccessUtc = succeeded ? Latest(atUtc, state.LastSuccessUtc, attempt) : state.LastSuccessUtc,
                    LastRun = run
                };
            });
        }
    }

    /// <summary>What a sort that has just ended counts as under the schedule there is now (see <see cref="SortSchedule.CountsAsUtc"/>).</summary>
    private DateTime CountsAsUtc(DateTime startedUtc) =>
        SortSchedule.CountsAsUtc(Overlay(_saved).Schedule, startedUtc, _time.GetUtcNow().UtcDateTime);

    private static DateTime Latest(DateTime time, params ReadOnlySpan<DateTime?> others)
    {
        foreach (var other in others)
        {
            time = other > time ? other.Value : time;
        }

        return time;
    }

    /// <summary>
    /// <paramref name="seen"/> as what the next look is compared with. Another export or source folder may have
    /// been chosen during the run, and then what was there at that moment is where watching starts from. A source
    /// that held nothing was a drive that is away, and its books are not new when it is back.
    /// </summary>
    private static LibraryFingerprint AsBaseline(LibraryFingerprint seen, LibraryFingerprint? current) =>
        current is null ? seen : seen.HasEmptySourceSince(current) ? current : seen.Remembering(current).StartingOver(current);

    /// <summary>
    /// Changes the schedule's history. Kept in memory even when it cannot be saved, or the
    /// schedule would run the same slot again; <see cref="SaveWarning"/> tells the user.
    /// </summary>
    public void UpdateSchedule(Func<ScheduleState, ScheduleState> update)
    {
        lock (_lock)
        {
            _schedule = WithTimeWaitedFor(update(_schedule));
            TrySave(_saved, _schedule);
        }
    }

    private SettingsError? Check(AppSettingsPatch patch, out AppSettings next)
    {
        var current = Overlay(_saved);
        next = _saved;

        var lockedPath =
            LockedPathChange(SortPathField.Csv, patch.CsvPath, current.CsvPath) ??
            LockedPathChange(SortPathField.Source, patch.SourcePath, current.SourcePath) ??
            LockedPathChange(SortPathField.Destination, patch.DestinationPath, current.DestinationPath);
        if (lockedPath is not null)
        {
            return lockedPath;
        }

        if (patch.CheckForUpdates is { } check && _config.CheckForUpdates is { } fixedCheck && check != fixedCheck)
        {
            return new SettingsError(
                $"Looking for new releases is set by the server's {ServerConfig.UpdatesVariable} setting and cannot be changed here.",
                "checkForUpdates");
        }

        if (CheckSchedule(patch.Schedule, current.Schedule, out var schedule) is { } scheduleError)
        {
            return scheduleError;
        }

        var layout = _saved.FolderLayout;
        if (patch.FolderLayout is not null)
        {
            // Blank is refused here, where the environment takes it as "the default": a page that sends
            // nothing readable must not quietly have the whole library moved.
            if (string.IsNullOrWhiteSpace(patch.FolderLayout) || !SortOptions.TryParseFolderLayout(patch.FolderLayout, out var picked))
            {
                var known = string.Join(", ", Enum.GetValues<FolderLayout>().Select(value => $"\"{SortOptions.ToWireValue(value)}\""));
                return new SettingsError($"Unknown folder layout \"{patch.FolderLayout}\". Use one of {known}.", "folderLayout");
            }

            layout = picked;
        }

        var comparisonMode = _saved.ComparisonMode;
        if (patch.ComparisonMode is not null)
        {
            if (!SortOptions.TryParseComparisonMode(patch.ComparisonMode, out var picked))
            {
                return new SettingsError($"Unknown update check \"{patch.ComparisonMode}\". Use \"quick\" or \"full\".", "comparisonMode");
            }

            comparisonMode = picked;
        }

        var copySpeed = current.CopySpeed;
        if (patch.CopySpeed is not null && !SortOptions.TryParseCopySpeed(patch.CopySpeed, out copySpeed))
        {
            return new SettingsError($"Unknown copy speed \"{patch.CopySpeed}\". Use \"normal\" or \"gentle\".", "copySpeed");
        }

        next = _saved with
        {
            // A locked path can only get here unchanged; the saved value is kept for when the lock goes.
            CsvPath = _config.PathsLocked ? _saved.CsvPath : Cleared(patch.CsvPath, _saved.CsvPath),
            SourcePath = _config.PathsLocked ? _saved.SourcePath : Cleared(patch.SourcePath, _saved.SourcePath),
            DestinationPath = _config.PathsLocked ? _saved.DestinationPath : Cleared(patch.DestinationPath, _saved.DestinationPath),
            FolderLayout = layout,
            ComparisonMode = comparisonMode,
            CopySpeed = copySpeed,
            CopyCovers = patch.CopyCovers ?? _saved.CopyCovers,
            WriteDetails = patch.WriteDetails ?? _saved.WriteDetails,
            Schedule = _config.ScheduleLocked ? _saved.Schedule : schedule,
            CheckForUpdates = _config.CheckForUpdates is null ? patch.CheckForUpdates ?? _saved.CheckForUpdates : _saved.CheckForUpdates,
            KeepRunningInBackground = patch.KeepRunningInBackground ?? _saved.KeepRunningInBackground,
            OpenAtLogin = patch.OpenAtLogin ?? _saved.OpenAtLogin
        };

        return CheckPaths(current, Overlay(next));
    }

    /// <summary>Reads a change to the schedule, or says why it is refused.</summary>
    /// <param name="next">The schedule with the change made.</param>
    private SettingsError? CheckSchedule(SchedulePatch? patch, SchedulePlan current, out SchedulePlan next)
    {
        next = current;
        if (patch is null)
        {
            return null;
        }

        var (mode, time, day) = (current.Mode, current.Time, current.Day);
        if (patch.Mode is not null && !SortSchedule.TryParseMode(patch.Mode, out mode))
        {
            var known = string.Join(", ", Enum.GetValues<ScheduleMode>().Select(value => $"\"{SortSchedule.Format(value)}\""));
            return Refused($"Unknown schedule \"{patch.Mode}\". Use one of {known}.");
        }

        if (patch.IntervalMinutes is { } minutes && !SortSchedule.IsValidInterval(minutes))
        {
            return Refused($"Sort at most every {SortSchedule.MinimumIntervalMinutes} minutes.");
        }

        if (patch.Time is not null && !SortSchedule.TryParseTime(patch.Time, out time))
        {
            return Refused($"\"{patch.Time}\" is not a time of day. Use a 24-hour time such as \"03:00\".");
        }

        if (patch.Day is not null && !SortSchedule.TryParseDay(patch.Day, out day))
        {
            return Refused($"\"{patch.Day}\" is not a day of the week. Use a day such as \"sunday\".");
        }

        next = new SchedulePlan { Mode = mode, IntervalMinutes = patch.IntervalMinutes ?? current.IntervalMinutes, Time = time, Day = day };
        return _config.ScheduleLocked && next != current
            ? Refused($"Automatic sorting is set by the server's {_config.ScheduleVariable} setting and cannot be changed here.")
            : null;

        static SettingsError Refused(string message) => new(message, "schedule");
    }

    /// <summary>
    /// Copying a library into itself never ends, so a source or destination that makes them overlap
    /// is refused whatever else is going on. Paths that already overlap are not checked again for
    /// other changes: a server that sets them that way would otherwise refuse every change, even
    /// turning off the automatic sorting that keeps failing because of them. Starting a sort, or
    /// turning automatic sorting on, still refuses them (see <see cref="CheckForSort"/>).
    ///
    /// While automatic sorting is on, the paths must also work right now — including a destination
    /// that exists and can be written, because an unattended run never creates it. That is only
    /// checked when the paths or the schedule change: an unplugged drive should not stop someone
    /// changing the copy speed.
    /// </summary>
    private SettingsError? CheckPaths(AppSettings current, AppSettings next)
    {
        var sourceChanged = !SettingText.Same(current.SourcePath, next.SourcePath);
        var destinationChanged = !SettingText.Same(current.DestinationPath, next.DestinationPath);
        if ((sourceChanged || destinationChanged) &&
            SortPathValidator.InspectDestination(next.SourcePath, next.DestinationPath) is
            { Code: SortPathProblemCode.DestinationInsideSource } overlap)
        {
            return OverlapError(overlap, sourceChanged, destinationChanged, next);
        }

        var pathsOrScheduleChanged =
            !SettingText.Same(current.CsvPath, next.CsvPath) ||
            sourceChanged ||
            destinationChanged ||
            current.Schedule.Condition != next.Schedule.Condition;

        if (!next.Schedule.IsOn || !pathsOrScheduleChanged)
        {
            return null;
        }

        return CheckForSort(next, createDestination: false) is { } problem ? ToError(problem) : null;
    }

    /// <summary>
    /// The check every sort's paths must pass, worded for where it has to be fixed (see
    /// <see cref="ServerConfig.Explain"/>): a start, and turning automatic sorting on, which an
    /// unattended run relies on. Null when a sort can go ahead.
    /// </summary>
    public SortPathProblem? CheckForSort(AppSettings settings, bool createDestination)
    {
        // A sort from the settings reads the export, so it is checked even when none is set; the
        // validator skips a null path, which is for the sorter, handed the books instead of the file.
        var problem = SortPathValidator.Validate(settings.CsvPath ?? "", settings.SourcePath, settings.DestinationPath, createDestination);
        return problem is null ? null : _config.Explain(problem);
    }

    /// <summary>
    /// What an unattended run checks on top of <see cref="CheckForSort"/>: that a destination a
    /// finished sort marked still holds its marker. Otherwise an unmounted drive's empty stand-in
    /// passes every other check, and nobody is there to see the whole library copied onto the
    /// system disk. Null when a sort can go ahead.
    /// </summary>
    public SortPathProblem? CheckUnattended(AppSettings settings)
    {
        var marked = Schedule.MarkedDestinationPath;
        if (marked is null || !SettingText.Same(marked, settings.DestinationPath))
        {
            return null;
        }

        return SortPathValidator.InspectMarker(settings.DestinationPath!) is { } problem ? _config.Explain(problem) : null;
    }

    /// <summary>Remembers that a finished sort marked <paramref name="destinationPath"/> (see <see cref="CheckUnattended"/>).</summary>
    public void RecordMarkedDestination(string destinationPath)
    {
        if (!SettingText.Same(Schedule.MarkedDestinationPath, destinationPath))
        {
            UpdateSchedule(state => state with { MarkedDestinationPath = SettingText.Normalize(destinationPath) });
        }
    }

    /// <summary>
    /// Refuses a source and destination that overlap under the folder the person just picked, and
    /// names it: blaming the destination they never touched for the source they just chose sends
    /// them to fix the wrong one, while the folder they picked vanishes without a word.
    /// </summary>
    private static SettingsError OverlapError(SortPathProblem overlap, bool sourceChanged, bool destinationChanged, AppSettings next)
    {
        return sourceChanged && !destinationChanged
            ? new SettingsError(
                $"The source folder cannot be the destination folder or a folder that holds it: {next.SourcePath}",
                RunErrors.Field(SortPathField.Source),
                RunErrors.Code(overlap))
            : new SettingsError($"{overlap.Message.TrimEnd('.')}: {next.DestinationPath}", RunErrors.Field(overlap.Field), RunErrors.Code(overlap));
    }

    private SettingsError? LockedPathChange(SortPathField field, string? requested, string? current)
    {
        if (!_config.PathsLocked || requested is null || SettingText.Same(requested, current))
        {
            return null;
        }

        return new SettingsError(
            $"This path is set by the server's {_config.SettingFor(field)} setting and cannot be changed here.",
            RunErrors.Field(field));
    }

    private AppSettings Overlay(AppSettings saved)
    {
        var settings = saved;
        if (_config.PathsLocked)
        {
            settings = settings with
            {
                CsvPath = _config.CsvPath,
                SourcePath = _config.SourcePath,
                DestinationPath = _config.DestinationPath
            };
        }

        return settings with
        {
            FolderLayout = saved.FolderLayout ?? _config.DefaultFolderLayout,
            ComparisonMode = saved.ComparisonMode ?? _config.DefaultComparisonMode,
            CopyCovers = saved.CopyCovers ?? _config.DefaultCopyCovers,
            WriteDetails = saved.WriteDetails ?? _config.DefaultWriteDetails,
            Schedule = _config.Schedule is { } plan ? saved.Schedule.WithConditionOf(plan) : saved.Schedule,
            CheckForUpdates = _config.CheckForUpdates ?? saved.CheckForUpdates
        };
    }

    private bool TrySave(AppSettings settings, ScheduleState schedule)
    {
        var saved = _store.TrySave(new SavedState(settings, schedule), out var problem);
        _saveProblem = problem;
        return saved;
    }

    /// <summary>A path from a patch: null leaves it as it was, blank clears it.</summary>
    private static string? Cleared(string? requested, string? saved)
    {
        return requested is null ? saved : SettingText.Normalize(requested);
    }

    private static SettingsError ToError(SortPathProblem problem) =>
        new(problem.Message, RunErrors.Field(problem.Field), RunErrors.Code(problem));
}
