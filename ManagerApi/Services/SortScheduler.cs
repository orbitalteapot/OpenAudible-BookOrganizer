using AudioFileSorter;

namespace ManagerApi.Services;

/// <summary>What GET /api/schedule returns.</summary>
/// <param name="Mode">The schedule in force, with the values remembered for the other modes (see <see cref="ScheduleSettings"/>).</param>
/// <param name="Locked">Set by the server's environment, so the page may only show it.</param>
/// <param name="NextRunUtc">
/// When the next sort is due. Null when that is not up to the clock: the schedule is off, or waits for
/// new books, unless it is about to try again after a failure.
/// </param>
/// <param name="Retrying">The last attempt failed, so the next one is a retry rather than the regular run.</param>
/// <param name="BlockedReason">Why automatic sorting, although on, cannot run at the moment.</param>
/// <param name="TimeZone">The time zone daily and weekly times are in ("Europe/Oslo").</param>
/// <param name="Watch">Where waiting for new books stands, or null when that is not what the schedule does.</param>
public sealed record ScheduleStatus(
    ScheduleMode Mode,
    int IntervalMinutes,
    string Time,
    string Day,
    bool Locked,
    DateTime? NextRunUtc,
    RunRecord? LastRun,
    bool Retrying,
    string? BlockedReason,
    string TimeZone,
    WatchStatus? Watch);

/// <summary>
/// Sorts when the schedule's condition is met, and only then, with whatever the settings say when each
/// run starts. Runs go through <see cref="SortService"/> like the Sort page's, so a scheduled run and a
/// manual one can never overlap, and the page shows either with its progress and a Cancel button.
/// </summary>
public sealed class SortScheduler : BackgroundService
{
    /// <summary>
    /// The longest single wait. The timer does not count time a laptop spends asleep, so a long wait
    /// would run late by however long it slept; waking regularly and checking the wall clock again
    /// keeps a missed run to a few minutes late.
    /// </summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);

    private readonly SortService _sortService;
    private readonly SettingsService _settings;
    private readonly LibraryWatch _watch;
    private readonly RunJournal _journal;
    private readonly TimeProvider _time;
    private readonly ILogger<SortScheduler> _logger;
    private readonly object _lock = new();

    /// <summary>Cancelled when the settings change, to cut the current wait short.</summary>
    private CancellationTokenSource _wake = new();

    public SortScheduler(
        SortService sortService,
        SettingsService settings,
        LibraryWatch watch,
        RunJournal journal,
        TimeProvider time,
        ILogger<SortScheduler> logger)
    {
        _sortService = sortService;
        _settings = settings;
        _watch = watch;
        _journal = journal;
        _time = time;
        _logger = logger;

        _settings.Changed += OnSettingsChanged;
    }

    public ScheduleStatus GetStatus()
    {
        var settings = _settings.Effective;
        var state = _settings.Schedule;
        var plan = ScheduleSettings.From(settings.Schedule);
        var failed = SortSchedule.LastAttemptFailed(state);

        // While waiting for new books the clock only matters for trying again, and only while those that
        // were not sorted are still there to be.
        var isWatching = settings.Schedule.Mode == ScheduleMode.Changes;
        var retryUtc = isWatching && failed ? _watch.DueUtc(state) : null;

        return new ScheduleStatus(
            plan.Mode,
            plan.IntervalMinutes,
            plan.Time,
            plan.Day,
            _settings.Config.ScheduleLocked,
            isWatching ? retryUtc : SortSchedule.NextRunUtc(settings.Schedule, state, UtcNow(), _time.LocalTimeZone),
            state.LastRun,
            isWatching ? retryUtc is not null : settings.Schedule.IsOn && failed,
            settings.Schedule.IsOn
                ? PathStatus.BlockedReason(settings, _settings.Config) ?? _settings.CheckUnattended(settings)?.Message
                : null,
            TimeZoneName(_time.LocalTimeZone),
            isWatching ? _watch.StatusFor(state) : null);
    }

