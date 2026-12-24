using AudioFileSorter.Model;

namespace ManagerApi.Cli;

/// <summary>Every command of the program, and the options of each.</summary>
internal static class CliCommands
{
    public static readonly CliOption Help = new("--help", "Show this") { Alias = "-h" };

    // ── The library, for "serve", "sort" and "preview" ──
    public static readonly CliOption Csv = new("--csv", "The library export from OpenAudible, CSV or JSON") { Alias = "--export", ValueName = "file" };
    public static readonly CliOption Source = new("--source", "The folder OpenAudible keeps the books in; it is only read") { ValueName = "folder" };
    public static readonly CliOption Destination = new("--destination", "The folder to sort the books into") { ValueName = "folder" };

    // ── "sort" and "preview" ──
    private static readonly string[] Layouts = [.. Enum.GetValues<FolderLayout>().Select(SortOptions.ToWireValue)];

    public static readonly CliOption Layout = new("--layout", $"How folders are named: {string.Join(", ", Layouts)}")
    {
        ValueName = "layout",
        Choices = Layouts
    };

    public static readonly CliOption Check = new("--check", "How to tell whether a sorted book is out of date: \"quick\" compares its size and a few samples, \"full\" every byte")
    {
        ValueName = "check",
        Choices = [SortOptions.ToWireValue(FileComparisonMode.Quick), SortOptions.ToWireValue(FileComparisonMode.Full)]
    };

    public static readonly CliOption Speed = new("--speed", "\"normal\", or \"gentle\" to copy one book at a time, for a network or USB drive")
    {
        ValueName = "speed",
        Choices = [SortOptions.ToWireValue(CopySpeed.Normal), SortOptions.ToWireValue(CopySpeed.Gentle)]
    };

    public static readonly CliOption Covers = new("--covers", "Copy each book's cover beside it, or do not") { Negation = "--no-covers" };
    public static readonly CliOption Details = new("--details", "Write each book's details beside it (an .opf file), or do not") { Negation = "--no-details" };

    public static readonly CliOption SettingsOfSort = new("--data", "Go by the settings saved in this folder; they are only read") { ValueName = "folder" };
    public static readonly CliOption Json = new("--json", "Print the result as one JSON document; everything else goes to stderr");
    public static readonly CliOption Quiet = new("--quiet", "Print nothing unless something is wrong");
    public static readonly CliOption QuietPreview = Quiet with { Description = "Print only how many books there are of each kind" };
    public static readonly CliOption Verbose = new("--verbose", "List each book that changes, and each one that was not found");

    public static readonly CliOption NewLibrary = new(
        "--new-library", "Sort into a folder that no sort has used before, creating it when it does not exist");

    // ── "serve" ──
    public static readonly CliOption Port = new("--port", "The port of the web page (5123 unless set otherwise)") { ValueName = "number" };

    public static readonly CliOption Host = new(
        "--host", "The address to listen on: 127.0.0.1 for this computer only, which is the default, or 0.0.0.0 for the whole network")
    {
        ValueName = "address"
    };

    public static readonly CliOption DataOfServer = new(
        "--data", "Keep the settings and the history in this folder; without it they are forgotten when the program stops")
    {
        ValueName = "folder"
    };

    // ── "health" ──
    public static readonly CliOption Url = new("--url", "Where the server is; otherwise worked out from ASPNETCORE_URLS") { ValueName = "address" };

    private const string PrecedenceNotes =
        """
        A file or folder that is not given as an option is taken from the environment
        (CSV_PATH, SOURCE_PATH, DESTINATION_PATH), then from the settings saved on the
        web page: those in --data or OABO_SETTINGS_PATH. The other choices go by what
        was saved on the page first, then by the environment (FOLDER_LAYOUT,
        COMPARISON_MODE, COPY_COVERS, WRITE_DETAILS), as they do on the page itself.
        """;

    public static readonly CliCommand Serve = new("serve", "Serve the web page and sort on its schedule (the default)")
    {
        Options = [Port, Host, DataOfServer, Csv, Source, Destination],
        Notes =
            """
            With --csv, --source and --destination the folders are fixed, and the web page
            only shows them. Set a password in OABO_PASSWORD before letting others in with
            --host; the user name is "admin".

            Exit codes: 0 it was told to stop, 1 it could not start, 2 the command is wrong,
            75 another copy is using the same settings.

            Example:
              book-organizer serve --data ~/.local/share/book-organizer
            """
    };

    public static readonly CliCommand Sort = new("sort", "Sort the library once")
    {
        Options = [Csv, Source, Destination, NewLibrary, Layout, Check, Speed, Covers, Details, SettingsOfSort, Verbose, Quiet, Json],
        Notes =
            $"""
            {PrecedenceNotes}

            Options hold for this sort only. The next one without the same --layout moves
            the books back, so choose a layout to stay with on the web page.

            A destination that does not exist, or that no sort has used before, is refused
            without --new-library: it is what an unplugged drive looks like, and sorting
            would fill the disk under it. So leave --new-library out of scheduled jobs.

            Exit codes:
              0    done; a book that is not in the source folder is no failure
              1    the sort failed, or some of the books did
              2    the command is wrong
              3    a file or folder cannot be used
              4    another sort is running for this destination
              130  canceled with Ctrl+C; what was sorted stays sorted

            Examples:
              book-organizer sort --csv books.csv --source Downloads --destination Library
              book-organizer sort --data ~/.local/share/book-organizer --quiet
            """
    };

    public static readonly CliCommand Preview = new("preview", "Show what a sort would do, without changing anything")
    {
        Options = [Csv, Source, Destination, Layout, Check, Speed, Covers, Details, SettingsOfSort, Verbose, QuietPreview, Json],
        Notes =
            $"""
            {PrecedenceNotes}

            Exit codes:
              0    done
              1    it failed, or some of the books would fail
              2    the command is wrong
              3    a file or folder cannot be used
              130  canceled with Ctrl+C

            Example, to see what another layout would move:
              book-organizer preview --layout authorTitle --verbose
            """
    };

    public static readonly CliCommand Health = new("health", "Check that the server is running")
    {
        Options = [Url],
        Notes = "Exit codes: 0 it answers, 1 it does not."
    };

    public static readonly CliCommand Update = new("update", "Look for a new version")
    {
        Notes =
            """
            Asks GitHub, and prints the command that installs the new version. Nothing is
            downloaded or installed.

            Exit codes: 0 this is the newest version, 10 there is a newer one, 1 it could
            not be found out.
            """
    };

    public static readonly CliCommand Version = new("version", "Print the version");

    public static readonly CliCommand HelpCommand = new("help", "Show this, or everything about one command") { Argument = "[command]" };

    public static readonly IReadOnlyList<CliCommand> All = [Serve, Sort, Preview, Health, Update, Version, HelpCommand];

    public static CliCommand? Find(string name) => All.FirstOrDefault(command => command.Name == name);
}
