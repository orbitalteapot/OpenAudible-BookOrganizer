using System.Security.Cryptography;
using System.Text;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>
/// Owns the single sort run the backend allows at a time. It is the only judge of whether a sort is
/// running: the page and the schedule both start runs here, and both read the same
/// <see cref="RunStatus"/>.
///
/// Hosted only so the app waits for the run it is closing (see <see cref="StopAsync"/>).
/// </summary>
public sealed class SortService : IHostedService
{
    private const string AppClosedMessage = "Canceled because the app closed.";

    private readonly SettingsService _settings;
    private readonly LibraryService _library;
    private readonly LibraryScanner _scanner;
    private readonly PreviewService _preview;
    private readonly RunJournal _journal;
    private readonly TimeProvider _time;
    private readonly CancellationToken _appStopping;
    private readonly ILogger<SortService> _logger;
    private readonly object _lock = new();

    private RunStatus _status;
    private ActiveRun? _active;

    public SortService(
        SettingsService settings,
        LibraryService library,
        LibraryScanner scanner,
        PreviewService preview,
        RunJournal journal,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILogger<SortService> logger)
    {
        _settings = settings;
        _library = library;
        _scanner = scanner;
        _preview = preview;
        _journal = journal;
        _time = time;
        _appStopping = lifetime.ApplicationStopping;
        _logger = logger;
        _status = journal.Interrupted ?? RunStatus.Idle;
    }

    /// <summary>What does the sorting, for tests that need a sort to be under way for as long as they like.</summary>
    internal FileSorter Sorter { get; init; } = new();

    public bool IsSorting
    {
        get
        {
            lock (_lock)
            {
                return _active is not null;
            }
        }
    }

    /// <summary>The current or most recent run, trimmed for polling.</summary>
    public RunStatus GetStatus()
    {
        lock (_lock)
        {
            return _status.ForPolling();
        }
    }

    /// <summary>
    /// Starts a sort with the paths in the settings, unless one is already running.
    /// </summary>
    /// <param name="run">
    /// Completes with this run's own final status — never the shared one, which a later run may
    /// already have replaced. When a run was already going, it is that run's.
    /// </param>
    /// <param name="confirmUnmounted">
    /// A person was told the destination no longer holds the marker earlier sorts left in it (see
    /// <see cref="SettingsService.CheckUnattended"/>) and chose to sort into it anyway. Unattended runs
    /// never do.
    /// </param>
    /// <returns>False when a sort is already running.</returns>
    /// <exception cref="SortPathException">The paths cannot be used; nothing was started.</exception>
    public bool TryStartSort(RunTrigger trigger, SortOptions options, out Task<RunStatus> run, bool confirmUnmounted = false)
    {
        // Checked before validating as well as after: a second Start while a run is going should
        // hear "already running", not a complaint about paths it never got to use.
        if (TryGetActiveRun(out run))
        {
            return false;
        }

        // Outside the lock: on a sleeping network share this can take a while, and polling for
        // progress must not wait on it.
        // A person pressing Start is asked too: the empty stand-in for an unmounted drive looks like
        // the library to them as well, and the copy would be hidden under the mount point once the
        // drive is back. Agreeing to create a missing destination already answered that question.
        var settings = _settings.Effective;
        var askedAboutDestination = trigger == RunTrigger.Manual && (confirmUnmounted || options.CreateDestination);
        var problem = _settings.CheckForSort(settings, options.CreateDestination) ??
                      (askedAboutDestination ? null : _settings.CheckUnattended(settings));
        if (problem is not null)
        {
            throw new SortPathException(problem);
        }

        lock (_lock)
        {
            if (_active is not null)
            {
                run = _active.Completion;
                return false;
            }

            var active = new ActiveRun(CancellationTokenSource.CreateLinkedTokenSource(_appStopping));
            _active = active;
            _status = RunStatus.Starting(trigger, UtcNow());

            // Off the caller's thread: planning a large library is synchronous work, and the caller
            // is a web request or the scheduler, neither of which should wait for it.
            active.Completion = Task.Run(() => RunSort(active, trigger, settings, options));
            run = active.Completion;
            return true;
        }
    }

