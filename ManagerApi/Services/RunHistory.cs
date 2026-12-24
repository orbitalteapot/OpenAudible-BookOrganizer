using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>One finished run in the history.</summary>
/// <param name="Problems">The first <see cref="RunHistory.MaxProblems"/> of the run's <paramref name="ProblemCount"/> problems.</param>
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

    /// <summary>The file could not be read and could not be moved aside, so it must not be saved over.</summary>
    private bool _keepUnreadableFile;

    public RunHistory(ServerConfig config, ILogger<RunHistory> logger)
    {
        _path = config.HistoryPath;
        _logger = logger;
        _runs = Load();
    }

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

    /// <summary>
    /// Adds a finished run. An automatic one that failed just like the run before it is only counted
    /// there: a drive that stays unplugged over a weekend would otherwise push everything else out.
    /// </summary>
    /// <returns>False when it was such a repeat.</returns>
    public bool Add(RunStatus status)
    {
        lock (_lock)
        {
            var last = _runs.Count == 0 ? null : _runs[0];
            var isRepeat = last is { Trigger: RunTrigger.Scheduled, IsCanceled: false, Error: not null } &&
                           status is { Trigger: RunTrigger.Scheduled, IsCanceled: false } &&
                           last.Error == status.Error && last.ErrorCode == status.ErrorCode;

            _runs = isRepeat
                ? [last! with { FinishedUtc = status.FinishedUtc, Repeats = last.Repeats + 1 }, .. _runs.Skip(1)]
                : [ToRun(status), .. _runs.Take(MaxRuns - 1)];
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

    private static HistoryRun ToRun(RunStatus status) => new(
        Guid.NewGuid().ToString("N"),
        status.StartedUtc,
        status.FinishedUtc,
        status.Trigger,
        status.TotalBooks,
        status.Counts,
        status.ProblemCount,
        status.Problems.Take(MaxProblems).ToList(),
        status.IsCanceled,
        status.Error,
        status.ErrorCode,
        0);

    private IReadOnlyList<HistoryRun> Load()
    {
        if (_path is null || !File.Exists(_path))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
            {
                return runs.EnumerateArray().Select(ReadRun).OfType<HistoryRun>().Take(MaxRuns).ToList();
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
    private HistoryRun? ReadRun(JsonElement element)
    {
        try
        {
            return element.Deserialize<HistoryRun>(JsonOptions);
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
            AtomicFile.Write(_path, stream => JsonSerializer.Serialize(stream, new { version = FileVersion, runs = _runs }, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save the history to {Path}", _path);
        }
    }
}
