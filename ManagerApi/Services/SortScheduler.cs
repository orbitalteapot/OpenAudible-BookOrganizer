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

    /// <summary>The run the schedule has started or waits for, until it has been recorded. Only the loop uses it.</summary>
    private Task? _run;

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
        var state = _settings.ScheduleByClock;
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
            isWatching ? _watch.StatusFor(_settings.Schedule) : null);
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
        while (!stoppingToken.IsCancellationRequested)
        {
            CancellationTokenSource wake;
            lock (_lock)
            {
                wake = _wake;
            }

            using (var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, wake.Token))
            {
                TimeSpan wait;
                try
                {
                    wait = await LookAsync(waitCancellation.Token);
                }
                catch (Exception ex)
                {
                    // Left alone it would stop the whole server, the page included.
                    _logger.LogError(ex, "Automatic sorting ran into an unexpected problem and goes on in a few minutes");
                    wait = MaxWait;
                }

                // A run that ends, a wake-up or a shutdown ends the wait early; either way the loop just
                // looks again. ForceYielding keeps the rest of the loop off the thread that cancelled the
                // wait, which may be a settings save holding its own lock.
                var delay = Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, _time, waitCancellation.Token);
                await (_run is null ? delay : Task.WhenAny(_run, delay))
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
                await waitCancellation.CancelAsync();
            }

            ReplaceWakeIfUsed();
        }

        // The app is closing, which has cancelled it; it still has to record that.
        if (_run is not null)
        {
            await _run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Looks whether a sort is due, and starts it when it is.</summary>
    /// <returns>How long to wait before looking again, if nothing happens before.</returns>
    private async Task<TimeSpan> LookAsync(CancellationToken cancellationToken)
    {
        if (_run is { IsCompleted: true } ended)
        {
            _run = null;
            await ended;
        }

        // A laptop that travels, or a change of the system's settings: .NET remembers the zone otherwise.
        TimeZoneInfo.ClearCachedData();

        // Before anything else: a schedule the environment has changed starts from now.
        _settings.EnsureArmed();
        if (_run is null && !_sortService.IsSorting)
        {
            _settings.AcceptSetBackClock();
        }

        // Also while a sort is running: waiting for new books may be chosen during one, and starts from what
        // is there then, not from what is there when the sort ends.
        var plan = _settings.Effective.Schedule;
        var longestWait = plan.Mode is ScheduleMode.Daily or ScheduleMode.Weekly ? SortSchedule.ZoneCheckInterval : MaxWait;
        if (plan.Mode == ScheduleMode.Changes)
        {
            await _watch.LookAsync(cancellationToken);
            longestWait = _watch.NextLook;
        }

        if (_run is not null)
        {
            return longestWait;
        }

        var now = UtcNow();
        var state = _settings.ScheduleByClock;
        var dueUtc = plan.Mode == ScheduleMode.Changes
            ? _watch.DueUtc(state)
            : SortSchedule.NextRunUtc(plan, state, now, _time.LocalTimeZone);

        // Not when the wait was called off in the meantime: the schedule may be another one by now.
        if (dueUtc <= now && !cancellationToken.IsCancellationRequested)
        {
            _run = RunAsync();
            return longestWait;
        }

        return dueUtc - now is { } untilDue && untilDue < longestWait ? untilDue : longestWait;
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
        var foundEmptySource = false;
        try
        {
            if (!_sortService.TryStartSort(RunTrigger.Scheduled, options, out var run))
            {
                // A manual sort is doing the same job, so this slot is done when that sort is: its
                // outcome, not the fact that it was running, says whether the library got sorted.
                _logger.LogInformation("Scheduled sort waits for the sort already running");
                joinedManualRun = true;
            }

            var status = await run;
            foundEmptySource = status.FoundEmptySource;
            record = RunRecord.From(status);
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
        // rest of the library would otherwise wait a whole interval. Nor did a manual sort that found the
        // source empty, its drive being away, sort the library. Nor are new books sorted while some of them
        // are not, as SortService has recorded. That goes by the schedule there is now: to one by the clock,
        // chosen meanwhile, a sort that got to the end is a sort.
        var succeeded = record.Error is null &&
                        !(joinedManualRun && record.IsCanceled) &&
                        !foundEmptySource &&
                        !(_settings.Effective.Schedule.Mode == ScheduleMode.Changes && record.LeftBooksUnsorted);

        _settings.RecordAttempt(record, armedAtUtc, startedUtc, succeeded);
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