    /// <summary>
    /// Starts working out what a sort would do now, in place of any preview that is running, unless a sort is.
    /// The other way around a sort never waits for a preview: it stops the one that is running.
    /// </summary>
    /// <returns>False when a sort is running.</returns>
    /// <exception cref="SortPathException">The paths cannot be used; nothing was started.</exception>
    public bool TryStartPreview()
    {
        if (IsSorting)
        {
            return false;
        }

        // Outside the lock, as when starting a sort: looking at the folders can take a while.
        var settings = _settings.Effective;
        if (_preview.Check(settings) is { } problem)
        {
            throw new SortPathException(problem);
        }

        lock (_lock)
        {
            if (_active is not null)
            {
                return false;
            }

            _preview.Start(settings, _settings.SortOptionsFor(createDestination: false));
            return true;
        }
    }

    /// <param name="appClosing">
    /// The desktop app is quitting, which is not a person changing their mind: the run ends as one
    /// the app's closing cut short, so automatic sorting tries it again instead of counting it as done.
    /// </param>
    public bool CancelSort(bool appClosing = false)
    {
        lock (_lock)
        {
            if (_active is null)
            {
                return false;
            }

            // Under the lock: the run disposes its token source once it is no longer the active one.
            _active.AppClosing |= appClosing;
            _active.Cancellation.Cancel();
            return true;
        }
    }

    /// <summary>Nothing to start: runs are started on request.</summary>
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Waits, within the host's shutdown timeout, for the run the closing app has cancelled to wind
    /// down. The scheduler waits for the runs it starts, but nothing waited for one started from the
    /// page, so the process could exit before that run recorded and logged why it stopped, or deleted
    /// its partly copied file.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? run;
        lock (_lock)
        {
            run = _active?.Completion;
        }

        if (run is not null)
        {
            await run.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private bool TryGetActiveRun(out Task<RunStatus> run)
    {
        lock (_lock)
        {
            run = _active?.Completion ?? Task.FromResult(_status);
            return _active is not null;
        }
    }

    private async Task<RunStatus> RunSort(ActiveRun run, RunTrigger trigger, AppSettings settings, SortOptions options)
    {
        var token = run.Cancellation.Token;
        var startedUtc = UtcNow();
        _journal.Begin(GetStatus());
        var armedAtUtc = _settings.Schedule.ArmedAtUtc;
        var destinationPath = settings.DestinationPath!;
        LibraryFingerprint? seen = null;
        Func<RunStatus, RunStatus> finish;
        try
        {
            await _preview.MakeWayAsync();

            // Before the export is read, so a book that arrives from here on is still new afterwards.
            seen = settings.Schedule.Mode == ScheduleMode.Changes ? _scanner.Scan(settings).Fingerprint : null;
            var library = await _library.LoadCurrentAsync(settings.CsvPath!, token);

            // Deliberately not Progress<T>: it marshals each report through the thread pool, so a
            // per-book report could be delivered after the final one.
            var progress = new InlineProgress<SortProgressInfo>(info => Update(run, status => status.With(info)));
            var summary = await Sorter.SortAudioFiles(settings.SourcePath!, destinationPath, library.Books, options, progress, token);

            RememberSortedDestination(destinationPath);
            var problem = FoundOnlyAnEmptySource(summary, settings.SourcePath!);
            finish = problem is not null && trigger == RunTrigger.Scheduled
                ? status => status.Completed(summary, UtcNow()).Failed(RunFailure.From(problem), UtcNow())
                : status => status.Completed(summary, UtcNow()) with { FoundEmptySource = problem is not null };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // An app that is closing is not a person changing their mind: saying so lets the
            // schedule try again, and tells the user why the run stopped.
            var reason = _appStopping.IsCancellationRequested || IsClosingApp(run) ? AppClosedMessage : null;
            finish = status => status.Canceled(reason, UtcNow());
        }
        catch (Exception ex)
        {
            var failure = RunFailure.From(ex, _settings.Config);
            if (failure.Code is null)
            {
                _logger.LogError(ex, "Sort failed");
            }
            else if (ex.InnerException is { } cause)
            {
                _logger.LogWarning("{Problem} ({Cause})", failure.Error.ReplaceLineEndings(" "), cause.Message.ReplaceLineEndings(" "));
            }

            finish = status => status.Failed(failure, UtcNow());
        }

        return Finish(run, finish, final =>
        {
            _logger.LogInformation("{Summary}", RunSummary.Describe(final));
            _journal.Record(final);

            var record = RunRecord.From(final);
            if (settings.Schedule.Mode == ScheduleMode.Changes && record.LeftBooksUnsorted)
            {
                // By the clock, the next sort sees to a book that could not be sorted. When new books are what
                // sets a sort off, it has to be noted that there is one, or it would never be sorted.
                _settings.RecordUnsorted(record, armedAtUtc, seen, DigestOfFailed(final));
            }
            else if (final.FoundEmptySource && settings.Schedule.Mode != ScheduleMode.Changes)
            {
                // Started by hand while the drive is away. It leaves the schedule as it was, and with it the
                // retries of a sort that failed for the same reason. Waiting for new books has its own check.
            }
            else if (final.Error is null && (!final.IsCanceled || trigger == RunTrigger.Scheduled))
            {
                // A person who cancels an automatic sort has said they can do without it, so what set it off
                // must not set it off again at once. Canceling one they started themselves says no such thing.
                _settings.RecordSorted(startedUtc, armedAtUtc, seen, final.IsCanceled);
            }
        });
    }

    /// <summary>
    /// A drive that is not mounted leaves an empty folder in its place, in which no book is found. Counted as
    /// done, an automatic sort would leave the library until its next regular time, however soon the drive is
    /// back. Only when no book was found: the export can name files in other folders, and those are sorted.
    /// </summary>
    private static SortPathProblem? FoundOnlyAnEmptySource(SortSummary summary, string sourcePath)
    {
        return summary.TotalBooks > 0 && summary.Counts.NotFound == summary.TotalBooks && SortPathValidator.IsEmptyFolder(sourcePath)
            ? new SortPathProblem(SortPathField.Source, SortPathProblemCode.NotFound, $"The source folder {sourcePath} is empty. Is the drive connected?")
            : null;
    }

    /// <summary>
    /// Arms the check automatic sorts make for an unmounted drive (see <see cref="SettingsService.CheckUnattended"/>)
    /// on this destination, now that the sorter has left its manifest in it (see <see cref="LibraryManifest"/>).
    /// A run that finished has just proved this folder is the library, whoever started it, so a person
    /// who emptied it on purpose re-arms automatic sorting by sorting once by hand.
    /// </summary>
    private void RememberSortedDestination(string destinationPath)
    {
        if (SortPathValidator.InspectMarker(destinationPath) is null)
        {
            _settings.RecordMarkedDestination(destinationPath);
        }
        else
        {
            // The run's problems list says why; unmarked, the folder is sorted into as before, and
            // only the check for an empty stand-in is lost.
            _logger.LogWarning("The sort left no {File} in the destination {Path}", LibraryManifest.FileName, destinationPath);
        }
    }

    /// <summary>
    /// Which books failed, and why. Not all of them are kept when there are very many, and books finish in any
    /// order, so past that only how many there were can be told.
    /// </summary>
    private static string DigestOfFailed(RunStatus run)
    {
        var failed = run.Problems.Where(problem => problem.Kind == SortProblemKind.Failed).ToList();
        var books = failed.Count < run.Counts.Failed
            ? $"{run.Counts.Failed}"
            : string.Join('\n', failed.Select(problem => problem.ToString()).Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(books)))[..32];
    }

