using AudioFileSorter;

namespace ManagerApi.Services;

public enum WatchState
{
    /// <summary>Nothing has changed since the last sort.</summary>
    Waiting,

    /// <summary>Something has, and is being given time to finish.</summary>
    Settling,

    /// <summary>The export or the source folder cannot be looked at.</summary>
    Unavailable
}

/// <summary>Where waiting for new books stands.</summary>
/// <param name="LastCheckedUtc">When the folders were last looked at, or null when they have yet to be.</param>
/// <param name="ChangeSeenUtc">When the change that is being waited out was first seen.</param>
/// <param name="Message">What is in the way, worded for the user, or null when nothing is.</param>
public sealed record WatchStatus(WatchState State, DateTime? LastCheckedUtc, DateTime? ChangeSeenUtc, string? Message);

/// <summary>
/// Tells when new books have arrived: the export, or the audio, PDF or (with covers on) image files in
/// the source folder, differ from what they were at the last sort, and have been still for a while, so
/// that nothing is sorted while it is being downloaded.
///
/// What they were at the last sort is kept with the schedule's history (<see cref="ScheduleState.Baseline"/>),
/// so books that arrive while the app is closed count as well. Everything else here is only about the
/// moment: a change seen before a restart is given its time to finish again.
/// </summary>
public sealed class LibraryWatch(SettingsService settings, LibraryScanner scanner, TimeProvider time, ILogger<LibraryWatch> logger)
{
    /// <summary>How often to look.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    /// <summary>How long everything must have been still. OpenAudible downloads and converts one book after another.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a new file with nothing in it is waited for, from when it was first seen: OpenAudible makes the
    /// file first and fills it when the conversion gets that far. Not for ever, nor from the last book that
    /// arrived, as one download that failed would then hold up every other book for good.
    /// </summary>
    public static readonly TimeSpan EmptyFileWait = TimeSpan.FromHours(1);

    /// <summary>
    /// A look that takes longer is reported, instead of leaving the page with an old answer, and then waited
    /// for all the same. Only a slow share, with a large library on it, can take minutes and still get there.
    /// </summary>
    public static readonly TimeSpan AnswerLimit = TimeSpan.FromMinutes(5);

    /// <summary>A share of the time at most is spent looking: a large library on a slow share is looked at less often.</summary>
    private const int RestPerScan = 20;

    /// <summary>But never less often than this. A look can seem to take hours when the computer slept through it.</summary>
    private static readonly TimeSpan LongestRest = TimeSpan.FromMinutes(10);

    private volatile Observation _last = new(null, new WatchStatus(WatchState.Waiting, null, null, null));

    /// <summary>A look still going, on a share that is slow or has stopped answering. Another is not started on top of it.</summary>
    private Looking? _looking;

    /// <param name="Started">When it began, as <see cref="TimeProvider.GetTimestamp"/> has it.</param>
    /// <param name="Baseline">What it is to be compared with. Once a sort has moved that on, the look is older than the sort.</param>
    private sealed record Looking(Task<LibraryScan> Scan, long Started, DateTime? ArmedAtUtc, AppSettings Settings, LibraryFingerprint? Baseline);

    /// <summary>How long to wait before the next look.</summary>
    public TimeSpan NextLook { get; private set; } = PollInterval;

    /// <summary>What was found at the last look, and what the next one has to be compared with.</summary>
    /// <param name="ArmedAtUtc">The schedule it was found under. Under another one it means nothing.</param>
    /// <param name="Changed">What the folders held, when that is not what they held at the last sort.</param>
    /// <param name="StillSince">
    /// Since when they have held exactly that, as <see cref="TimeProvider.GetTimestamp"/> has it: a clock that is
    /// set meanwhile says nothing about how long a file has been still.
    /// </param>
    /// <param name="StillSinceUtc">The same as the clock has it now.</param>
    /// <param name="ReadyAtUtc">When that will have been long enough.</param>
    /// <param name="EmptySince">Since when, by the same measure, each file with nothing in it has been seen like that.</param>
    private sealed record Observation(
        DateTime? ArmedAtUtc,
        WatchStatus Status,
        LibraryFingerprint? Changed = null,
        long StillSince = 0,
        DateTime? StillSinceUtc = null,
        DateTime? ReadyAtUtc = null,
        IReadOnlyDictionary<string, long>? EmptySince = null);

