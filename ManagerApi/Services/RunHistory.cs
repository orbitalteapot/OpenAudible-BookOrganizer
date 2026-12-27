using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>One finished run in the history.</summary>
/// <param name="Problems">
/// Up to <see cref="RunHistory.MaxProblems"/> of the run's <paramref name="ProblemCount"/> problems, the books that failed
/// first and those not found last.
/// </param>
/// <param name="Repeats">How many more times in a row the schedule tried this and failed the same way. FinishedUtc is the last time.</param>
public sealed record HistoryRun(
    string Id,
    DateTime? StartedUtc,
    DateTime? FinishedUtc,
    RunTrigger? Trigger,
    int TotalBooks,
    SortCounts Counts,
    int ProblemCount,
    IReadOnlyList<SortProblem> Problems,
    bool IsCanceled,
    string? Error,
    string? ErrorCode,
    int Repeats);

/// <summary>
/// The finished runs, newest first, in a file beside the settings: <c>{ "version": 1, "runs": [...] }</c>.
/// Kept in memory only when there is no settings file. A record of the past is never worth stopping the
/// app or a sort for, so a file that cannot be read is moved aside, and one that cannot be written is
/// only logged.
/// </summary>
public sealed class RunHistory
{
    public const int MaxRuns = 100;

    /// <summary>Problems kept per run. Whoever has more than this needs the pattern, not the whole list.</summary>
    public const int MaxProblems = 100;

    private const int FileVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly string? _path;
    private readonly ILogger<RunHistory> _logger;
    private readonly object _lock = new();

    private IReadOnlyList<HistoryRun> _runs;

    /// <summary>The run a new one may be a repeat of. Known until a restart also when a person has cleared the history.</summary>
    private HistoryRun? _last;

    /// <summary>The run that is going. Saved, so that it leaves a trace even if nothing is there to finish it.</summary>
    private RunningSort? _running;

    /// <summary>The file could not be read and could not be moved aside, so it must not be saved over.</summary>
    private bool _keepUnreadableFile;

    public RunHistory(ServerConfig config, ILogger<RunHistory> logger)
    {
        _path = config.HistoryPath;
        _logger = logger;
        _runs = Load(out var cutOff);
        _last = _runs.FirstOrDefault();
        if (cutOff is { StartedUtc: { } startedUtc, Trigger: { } trigger })
        {
            Interrupted = RunStatus.Interrupted(trigger, startedUtc);
            Add(Interrupted);
        }
    }

    /// <summary>
    /// The run that was going when the organizer last stopped without ending it: it crashed, or the power went.
    /// Null when there was none.
    /// </summary>
    public RunStatus? Interrupted { get; }

    public IReadOnlyList<HistoryRun> Runs
    {
        get
        {
            lock (_lock)
            {
                return _runs;
            }
        }
    }

    /// <summary>Notes that a run has started, until <see cref="Add"/> is told how it ended.</summary>
    public void Begin(RunStatus status)
    {
        lock (_lock)
        {
            _running = new RunningSort(status.StartedUtc, status.Trigger);
            Save();
        }
    }

    /// <summary>
    /// Adds a finished run. An automatic one that failed just like the run before it is only counted
    /// there: a drive that stays unplugged over a weekend, or a book that can never be copied, would
    /// otherwise push everything else out.
    /// </summary>
    /// <returns>False when it was such a repeat.</returns>
    public bool Add(RunStatus status)
    {
        lock (_lock)
        {
            _running = null;
            var isRepeat = _last is not null && IsRepeat(_last, status);

            _runs = isRepeat && _runs.Count > 0
                ? [_runs[0] with { FinishedUtc = status.FinishedUtc, Repeats = _runs[0].Repeats + 1 }, .. _runs.Skip(1)]
                : [ToRun(status), .. _runs.Take(MaxRuns - 1)];
            _last = _runs[0];
            Save();
            return !isRepeat;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _runs = [];
            Save();
        }
    }

    private static bool IsRepeat(HistoryRun last, RunStatus status)
    {
        return last is { Trigger: RunTrigger.Scheduled, IsCanceled: false } &&
               status is { Trigger: RunTrigger.Scheduled, IsCanceled: false } &&
               last.Error == status.Error && last.ErrorCode == status.ErrorCode && status.ErrorCode != RunErrors.Interrupted &&
               (status.Error is not null || OnlyFailedTheSameBooks(last, status));
    }

    /// <summary>
    /// The run did nothing but fail to sort the books the one before it failed to sort. Neither may have
    /// kept all of them, and books finish in any order, so past that only how many there were can be compared.
    /// </summary>
    private static bool OnlyFailedTheSameBooks(HistoryRun last, RunStatus status)
    {
        if (status.Counts is not { New: 0, Updated: 0, Moved: 0, Failed: > 0 } ||
            status.Counts.Failed != last.Counts.Failed || status.ProblemCount != last.ProblemCount)
        {
            return false;
        }

        var before = FailedBooks(last.Problems);
        var now = FailedBooks(status.Problems);
        return before.Count < last.Counts.Failed || now.Count < status.Counts.Failed || before.ToHashSet().SetEquals(now);

        static List<SortProblem> FailedBooks(IEnumerable<SortProblem> problems) =>
            problems.Where(problem => problem.Kind == SortProblemKind.Failed).ToList();
    }

    private static HistoryRun ToRun(RunStatus status) => new(
        Guid.NewGuid().ToString("N"),
        status.StartedUtc,
        status.FinishedUtc,
        status.Trigger,
        status.TotalBooks,
        status.Counts,
        status.ProblemCount,
        status.Problems.OrderByDescending(problem => problem.IsAboutLibrary).ThenBy(problem => problem.Kind).Take(MaxProblems).ToList(),
        status.IsCanceled,
        status.Error,
        status.ErrorCode,
        0);

    private IReadOnlyList<HistoryRun> Load(out RunningSort? cutOff)
    {
        cutOff = null;
        if (_path is null || (!File.Exists(_path) && !SortPathValidator.IsClosed(_path)))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
            {
                cutOff = document.RootElement.TryGetProperty("running", out var running) ? Read<RunningSort>(running) : null;
                return runs.EnumerateArray().Select(Read<HistoryRun>).OfType<HistoryRun>().Take(MaxRuns).ToList();
            }

            _logger.LogWarning("The history file at {Path} does not hold a history; starting with an empty one", _path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not read the history file at {Path}; starting with an empty one", _path);
        }

        SetAsideUnreadableFile();
        return [];
    }

    /// <summary>Each run on its own, so one this version cannot read does not take the others with it.</summary>
    private T? Read<T>(JsonElement element) where T : class
    {
        try
        {
            return element.Deserialize<T>(JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning("Leaving out a run that could not be read from {Path}: {Problem}", _path, ex.Message);
            return null;
        }
    }

    private void SetAsideUnreadableFile()
    {
        var keptPath = $"{_path}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(_path!, keptPath);
            _logger.LogWarning("Kept the unreadable history file as {KeptPath}", keptPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _keepUnreadableFile = true;
            _logger.LogWarning(ex, "Could not move the unreadable history file at {Path} aside; it will not be saved over", _path);
        }
    }

    private void Save()
    {
        if (_path is null || _keepUnreadableFile)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            AtomicFile.Write(_path, stream => JsonSerializer.Serialize(stream, new { version = FileVersion, running = _running, runs = _runs }, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save the history to {Path}", _path);
        }
    }

    private sealed record RunningSort(DateTime? StartedUtc, RunTrigger? Trigger);
}