    private bool IsClosingApp(ActiveRun run)
    {
        lock (_lock)
        {
            return run.AppClosing;
        }
    }

    /// <summary>
    /// Applies a progress report, if it belongs to the run in progress. A report that arrives after
    /// its run finished is dropped: a finished run must stay finished, since the page stops polling
    /// quickly on it.
    /// </summary>
    private void Update(ActiveRun run, Func<RunStatus, RunStatus> update)
    {
        lock (_lock)
        {
            if (_active == run)
            {
                _status = update(_status);
            }
        }
    }

    /// <summary>
    /// Publishes a run's final status and frees the slot for the next run, once <paramref name="record"/>
    /// has kept it: whoever sees that the run has finished can then find it in the history.
    /// </summary>
    private RunStatus Finish(ActiveRun run, Func<RunStatus, RunStatus> finish, Action<RunStatus> record)
    {
        RunStatus final;
        lock (_lock)
        {
            final = finish(_status);
        }

        try
        {
            record(final);
        }
        catch (Exception ex)
        {
            // Whatever goes wrong with keeping it, a finished run must not hold up every later one.
            _logger.LogError(ex, "The finished sort could not be recorded");
        }

        lock (_lock)
        {
            _status = final;
            _active = null;
            run.Cancellation.Dispose();
            return final;
        }
    }

    private DateTime UtcNow() => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// A run in progress. Its token source is linked to the app stopping, so closing the app cancels
    /// the run instead of cutting it off mid-copy.
    /// </summary>
    private sealed class ActiveRun(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task<RunStatus> Completion { get; set; } = null!;

        /// <summary>Cancelled because the desktop app is quitting; see <see cref="CancelSort"/>.</summary>
        public bool AppClosing { get; set; }
    }
}
