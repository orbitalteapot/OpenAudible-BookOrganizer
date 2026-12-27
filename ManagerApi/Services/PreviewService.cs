using System.Text.Json.Serialization;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>The current or most recent preview, as GET /api/sort/preview returns it.</summary>
public sealed record PreviewStatus
{
    public static readonly PreviewStatus Idle = new();

    public RunState State { get; init; } = RunState.Idle;
    public DateTime? StartedUtc { get; init; }
    public DateTime? FinishedUtc { get; init; }
    public int CurrentBook { get; init; }
    public int TotalBooks { get; init; }
    public double Percentage { get; init; }

    /// <summary>Reading the export and looking through the folders, before the first book (see <see cref="RunStatus.Preparing"/>).</summary>
    public bool Preparing => State == RunState.Running && !Planned;

    [JsonIgnore]
    public bool Planned { get; init; }

    public bool IsCanceled { get; init; }
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorField { get; init; }
    public SortCounts Counts { get; init; } = SortCounts.Empty;
    public long BytesToCopy { get; init; }

    /// <summary>The room on the destination's disk, or null when that is not known (see <see cref="SortPreview.FreeBytes"/>).</summary>
    public long? FreeBytes { get; init; }

    /// <summary>One item per book, once the preview is finished.</summary>
    public IReadOnlyList<PreviewItem> Items { get; init; } = [];

    /// <summary>The problems the sort would report, once the preview is finished.</summary>
    public IReadOnlyList<SortProblem> Problems { get; init; } = [];

    public int ProblemCount { get; init; }

    /// <summary>Something it was worked out from has changed since, or a sort has run, so a sort may now do something else.</summary>
    public bool IsStale { get; init; }
}