    /// <summary>The name browsers know the zone by, which on Windows is not the system's own.</summary>
    private static string TimeZoneName(TimeZoneInfo zone) =>
        !zone.HasIanaId && TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var ianaId) ? ianaId : zone.Id;

    public override void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        base.Dispose();

        lock (_lock)
        {
            _wake.Dispose();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Before the first look at the schedule: one the environment has changed starts from now.
        _settings.EnsureArmed();

        while (!stoppingToken.IsCancellationRequested)
        {
            CancellationTokenSource wake;
            lock (_lock)
            {
                wake = _wake;
            }

            using (var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, wake.Token))
            {
                SaveClampedTimes(UtcNow());

                // A laptop that travels, or a change of the system's settings: .NET remembers the zone otherwise.
                TimeZoneInfo.ClearCachedData();

                var plan = _settings.Effective.Schedule;
                var longestWait = MaxWait;
                if (plan.Mode == ScheduleMode.Changes)
                {
                    await _watch.LookAsync(waitCancellation.Token);
                    longestWait = _watch.NextLook;
                }

                var now = UtcNow();
                var dueUtc = plan.Mode == ScheduleMode.Changes
                    ? _watch.DueUtc(_settings.Schedule)
                    : SortSchedule.NextRunUtc(plan, _settings.Schedule, now, _time.LocalTimeZone);

                // Not when the wait was called off in the meantime: the schedule may be another one by now.
                if (dueUtc <= now && !waitCancellation.IsCancellationRequested)
                {
                    await RunAsync();
                    continue;
                }

                var wait = dueUtc - now is { } untilDue && untilDue < longestWait ? untilDue : longestWait;

                // A wake-up or a shutdown ends the wait early; either way the loop just looks again.
                // ForceYielding keeps the rest of the loop off the thread that cancelled the wait,
                // which may be a settings save holding its own lock.
                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, _time, waitCancellation.Token)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
            }

            ReplaceWakeIfUsed();
        }
    }

    private async Task RunAsync()
    {
        var startedUtc = UtcNow();
        var armedAtUtc = _settings.Schedule.ArmedAtUtc;

        // Never creates the destination: nobody is there to notice it landing on the internal disk
        // because the drive it belongs on is unplugged.
        var options = _settings.SortOptionsFor(createDestination: false);

        RunRecord record;
        var joinedManualRun = false;
        try
        {
            if (!_sortService.TryStartSort(RunTrigger.Scheduled, options, out var run))
            {
                // A manual sort is doing the same job, so this slot is done when that sort is: its
                // outcome, not the fact that it was running, says whether the library got sorted.
                _logger.LogInformation("Scheduled sort waits for the sort already running");
                joinedManualRun = true;
            }

            record = RunRecord.From(await run);
        }
        catch (SortPathException ex)
        {
            var rejected = RunStatus.Rejected(RunTrigger.Scheduled, ex.Problem, startedUtc);
            _logger.LogWarning("{Summary}", RunSummary.Describe(rejected));
            _journal.Record(rejected);
            record = RunRecord.From(rejected);
        }

        // A run that ended with an error (including one cut short by the app closing) did not sort
        // the library, so it is tried again soon; one a person cancelled is left until next time.
        // Cancelling the manual sort this slot waited for is not declining the slot, though: the
        // rest of the library would otherwise wait a whole interval.
        var succeeded = record.Error is null && !(joinedManualRun && record.IsCanceled);

        // The retry of a joined run that fell short is timed from when it ended, which may be hours
        // after the slot joined it: timed from the slot, it was due at once, and a person's Cancel
        // started a whole new sort straight away.
        var attemptUtc = joinedManualRun && !succeeded ? UtcNow() : startedUtc;
        _settings.UpdateSchedule(state => state with
        {
            // Not when another schedule was set during the run: retrying a failure of the one before it
            // would have choosing a schedule start a sort.
            LastAttemptUtc = state.ArmedAtUtc == armedAtUtc ? attemptUtc : state.LastAttemptUtc,
            // Not back before the start of the run itself, which SortService has recorded.
            LastSuccessUtc = succeeded && !(state.LastSuccessUtc > startedUtc) ? startedUtc : state.LastSuccessUtc,
            LastRun = record
        });
    }

    /// <summary>Keeps times the clock has since gone back past, as now (see <see cref="SortSchedule.ClampToNow"/>).</summary>
    private void SaveClampedTimes(DateTime now)
    {
        var state = _settings.Schedule;
        if (SortSchedule.ClampToNow(state, now) != state)
        {
            _settings.UpdateSchedule(current => SortSchedule.ClampToNow(current, now));
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            _wake.Cancel();
        }
    }

    /// <summary>A cancelled wake-up source cannot be reset, so it is swapped for a fresh one.</summary>
    private void ReplaceWakeIfUsed()
    {
        CancellationTokenSource? used = null;
        lock (_lock)
        {
            if (_wake.IsCancellationRequested)
            {
                used = _wake;
                _wake = new CancellationTokenSource();
            }
        }

        used?.Dispose();
    }

    private DateTime UtcNow() => _time.GetUtcNow().UtcDateTime;
}
