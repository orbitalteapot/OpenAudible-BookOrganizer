using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>How a sort or preview from the command line went.</summary>
internal sealed record SortReport
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>"sort" or "preview".</summary>
    public required string Command { get; init; }

    public required RunStatus Run { get; init; }

    /// <summary>Null when it could not even be put together.</summary>
    public SortRequest? Request { get; init; }

    /// <summary>What a finished preview found.</summary>
    public SortPreview? Preview { get; init; }

    /// <summary>What was wrong with the entries of the export that were passed over.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>
    /// On one line, for "--json". The names are the ones the web API uses for the same things, so that a
    /// script made for one can read the other.
    /// </summary>
    public string ToJson()
    {
        var run = new Dictionary<string, object?>
        {
            ["command"] = Command,
            ["version"] = AppInfo.Version,
            ["startedUtc"] = Run.StartedUtc,
            ["finishedUtc"] = Run.FinishedUtc,
            ["csvPath"] = Request?.CsvPath,
            ["sourcePath"] = Request?.SourcePath,
            ["destinationPath"] = Request?.DestinationPath,
            ["folderLayout"] = Request is null ? null : SortOptions.ToWireValue(Request.Options.Layout),
            ["totalBooks"] = Run.TotalBooks,
            ["counts"] = Run.Counts,
            ["problemCount"] = Run.ProblemCount,
            ["problems"] = Run.Problems,
            ["warnings"] = Warnings,
            ["isCanceled"] = Run.IsCanceled,
            ["error"] = Run.Error,
            ["errorCode"] = Run.ErrorCode,
            ["errorField"] = Run.ErrorField
        };
        if (Command == CliCommands.Preview.Name)
        {
            run["isNewLibrary"] = Request?.IsNewLibrary;
            run["bytesToCopy"] = Preview?.BytesToCopy;
            run["freeBytes"] = Preview?.FreeBytes;
            run["items"] = Preview?.Items ?? [];
        }

        return JsonSerializer.Serialize(run, JsonOptions);
    }
}