    /// <summary>Where waiting stands under the schedule <paramref name="state"/> is about.</summary>
    public WatchStatus StatusFor(ScheduleState state)
    {
        var last = _last;
        return last.ArmedAtUtc == state.ArmedAtUtc ? last.Status : new WatchStatus(WatchState.Waiting, null, null, null);
    }

    /// <summary>
    /// When the change seen at the last look should be sorted, but after a failed sort not before
    /// <see cref="SortSchedule.RetryDelay"/> has passed. Without a change, when books an earlier sort left
    /// unsorted should be tried again (see <see cref="ScheduleState.UnsortedTries"/>), or null when it left none.
    /// </summary>
    /// <param name="state">The history as the clock has it (see <see cref="SettingsService.ScheduleByClock"/>).</param>
    public DateTime? DueUtc(ScheduleState state)
    {
        var last = _last;
        if (last.ArmedAtUtc != settings.Schedule.ArmedAtUtc || last.Status is { LastCheckedUtc: null } or { State: WatchState.Unavailable })
        {
            return null;
        }

        // A sort may have seen to the change since the last look, or a person who canceled one.
        if (last.ReadyAtUtc is not { } readyAt ||
            (state.Baseline is { } baseline && (baseline.HoldsUntilNextLook || last.Changed!.HasNothingNewSince(baseline))))
        {
            // A run that stopped altogether did not get as far as those books, so it is no reason to put them off.
            return state.UnsortedTries is { } tries
                ? state.LastAttemptUtc + (state.LastRun?.Error is null ? SortSchedule.RetryDelayAfter(tries) : SortSchedule.RetryDelay)
                : null;
        }

        var alreadyTried = SortSchedule.LastAttemptFailed(state) || last.StillSinceUtc <= state.LastAttemptUtc;
        return alreadyTried && state.LastAttemptUtc + SortSchedule.RetryDelay is { } retryAt && retryAt > readyAt ? retryAt : readyAt;
    }

    /// <summary>Looks at the folders and works out what that means. Only the scheduler calls this, one call at a time.</summary>
    public async Task LookAsync(CancellationToken cancellationToken)
    {
        var armedAt = settings.Schedule.ArmedAtUtc;
        var looking = Look(armedAt);
        try
        {
            var scan = await looking.Scan.WaitAsync(AnswerLimit, time, cancellationToken);

            // A sort has ended since this look began, so what it found may be from before that sort.
            while (!ReferenceEquals(settings.Schedule.Baseline, looking.Baseline))
            {
                _looking = null;
                looking = Look(armedAt);
                scan = await looking.Scan.WaitAsync(AnswerLimit, time, cancellationToken);
            }

            _looking = null;
            Take(scan, armedAt, looking.Started);
        }
        catch (TimeoutException)
        {
            // Still waited for, without a rest, to go on from what was seen before as soon as it is there. Given up,
            // or started over, a share where every look takes this long would never have its books sorted.
            var unavailable = Unavailable(armedAt, "The source folder is not answering.");
            _last = _last.ArmedAtUtc == armedAt
                ? _last with { Status = unavailable.Status with { ChangeSeenUtc = _last.Status.ChangeSeenUtc } }
                : unavailable;
            NextLook = TimeSpan.Zero;
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            // A look must not end automatic sorting, whatever it comes across.
            _looking = null;
            logger.LogError(ex, "Could not look for new books");
            _last = Unavailable(armedAt, $"The library could not be looked at: {ex.Message}");
        }

        var rest = time.GetElapsedTime(looking.Started) * RestPerScan;
        NextLook = rest < PollInterval ? PollInterval : rest < LongestRest ? rest : LongestRest;
    }

    /// <summary>The look that is still going, or a new one.</summary>
    private Looking Look(DateTime? armedAt)
    {
        // One left over from before the settings changed is about other folders, or about an earlier
        // moment, and is not waited for: choosing another folder is the way out of one that hangs.
        var current = settings.Effective;
        if (_looking is { } left && left.ArmedAtUtc == armedAt && left.Settings == current)
        {
            return left;
        }

        // On another thread, because a share that has gone away can block a look for minutes or for
        // good, and neither closing the app nor choosing another schedule should have to wait for that.
        var baseline = settings.Schedule.Baseline;
        var started = time.GetTimestamp();
        return _looking = new Looking(Task.Run(() => scanner.Scan(current), CancellationToken.None), started, armedAt, current, baseline);
    }

