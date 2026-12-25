using AudioFileSorter;
using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>What one sort or preview is to go by, put together from the options, the environment and the saved settings.</summary>
/// <param name="IsNewLibrary">No sort has left its record in the destination, or it does not exist yet.</param>
internal sealed record SortRequest(string CsvPath, string SourcePath, string DestinationPath, bool IsNewLibrary, SortOptions Options)
{
    /// <summary>
    /// The variables that bear on one sort. What is wrong with any other is for the server's log to say,
    /// not for every scheduled "docker exec".
    /// </summary>
    private static readonly string[] Variables =
    [
        ServerConfig.CsvPathVariable, ServerConfig.SourcePathVariable, ServerConfig.DestinationPathVariable,
        "FOLDER_LAYOUT", "COMPARISON_MODE", "COPY_COVERS", "WRITE_DETAILS", "OABO_MAX_PARALLELISM", "OABO_EDITION", "OABO_SETTINGS_PATH"
    ];

    /// <summary>
    /// Works out what to go by and checks the paths, only by looking. Whether the destination can be written
    /// is found out by the sort.
    /// </summary>
    /// <param name="read">Looks up an environment variable.</param>
    /// <param name="warnings">Where to say what in the environment or the saved settings is passed over.</param>
    /// <exception cref="CliFailureException">A path cannot be used, or the saved settings cannot be read.</exception>
    public static SortRequest From(CliArguments args, Func<string, string?> read, TextWriter warnings)
    {
        var config = ServerConfig.FromEnvironment(name => Variables.Contains(name) ? read(name) : null);
        foreach (var warning in config.Warnings)
        {
            warnings.WriteLine($"Warning: {CliConsole.Clean(warning)}");
        }

        var settingsPath = SettingsPath(args, config);

        // Without the environment's paths, which would hide the saved ones: here each path is taken from the
        // first place that has it. All the other choices are the server's own to work out, so that a sort
        // from the command line does what the page beside it would.
        var storeWarnings = new StringWriter();
        var store = new SettingsStore(settingsPath, new WarningLogger<SettingsStore>(storeWarnings), readOnly: true);
        var service = new SettingsService(
            config with { CsvPath = null, SourcePath = null, DestinationPath = null }, store, TimeProvider.System);
        if (store.LoadWarning is not null)
        {
            // The defaults are no stand-in for settings that are there: another layout moves every book.
            throw Unusable(
                $"The saved settings in {settingsPath} could not be read, so nothing was done: " +
                "without the folder layout chosen there, every book could be moved.");
        }

        warnings.Write(storeWarnings);

        var saved = service.Effective;
        var csv = Given(SortPathField.Csv, CliCommands.Csv, config.CsvPath, saved.CsvPath);
        var source = Given(SortPathField.Source, CliCommands.Source, config.SourcePath, saved.SourcePath);
        var destination = Given(SortPathField.Destination, CliCommands.Destination, config.DestinationPath, saved.DestinationPath);

        Check(csv, SortPathValidator.ValidateCsv(csv.Path));
        Check(source, SortPathValidator.ValidateSource(source.Path));

        // What Docker mounts in the container is not there when the mapping is forgotten or mistyped. A folder
        // made in its place would be lost with the container, whoever asked for it.
        var canCreate = config.Edition != AppEdition.Docker;
        var isPreview = args.Command == CliCommands.Preview;
        var startsNew = args.Switch(CliCommands.NewLibrary) == true;
        var problem = SortPathValidator.InspectDestination(source.Path, destination.Path);
        var isMissing = problem is { Code: SortPathProblemCode.DestinationMissing };
        if (!isMissing || (!isPreview && !(startsNew && canCreate)))
        {
            Check(destination, problem, canCreate && isMissing ? " To start a new library there, add --new-library." : "");
        }

        var isNew = isMissing || SortPathValidator.InspectMarker(destination.Path!) is not null;
        if (isNew && !isPreview && !startsNew)
        {
            throw Refused(new SortPathProblem(
                SortPathField.Destination, SortPathProblemCode.DestinationUnmounted,
                $"No sort has left its record (the file {LibraryManifest.FileName}) in the destination folder {destination.Path}. " +
                "If your library is on a drive or share, that is probably not mounted right now, and sorting would fill the disk " +
                "under it. If this is the right folder and the library starts here, add --new-library."));
        }

        var defaults = service.SortOptionsFor(createDestination: false);
        return new SortRequest(csv.Path!, source.Path!, destination.Path!, isNew, defaults with
        {
            Layout = Pick<FolderLayout>(CliCommands.Layout, SortOptions.TryParseFolderLayout) ?? defaults.Layout,
            ComparisonMode = Pick<FileComparisonMode>(CliCommands.Check, SortOptions.TryParseComparisonMode) ?? defaults.ComparisonMode,
            CopyCovers = args.Switch(CliCommands.Covers) ?? defaults.CopyCovers,
            WriteDetails = args.Switch(CliCommands.Details) ?? defaults.WriteDetails,
            MaxParallelism = Pick<CopySpeed>(CliCommands.Speed, SortOptions.TryParseCopySpeed) is { } speed
                ? SortOptions.ParallelismFor(speed, config.NormalParallelism)
                : defaults.MaxParallelism,
            CreateDestination = startsNew && canCreate
        });

        GivenPath Given(SortPathField field, CliOption option, string? fromEnvironment, string? fromSettings) =>
            args.FullPath(option) is { } value ? new GivenPath(field, option, value, PathOrigin.Option)
            : fromEnvironment is not null ? new GivenPath(field, option, Path.GetFullPath(fromEnvironment), PathOrigin.Environment)
            : fromSettings is not null ? new GivenPath(field, option, Path.GetFullPath(fromSettings), PathOrigin.SavedSettings)
            : new GivenPath(field, option, null, PathOrigin.Nowhere);

        void Check(GivenPath given, SortPathProblem? found, string advice = "")
        {
            if (found is not null)
            {
                throw Refused(found with { Message = Explain(given, found, config, settingsPath) + advice });
            }
        }

        // The parser has checked the value already, so that one it lets through is one these know.
        T? Pick<T>(CliOption option, TryParse<T> parse) where T : struct =>
            args.Value(option) is { } value && parse(value, out var picked) ? picked : null;
    }