/// <summary>
/// Works out what a sort would do, one preview at a time; a new one replaces the one before. It writes
/// nothing, so nothing is lost by stopping it whenever a sort wants to start.
/// </summary>
public sealed class PreviewService(
    SettingsService settings,
    LibraryService library,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<PreviewService> logger)
{
    private readonly FileSorter _fileSorter = new();
    private readonly object _lock = new();

    private PreviewStatus _status = PreviewStatus.Idle;
    private ActivePreview? _active;

    /// <summary>What the finished preview was worked out from. Null when there is none to be out of date.</summary>
    private Basis? _basis;

    /// <summary>A sort has run since the preview was started.</summary>
    private bool _hasSortedSince;

    /// <summary>What a preview depends on: the settings a sort goes by, and the export.</summary>
    private sealed record Basis(
        string? CsvPath,
        string? SourcePath,
        string? DestinationPath,
        FolderLayout? Layout,
        FileComparisonMode? ComparisonMode,
        bool? CopyCovers,
        bool? WriteDetails,
        (DateTime, long)? ExportStamp)
    {
        public static Basis Of(AppSettings settings, (DateTime, long)? exportStamp) => new(
            settings.CsvPath, settings.SourcePath, settings.DestinationPath, settings.FolderLayout, settings.ComparisonMode,
            settings.CopyCovers, settings.WriteDetails, exportStamp);
    }

    /// <summary>
    /// The most recent preview. What it found is only sent once it is finished: the list is long, and a
    /// page asks several times a second while it runs.
    /// </summary>
    public PreviewStatus GetStatus()
    {
        PreviewStatus status;
        Basis? basis;
        bool hasSorted;
        lock (_lock)
        {
            (status, basis, hasSorted) = (_status, _basis, _hasSortedSince);
        }

        if (basis is null)
        {
            return status;
        }

        var current = settings.Effective;
        var now = Basis.Of(current, current.CsvPath is null ? null : LibraryService.Stamp(current.CsvPath));
        return status with { IsStale = hasSorted || basis != now };
    }

    /// <summary>
    /// Why no preview can be made with these settings, or null. A destination that is not there, or that an
    /// unmounted drive has left empty, is no reason: looking at it writes nothing, and starting the sort
    /// asks about it.
    /// </summary>
    public SortPathProblem? Check(AppSettings current)
    {
        var problem = SortPathValidator.ValidateCsv(current.CsvPath) ??
                      SortPathValidator.ValidateSource(current.SourcePath) ??
                      SortPathValidator.InspectDestination(current.SourcePath, current.DestinationPath);
        return problem is null or { Code: SortPathProblemCode.DestinationMissing } ? null : settings.Config.Explain(problem);
    }

    /// <summary>Starts a preview with the settings in force, in place of any that is running.</summary>
    /// <remarks>Started by <see cref="SortService.TryStartPreview"/>, which knows whether a sort is in the way.</remarks>
    public void Start(AppSettings current, SortOptions options)
    {
        lock (_lock)
        {
            _active?.Cancellation.Cancel();
            var active = new ActivePreview(CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping));
            _active = active;
            _basis = null;
            _hasSortedSince = false;
            _status = new PreviewStatus { State = RunState.Running, StartedUtc = UtcNow() };

            // Off the caller's thread, which is a web request: planning a large library takes a while.
            active.Completion = Task.Run(() => RunAsync(active, current, options));
        }
    }

    /// <returns>False when no preview is running.</returns>
    public bool Cancel()
    {
        lock (_lock)
        {
            _active?.Cancellation.Cancel();
            return _active is not null;
        }
    }

    /// <summary>
    /// Makes way for a sort: stops the preview that is running, waits until it has let go of the folders,
    /// and has the last one count as out of date.
    /// </summary>
    public async Task MakeWayAsync()
    {
        Task? running;
        lock (_lock)
        {
            _active?.Cancellation.Cancel();
            running = _active?.Completion;
            _hasSortedSince = true;
        }

        if (running is not null)
        {
            await running;
        }
    }

    private async Task RunAsync(ActivePreview preview, AppSettings current, SortOptions options)
    {
        var token = preview.Cancellation.Token;
        Basis? basis = null;
        Func<PreviewStatus, PreviewStatus> finish;
        try
        {
            var loaded = await library.LoadCurrentAsync(current.CsvPath!, token);
            var progress = new InlineProgress<SortProgressInfo>(info => Update(preview, status => status with
            {
                Planned = true,
                CurrentBook = info.CurrentBook,
                TotalBooks = info.TotalBooks,
                Percentage = info.Percentage,
                Counts = info.Counts,
                ProblemCount = info.ProblemCount
            }));
            var result = await _fileSorter.PreviewAsync(
                current.SourcePath!, current.DestinationPath!, loaded.Books, options, progress, token);
            basis = Basis.Of(current, loaded.ExportStamp);
            finish = status => status with
            {
                CurrentBook = result.TotalBooks,
                TotalBooks = result.TotalBooks,
                Percentage = 100,
                Counts = result.Counts,
                BytesToCopy = result.BytesToCopy,
                FreeBytes = result.FreeBytes,
                Items = result.Items,
                Problems = result.Problems,
                ProblemCount = result.ProblemCount
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            finish = status => status with { IsCanceled = true };
        }
        catch (Exception ex)
        {
            var failure = RunFailure.From(ex, settings.Config);
            if (failure.Code is null)
            {
                logger.LogError(ex, "Preview failed");
            }

            finish = status => status with { Error = failure.Error, ErrorCode = failure.Code, ErrorField = failure.Field };
        }

        Update(preview, status =>
        {
            _active = null;
            _basis = basis;
            return finish(status) with { State = RunState.Finished, FinishedUtc = UtcNow() };
        });
        preview.Cancellation.Dispose();
    }

    /// <summary>Changes the status, if it is still about this preview and not one that replaced it.</summary>
    private void Update(ActivePreview preview, Func<PreviewStatus, PreviewStatus> update)
    {
        lock (_lock)
        {
            if (_active == preview)
            {
                _status = update(_status);
            }
        }
    }

    private DateTime UtcNow() => time.GetUtcNow().UtcDateTime;

    private sealed class ActivePreview(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task Completion { get; set; } = Task.CompletedTask;
    }
}
