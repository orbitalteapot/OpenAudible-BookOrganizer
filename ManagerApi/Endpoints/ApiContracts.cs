using System.Text.Json;
using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Endpoints;

// What the API sends and takes, apart from the statuses the services keep themselves (RunStatus,
// PreviewStatus, ScheduleStatus, SettingsResponse, UpdateStatus).

/// <summary>The body of every refusal.</summary>
/// <param name="Error">What is wrong, worded for the user.</param>
/// <param name="Code">What kind of problem it is, for pages that react to it (see <see cref="RunErrors"/>), or null.</param>
/// <param name="Field">The setting at fault ("destinationPath"), or null when none is.</param>
public sealed record ErrorResponse(string Error, string? Code = null, string? Field = null)
{
    public static ErrorResponse From(RunFailure failure) => new(failure.Error, failure.Code, failure.Field);

    /// <summary>What is wrong with a request that could not be read, without the program's own names for things.</summary>
    public static ErrorResponse From(BadHttpRequestException refusal)
    {
        if (refusal.InnerException is not JsonException problem)
        {
            return new ErrorResponse($"The request holds a value of the wrong kind. {ApiEndpoints.DescriptionPath} says what it can hold.");
        }

        // Text that is not JSON has the reader's own exception inside; a value that does not fit has not.
        if (problem.InnerException is JsonException)
        {
            return new ErrorResponse("The request is not valid JSON.");
        }

        var name = problem.Path?.TrimStart('$', '.');
        return string.IsNullOrEmpty(name)
            ? new ErrorResponse("The request has to be a JSON object.")
            : new ErrorResponse($"\"{name}\" has a value of the wrong kind.", Field: name.Split('.')[0]);
    }
}

/// <param name="Path">A full path, or empty for the home folder.</param>
/// <param name="Files">"export" lists the .csv and .json files as well.</param>
public sealed record BrowseRequest(string? Path = null, string? Files = null);

public sealed record HealthResponse(string Status);

public sealed record MessageResponse(string Message);

/// <param name="SkippedRows">Entries of the export that could not be read.</param>
/// <param name="Warnings">What was wrong with the first of them.</param>
/// <param name="CoverToken">Names this reading of the export in a cover's address. Different every time it is read.</param>
public sealed record ParsedLibraryResponse(IReadOnlyList<OpenAudible> Books, int SkippedRows, IReadOnlyList<string> Warnings, string CoverToken);

public sealed record LibraryResponse(IReadOnlyList<OpenAudible> Books, string CoverToken);

/// <param name="InSource">Whether each book has its audio in the source folder, in the order the books were last returned.</param>
/// <param name="Count">How many books that is.</param>
/// <param name="CoverToken">The reading of the export the answer is about.</param>
public sealed record BookFilesResponse(IReadOnlyList<bool> InSource, int Count, string CoverToken);

public sealed record HistoryResponse(IReadOnlyList<HistoryRun> Runs);

/// <param name="ComparisonMode">"quick" or "full" for this run only. Omitted means the saved setting.</param>
/// <param name="CreateDestination">Create a missing destination folder; sent once the user has agreed to it.</param>
/// <param name="ConfirmUnmounted">
/// Sort into a destination that no longer holds the marker earlier sorts left in it; sent once the
/// user has agreed to it (see <see cref="SortService.TryStartSort"/>).
/// </param>
public sealed record StartSortRequest(string? ComparisonMode = null, bool CreateDestination = false, bool ConfirmUnmounted = false);

/// <param name="Reason">
/// <see cref="AppClosing"/> when the desktop app is quitting ("Stop sorting and quit"), which
/// automatic sorting tries again soon; omitted when a person cancels.
/// </param>
public sealed record CancelSortRequest(string? Reason = null)
{
    public const string AppClosing = "appClosing";
}