    private delegate bool TryParse<T>(string? value, out T result);

    private enum PathOrigin
    {
        Nowhere,
        Option,
        Environment,
        SavedSettings
    }

    private sealed record GivenPath(SortPathField Field, CliOption Option, string? Path, PathOrigin Origin);

    /// <summary>The settings file to read, or null when there is none.</summary>
    private static string? SettingsPath(CliArguments args, ServerConfig config)
    {
        if (args.FullPath(CliCommands.SettingsOfSort) is not { } folder)
        {
            return config.SettingsPath;
        }

        // Asked for by name, so not passed over when it is not there, which is most likely a typing mistake.
        var path = Path.Combine(folder, ServeCommand.SettingsFileName);
        return File.Exists(path) ? path : throw Unusable(!SortPathValidator.IsClosed(path)
            ? $"There are no saved settings in {folder} (no {ServeCommand.SettingsFileName})."
            : $"You have no permission to open the saved settings in {folder}." +
              (OperatingSystem.IsLinux() && config.Edition != AppEdition.Docker
                  ? " If they are those of the Linux package's service, start the command with \"sudo -u book-organizer\"."
                  : ""));
    }

    /// <summary>What is wrong with a path, and where it came from, which is where it has to be put right.</summary>
    private static string Explain(GivenPath given, SortPathProblem problem, ServerConfig config, string? settingsPath)
    {
        if (problem.Code == SortPathProblemCode.NotSet)
        {
            return $"{problem.Message} Name it with {given.Option.Name}, or set {ServerConfig.VariableFor(given.Field)}.";
        }

        if (given.Origin == PathOrigin.Environment && config.Edition == AppEdition.Docker)
        {
            // Put right in the volume mapping as often as in the variable.
            return config.Explain(problem).Message;
        }

        var message = problem.Code switch
        {
            SortPathProblemCode.DestinationMissing => $"The destination folder does not exist: {given.Path}",
            SortPathProblemCode.DestinationInsideSource => $"{problem.Message.TrimEnd('.')}: {given.Path}",
            _ => problem.Message
        };
        var from = given.Origin switch
        {
            PathOrigin.Environment => $" (set by {ServerConfig.VariableFor(given.Field)})",
            PathOrigin.SavedSettings => $" (from the settings saved in {settingsPath})",
            _ => ""
        };
        return $"{message}{from}." + (problem.Code == SortPathProblemCode.DestinationMissing ? " Is the drive connected?" : "");
    }

    private static CliFailureException Refused(SortPathProblem problem) => new(RunFailure.From(problem), ExitCodes.UnusablePath);

    private static CliFailureException Unusable(string message) => new(new RunFailure(message, null, null), ExitCodes.UnusablePath);
}
