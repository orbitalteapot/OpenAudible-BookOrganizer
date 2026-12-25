using AudioFileSorter;
using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Endpoints;

/// <summary>The HTTP API the page, the desktop app and anyone's scripts use. Described at <see cref="DescriptionPath"/>.</summary>
public static class ApiEndpoints
{
    public const string DescriptionPath = "/api/openapi.json";

    public static void MapApi(this WebApplication app)
    {
        app.MapOpenApi(DescriptionPath);

        // For everything the others do not take. The page answers any other address, which a script would
        // mistake for a success.
        app.Map("/api/{**rest}", (HttpRequest request) => Results.Json(
                new ErrorResponse($"The API has nothing at {request.Method} {request.Path}. {DescriptionPath} lists what it has."),
                statusCode: StatusCodes.Status404NotFound))
            .ExcludeFromDescription();

        MapSettings(app);
        MapLibrary(app, app.Logger);
        MapSorting(app);
        MapSchedule(app);
        MapUpdates(app);
    }

    private static void MapSettings(WebApplication app)
    {
        app.MapGet(PasswordGate.OpenPath, () => Results.Ok(new HealthResponse("ok")))
            .WithTags("Server")
            .WithSummary("Whether the server runs. The one request that never needs the password.")
            .Produces<HealthResponse>();

        // How many monitors ask.
        app.MapMethods(PasswordGate.OpenPath, [HttpMethods.Head], () => Results.Ok()).ExcludeFromDescription();

        app.MapGet("/api/settings", (SettingsService settings) => Results.Ok(SettingsResponse.From(settings)))
            .WithTags("Settings")
            .WithSummary("The settings in force, which of them the server fixes, and whether each path can be found.")
            .Produces<SettingsResponse>();

        app.MapPut("/api/settings", (AppSettingsPatch? patch, SettingsService settings) =>
            {
                if (patch is null)
                {
                    return Results.BadRequest(new ErrorResponse("Send the settings to change."));
                }

                if (patch.IsFromVersion3)
                {
                    return Results.BadRequest(new ErrorResponse(
                        "Automatic sorting was not changed: this page is from version 3 of the organizer. Reload the page to get the new one."));
                }

                return settings.TryUpdate(patch, out var error)
                    ? Results.Ok(SettingsResponse.From(settings))
                    : Results.BadRequest(new ErrorResponse(error!.Message, error.Code, error.Field));
            })
            .WithTags("Settings")
            .WithSummary("Changes the settings that are sent and leaves the others.")
            .WithDescription("Never starts a sort, whatever is changed. An empty path clears it.")
            .Produces<SettingsResponse>()
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        // A POST although it changes nothing. On Windows, only looking at \\server\share signs in to that server,
        // and any web site can have a browser send a GET: LocalRequestGuard keeps them out of everything else.
        app.MapPost("/api/browse", (BrowseRequest? request, ServerConfig config) =>
            {
                if (config.PathsLocked)
                {
                    return Results.Json(
                        new ErrorResponse("The folders are set by the server, so there is nothing to choose here.", RunErrors.BrowseDisabled),
                        statusCode: StatusCodes.Status403Forbidden);
                }

                var withExports = string.Equals(request?.Files, "export", StringComparison.OrdinalIgnoreCase);
                return FolderBrowser.List(request?.Path, withExports, out var problem) is { } folder
                    ? Results.Ok(folder)
                    : Results.BadRequest(new ErrorResponse(problem!.Message, problem.Code));
            })
            .WithTags("Settings")
            .WithSummary("Lists a folder on the server, for choosing the paths. Names only.")
            .WithDescription(
                "\"path\" is a full path, or empty for the home folder. With \"files\": \"export\" the .csv and .json files are listed too. " +
                "Refused with the code \"notFound\" when nothing is there. " +
                "Not available (403) when the server's environment sets the paths.")
            .Produces<BrowseResult>()
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden);
    }

    private static void MapLibrary(WebApplication app, ILogger logger)
    {
        app.MapPost("/api/books/parse", async (LibraryService library, ServerConfig config, CancellationToken cancellationToken) =>
            {
                try
                {
                    var (loaded, result) = await library.ReadAsync(cancellationToken);
                    foreach (var warning in result.Warnings)
                    {
                        logger.LogWarning("Library export: {Warning}", warning);
                    }

                    return Results.Ok(new ParsedLibraryResponse(loaded.Books, result.SkippedRows, result.Warnings, loaded.Token));
                }
                catch (OperationCanceledException)
                {
                    return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
                }
                catch (Exception ex)
                {
                    var failure = RunFailure.From(ex, config);
                    if (failure.Code is null)
                    {
                        logger.LogError(ex, "Unexpected error reading the library export");
                        failure = new RunFailure(
                            $"Could not read the library export: {ex.Message}", RunErrors.CsvInvalid, RunErrors.CsvPathField);
                    }
                    else if (ex.InnerException is { } cause)
                    {
                        // On one line, also when the path in it is not.
                        logger.LogWarning("{Problem} ({Cause})", failure.Error.ReplaceLineEndings(" "), cause.Message.ReplaceLineEndings(" "));
                    }

                    return Results.BadRequest(ErrorResponse.From(failure));
                }
            })
            .WithTags("Library")
            .WithSummary("Reads the library export named in the settings and returns its books.")
            .Produces<ParsedLibraryResponse>()
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        app.MapGet("/api/books", (LibraryService library) =>
            {
                var shown = library.Shown;
                return Results.Ok(new LibraryResponse(shown.Books, shown.Token));
            })
            .WithTags("Library")
            .WithSummary("The books as they were last read, without reading the export again.")
            .Produces<LibraryResponse>();

        app.MapGet("/api/books/files", async (string? v, LibraryService library, CancellationToken cancellationToken) =>
            {
                try
                {
                    var books = v is null ? library.Shown : await library.ReadingOfAsync(v, cancellationToken);
                    if (books is null)
                    {
                        return Results.NotFound(new ErrorResponse("The library export has changed since this list of books was read."));
                    }

                    var inSource = library.FindInSource(books, cancellationToken);
                    return Results.Ok(new BookFilesResponse(inSource, inSource.Length, books.Token));
                }
                catch (OperationCanceledException)
                {
                    return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
                }
            })
            .WithTags("Library")
            .WithSummary("Which books have their audio in the source folder, in the order of the books.")
            .WithDescription("\"v\" is the coverToken that came with a list of books. Without it, the answer is about the list read last.")
            .Produces<BookFilesResponse>()
            .Produces<ErrorResponse>(StatusCodes.Status404NotFound);

        app.MapGet("/api/books/cover", async (int? index, string? v, LibraryService library, HttpResponse response, CancellationToken cancellationToken) =>
            {
                if (index is null || await library.FindCoverAsync(index.Value, v, cancellationToken) is not { } cover)
                {
                    return Results.NotFound(new ErrorResponse("There is no cover for this book."));
                }

                try
                {
                    var file = new FileStream(
                        cover.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, useAsync: true);
                    response.Headers.CacheControl = "private, max-age=3600";
                    response.Headers.XContentTypeOptions = "nosniff";
                    return Results.Stream(file, cover.ContentType);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Gone or out of reach since it was found. A book without its cover is still the book.
                    return Results.NotFound(new ErrorResponse("The cover could not be read."));
                }
            })
            .WithTags("Library")
            .WithSummary("The cover of one book, from the source folder.")
            .WithDescription("\"index\" is the book's place in the list, and \"v\" the coverToken that came with that list.")
            .Produces(StatusCodes.Status200OK, contentType: "image/jpeg", additionalContentTypes: ["image/png", "image/webp"])
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ErrorResponse>(StatusCodes.Status404NotFound);
    }

    private static void MapSorting(WebApplication app)
    {
        app.MapPost("/api/sort/start", (StartSortRequest? request, SortService sortService, SettingsService settings) =>
            {
                // An omitted mode means the saved one, so a run started from anywhere does what the page shows.
                FileComparisonMode? comparisonMode = null;
                if (!string.IsNullOrWhiteSpace(request?.ComparisonMode))
                {
                    if (!SortOptions.TryParseComparisonMode(request.ComparisonMode, out var requested))
                    {
                        return Results.BadRequest(new ErrorResponse(
                            $"Unknown update check \"{request.ComparisonMode}\". Use \"quick\" or \"full\".",
                            RunErrors.InvalidComparisonMode,
                            "comparisonMode"));
                    }

                    comparisonMode = requested;
                }

                // A person pressed Start, so a missing destination is created — but only once they have been
                // asked: the page sends createDestination after "The destination folder doesn't exist" is confirmed.
                var options = settings.SortOptionsFor(request?.CreateDestination ?? false, comparisonMode);
                try
                {
                    return sortService.TryStartSort(RunTrigger.Manual, options, out _, request?.ConfirmUnmounted ?? false)
                        ? Results.Accepted(value: sortService.GetStatus())
                        : AlreadyRunning();
                }
                catch (SortPathException ex)
                {
                    return Results.BadRequest(ErrorResponse.From(RunFailure.From(ex.Problem)));
                }
            })
            .WithTags("Sorting")
            .WithSummary("Starts a sort with the saved settings. Follow it with GET /api/sort/progress.")
            .Produces<RunStatus>(StatusCodes.Status202Accepted)
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ErrorResponse>(StatusCodes.Status409Conflict);

        app.MapGet("/api/sort/progress", (SortService sortService) => Results.Ok(sortService.GetStatus()))
            .WithTags("Sorting")
            .WithSummary("The current or most recent sort, however it was started.")
            .Produces<RunStatus>();

        app.MapPost("/api/sort/cancel", (CancelSortRequest? request, SortService sortService) =>
            {
                var appClosing = string.Equals(request?.Reason, CancelSortRequest.AppClosing, StringComparison.Ordinal);
                return sortService.CancelSort(appClosing)
                    ? Results.Ok(new MessageResponse("Sort cancellation requested"))
                    : Results.BadRequest(new ErrorResponse("No sort is currently running"));
            })
            .WithTags("Sorting")
            .WithSummary("Stops the running sort after the books it is on. What it has done is kept.")
            .Produces<MessageResponse>()
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        app.MapPost("/api/sort/preview", (SortService sortService, PreviewService preview) =>
            {
                try
                {
                    return sortService.TryStartPreview() ? Results.Accepted(value: preview.GetStatus()) : AlreadyRunning();
                }
                catch (SortPathException ex)
                {
                    return Results.BadRequest(ErrorResponse.From(RunFailure.From(ex.Problem)));
                }
            })
            .WithTags("Sorting")
            .WithSummary("Works out what a sort would do now, without writing anything. Replaces a preview that is running.")
            .Produces<PreviewStatus>(StatusCodes.Status202Accepted)
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ErrorResponse>(StatusCodes.Status409Conflict);

        app.MapGet("/api/sort/preview", (PreviewService preview) => Results.Ok(preview.GetStatus()))
            .WithTags("Sorting")
            .WithSummary("The current or most recent preview. Its items and problems come once it is finished.")
            .Produces<PreviewStatus>();

        app.MapPost("/api/sort/preview/cancel", (PreviewService preview) => preview.Cancel()
                ? Results.Ok(new MessageResponse("Preview cancellation requested"))
                : Results.BadRequest(new ErrorResponse("No preview is currently running")))
            .WithTags("Sorting")
            .WithSummary("Stops the running preview.")
            .Produces<MessageResponse>()
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        app.MapGet("/api/history", (RunHistory history) => Results.Ok(new HistoryResponse(history.Runs)))
            .WithTags("Sorting")
            .WithSummary("The finished sorts, newest first.")
            .Produces<HistoryResponse>();

        app.MapDelete("/api/history", (RunHistory history) =>
            {
                history.Clear();
                return Results.Ok(new HistoryResponse(history.Runs));
            })
            .WithTags("Sorting")
            .WithSummary("Clears the history. No book is touched.")
            .Produces<HistoryResponse>();

        static IResult AlreadyRunning() =>
            Results.Conflict(new ErrorResponse("A sort is already running.", RunErrors.AlreadyRunning));
    }

    private static void MapSchedule(WebApplication app)
    {
        app.MapGet("/api/schedule", (SortScheduler scheduler) => Results.Ok(scheduler.GetStatus()))
            .WithTags("Schedule")
            .WithSummary("When books are sorted automatically, and where that stands. Changed with PUT /api/settings.")
            .Produces<ScheduleStatus>();
    }

    private static void MapUpdates(WebApplication app)
    {
        app.MapGet("/api/update", (UpdateService updates) => Results.Ok(updates.GetStatus()))
            .WithTags("Server")
            .WithSummary("This version, and the newest release as of the last time it was looked for.")
            .Produces<UpdateStatus>();

        app.MapPost("/api/update/check", async (UpdateService updates, CancellationToken cancellationToken) =>
            {
                try
                {
                    return Results.Ok(await updates.CheckNowAsync(cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
                }
            })
            .WithTags("Server")
            .WithSummary("Looks for a new release now, at most once a minute. Installs nothing.")
            .Produces<UpdateStatus>();
    }
}