    /// <param name="started">When the look began. What it found may be from any moment since, so nothing was still for longer than up to then.</param>
    private void Take(LibraryScan scan, DateTime? armedAt, long started)
    {
        if (scan.Fingerprint is not { } found)
        {
            _last = Unavailable(armedAt, scan.Problem);
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var last = _last.ArmedAtUtc == armedAt ? _last : null;
        var baseline = settings.Schedule.Baseline;
        var next = baseline?.StartingOver(found) ?? found;

        // A drive that is not mounted leaves an empty folder in its place. Taken for the source, every book
        // would seem to be gone now, and to be new again once it is back.
        if (found.HasEmptySourceSince(next))
        {
            _last = Unavailable(armedAt, IsEmptyMessage(found));
            return;
        }

        // Books that are gone are no longer there to be compared with, so one that comes back is new.
        var hasNews = !next.HoldsUntilNextLook && !found.HasNothingNewSince(next);
        if (!hasNews && (next.HoldsUntilNextLook || next.Marks is null || (next.Books is null && found.Books is not null) || !found.HoldsSameAs(next)))
        {
            next = found.Remembering(next);
        }

        if (next != baseline)
        {
            // Unless another schedule was set, or a sort finished and moved it on, since the look began.
            // In another source folder there is nothing to try again: sorting that one would be because it was chosen.
            var isOtherSource = baseline is not null && baseline.SourcePath != next.SourcePath;
            settings.UpdateSchedule(state =>
                state.ArmedAtUtc == armedAt && ReferenceEquals(state.Baseline, baseline)
                    ? state with { Baseline = next, UnsortedTries = isOtherSource ? null : state.UnsortedTries, UnsortedBooks = isOtherSource ? null : state.UnsortedBooks }
                    : state);
        }

        var timestamp = time.GetTimestamp();
        var emptySince = found.EmptyFiles.Distinct().ToDictionary(file => file, file => last?.EmptySince?.GetValueOrDefault(file, timestamp) ?? timestamp);
        if (!hasNews)
        {
            // Watching began like this, so it may be a new folder as well as the place of a drive. Whatever comes
            // is taken for new either way: the first download must not be passed over.
            var message = found.Files.Length == 0 && SortPathValidator.IsEmptyFolder(found.SourcePath) ? IsEmptyMessage(found) : null;
            _last = new Observation(armedAt, new WatchStatus(WatchState.Waiting, now, null, message), EmptySince: emptySince);
            return;
        }

        var isStill = last?.Changed is { } previous && previous.HoldsSameAs(found) && previous.EmptyFiles.SequenceEqual(found.EmptyFiles);
        var stillSince = isStill ? last!.StillSince : timestamp;
        var readyIn = SettleTime - UpToThisLook(stillSince);
        var newestEmpty = found.EmptyFiles
            .Except(next.EmptyFiles, StringComparer.Ordinal)
            .Where(file => UpToThisLook(emptySince[file]) < EmptyFileWait)
            .MaxBy(file => emptySince[file]);
        if (newestEmpty is not null && EmptyFileWait - UpToThisLook(emptySince[newestEmpty]) is var emptyIn && emptyIn > readyIn)
        {
            readyIn = emptyIn;
        }

        _last = new Observation(
            armedAt,
            new WatchStatus(
                WatchState.Settling,
                now,
                last?.Status.ChangeSeenUtc is { } seen && seen <= now ? seen : now,
                newestEmpty is null ? null : $"Waiting for {Path.GetFileName(newestEmpty)}, which is still empty."),
            found,
            stillSince,
            now - time.GetElapsedTime(stillSince),
            now + readyIn,
            emptySince);

        TimeSpan UpToThisLook(long since) => since < started ? time.GetElapsedTime(since, started) : TimeSpan.Zero;
    }

    private static string IsEmptyMessage(LibraryFingerprint found) =>
        $"The source folder {found.SourcePath} is empty. Is the drive connected?";

    /// <summary>
    /// Nothing could be found. Once it can, a change is given its time again: a drive that was pulled out in the
    /// middle of a download has held half a book all the while. How long files were empty is still known.
    /// </summary>
    private Observation Unavailable(DateTime? armedAt, string? problem)
    {
        return new Observation(
            armedAt,
            new WatchStatus(WatchState.Unavailable, time.GetUtcNow().UtcDateTime, null, problem),
            EmptySince: _last.ArmedAtUtc == armedAt ? _last.EmptySince : null);
    }
}
