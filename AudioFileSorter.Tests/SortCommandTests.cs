using System.Diagnostics;
using System.Text.Json;
using AudioFileSorter.Model;
using ManagerApi.Cli;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>"sort" and "preview" on the command line: what they go by, what they refuse, and what they say.</summary>
public sealed class SortCommandTests : IDisposable
{
    private const string Sorted = "Ann Author/First Study/First Study.m4b";

    private readonly TempWorkspace _workspace = new();
    private readonly string _csv;

    public SortCommandTests()
    {
        _workspace.WriteSourceFile("a.m4b");
        _csv = _workspace.WriteCsv("First Study,Ann Author,a", "Second Study,Ann Author,b");
    }

    private string[] Paths => ["--csv", _csv, "--source", _workspace.Source, "--destination", _workspace.Destination];

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public async Task It_sorts_and_tells_how_it_went()
    {
        var (exitCode, output, error) = await Sort([.. Paths, "--new-library"]);

        Assert.Equal(ExitCodes.Done, exitCode);
        Assert.Equal([Sorted], _workspace.DestinationFiles());
        Assert.Empty(error);
        Assert.Equal(
            """
            Reading the library export and looking through the folders…
            Done in less than a second: 2 books in the export.

              New             1
              Updated         0
              Moved           0
              Up to date      0
              Not found       1
              Failed          0

            1 book has no audio in the source folder, usually because it is not downloaded yet.
            Add --verbose to see which.

            """.ReplaceLineEndings(),
            output.ReplaceLineEndings());
    }

    // ── What an unplugged drive looks like ───────────────────────────────────────

    [Fact]
    public async Task A_folder_no_sort_has_used_is_refused_without_new_library()
    {
        var (exitCode, output, error) = await Sort(Paths);

        Assert.Equal(ExitCodes.UnusablePath, exitCode);
        Assert.Empty(output);
        Assert.Contains("probably not mounted", error);
        Assert.Contains("add --new-library", error);
        Assert.Empty(Directory.GetFileSystemEntries(_workspace.Destination));

        await Sort([.. Paths, "--new-library"]);
        Assert.Equal(ExitCodes.Done, (await Sort(Paths)).ExitCode);
    }

    [Fact]
    public async Task A_folder_that_does_not_exist_is_only_made_for_a_new_library()
    {
        Directory.Delete(_workspace.Destination);

        var refused = await Sort(Paths);
        Assert.Equal(ExitCodes.UnusablePath, refused.ExitCode);
        Assert.Contains("Is the drive connected? To start a new library there, add --new-library.", refused.Error);
        Assert.False(Directory.Exists(_workspace.Destination));

        Assert.Equal(ExitCodes.Done, (await Sort([.. Paths, "--new-library"])).ExitCode);
        Assert.Equal([Sorted], _workspace.DestinationFiles());
    }

    /// <summary>It would be lost with the container.</summary>
    [Fact]
    public async Task Inside_a_container_it_is_not_made_at_all()
    {
        Directory.Delete(_workspace.Destination);

        var (exitCode, _, error) = await Sort([.. Paths, "--new-library"], ("OABO_EDITION", "docker"));

        Assert.Equal(ExitCodes.UnusablePath, exitCode);
        Assert.DoesNotContain("--new-library", error);
        Assert.False(Directory.Exists(_workspace.Destination));
    }

    [Fact]
    public async Task An_export_that_is_none_leaves_no_folder_behind()
    {
        Directory.Delete(_workspace.Destination);
        File.WriteAllText(_csv, "nothing,of,the,kind\n1,2,3,4\n");

        var (exitCode, _, error) = await Sort([.. Paths, "--new-library"]);

        Assert.Equal(ExitCodes.UnusablePath, exitCode);
        Assert.Contains("does not look like an OpenAudible export", error);
        Assert.False(Directory.Exists(_workspace.Destination));
    }

    /// <summary>A new library is no help there, and a sort that finds none of the books because of it has not worked.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("destination")]
    public async Task A_folder_the_user_may_not_open_is_said_to_be_that(string which)
    {
        await Sort([.. Paths, "--new-library"]);
        using var closed = TempWorkspace.TryClose(Path.Combine(_workspace.Root, which));
        if (closed is null)
        {
            return;
        }

        foreach (var run in new[] { await Sort([.. Paths, "--quiet"]), await Preview([.. Paths, "--quiet"]) })
        {
            Assert.Equal(ExitCodes.UnusablePath, run.ExitCode);
            Assert.Equal(
                $"book-organizer: The organizer has no permission to open the {which} folder: {Path.Combine(_workspace.Root, which)}.",
                run.Error.TrimEnd());
        }

        Assert.Contains("\"errorCode\":\"notReadable\"", (await Sort([.. Paths, "--json"])).Out);
    }

    // ── Where the settings come from ─────────────────────────────────────────────

    [Fact]
    public async Task Each_path_comes_from_the_first_place_that_has_it()
    {
        var saved = SaveSettings(csvPath: "/saved/books.csv", sourcePath: "/saved/source", destinationPath: _workspace.Destination);

        var (exitCode, _, _) = await Sort(
            ["--csv", _csv, "--new-library"], ("OABO_SETTINGS_PATH", saved), ("CSV_PATH", "/set/books.csv"), ("SOURCE_PATH", _workspace.Source));

        Assert.Equal(ExitCodes.Done, exitCode);
        Assert.Equal([Sorted], _workspace.DestinationFiles());
    }

    [Theory]
    [InlineData("bookNumberTitle", "authorTitle", "seriesTitle", "Ann Author/Studies/Etude")]
    [InlineData(null, "authorTitle", "seriesTitle", "Ann Author/Etude")]
    [InlineData(null, null, "seriesTitle", "Ann Author/Studies/Etude")]
    [InlineData(null, null, null, "Ann Author/Studies/Book 1")]
    public async Task The_layout_is_the_option_then_the_one_on_the_page_then_the_servers(
        string? option, string? onPage, string? variable, string expected)
    {
        File.WriteAllText(_csv, "Title,Author,Series Name,Series Sequence,File name\nEtude,Ann Author,Studies,1,a\n");
        var saved = SaveSettings(folderLayout: onPage);
        string[] layout = option is null ? [] : ["--layout", option];

        var result = await Preview(
            [.. Paths, .. layout, "--json"], ("OABO_SETTINGS_PATH", saved), ("FOLDER_LAYOUT", variable));

        var to = JsonDocument.Parse(result.Out).RootElement.GetProperty("items")[0].GetProperty("to").GetString();
        Assert.Equal(option is null ? expected : "Ann Author/Studies/Book 1 - Etude", to);
    }

    [Fact]
    public async Task Covers_and_details_can_be_turned_on_and_off_for_one_sort()
    {
        _workspace.WriteSourceFile("a.jpg", "cover");
        var saved = SaveSettings(copyCovers: true, writeDetails: false);

        await Sort([.. Paths, "--new-library", "--no-covers", "--details"], ("OABO_SETTINGS_PATH", saved));
        Assert.Equal([Sorted, "Ann Author/First Study/First Study.opf"], _workspace.DestinationFiles());

        await Sort(Paths, ("OABO_SETTINGS_PATH", saved));
        Assert.Contains("Ann Author/First Study/First Study.jpg", _workspace.DestinationFiles());
    }

    [Fact]
    public async Task The_saved_settings_are_only_read()
    {
        var saved = SaveSettings(csvPath: _csv, sourcePath: _workspace.Source, destinationPath: _workspace.Destination);
        var before = File.ReadAllText(saved);

        Assert.Equal(ExitCodes.Done, (await Sort(["--data", Path.GetDirectoryName(saved)!, "--new-library"])).ExitCode);

        Assert.Equal(before, File.ReadAllText(saved));
        Assert.Equal([saved], Directory.GetFiles(Path.GetDirectoryName(saved)!));
    }

    /// <summary>With the defaults in their place, a sort from a schedule would move the whole library to another layout.</summary>
    [Fact]
    public async Task Saved_settings_that_cannot_be_read_stop_the_sort_and_stay_where_they_are()
    {
        var saved = SaveSettings();
        File.WriteAllText(saved, "{ not json");

        var (exitCode, _, error) = await Sort([.. Paths, "--new-library"], ("OABO_SETTINGS_PATH", saved));

        Assert.Equal(ExitCodes.UnusablePath, exitCode);
        Assert.Contains("could not be read", error);
        Assert.Equal([saved], Directory.GetFiles(Path.GetDirectoryName(saved)!));
        Assert.Empty(_workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_data_folder_without_settings_is_refused_but_a_server_that_saved_none_yet_is_not()
    {
        var folder = Path.Combine(_workspace.Root, "empty");

        Assert.Equal(ExitCodes.UnusablePath, (await Sort([.. Paths, "--new-library", "--data", folder])).ExitCode);
        Assert.Equal(ExitCodes.Done, (await Sort([.. Paths, "--new-library"], ("OABO_SETTINGS_PATH", Path.Combine(folder, "settings.json")))).ExitCode);
        Assert.False(Directory.Exists(folder));
    }

    /// <summary>The real program, as a cron job or a service starts it. A wrong command is not a sort that failed.</summary>
    [Theory]
    [InlineData("sort", "--csv=~/books.csv")]
    [InlineData("sort", "--data=~/settings")]
    [InlineData("preview", "--csv=~/books.csv", "--json")]
    [InlineData("serve", "--data=~/settings")]
    public async Task Without_a_home_folder_a_tilde_is_a_wrong_command(string command, params string[] options)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var program = Process.Start(new ProcessStartInfo("dotnet", [typeof(CommandLine).Assembly.Location, command, .. options])
        {
            Environment = { ["HOME"] = Path.Combine(_workspace.Root, "nobody") },
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        var output = program.StandardOutput.ReadToEndAsync();
        var error = await program.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await program.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(ExitCodes.WrongUsage, program.ExitCode);
        Assert.Empty(await output);
        Assert.Contains("there is no home folder for \"~\" to stand for", error);
        Assert.Contains($"See \"book-organizer help {command}\".", error);
    }

    /// <summary>The settings of the Linux package's service are its own, and somebody forgets the "sudo -u".</summary>
    [Fact]
    public async Task Settings_the_user_may_not_open_are_not_called_missing()
    {
        var folder = Path.GetDirectoryName(SaveSettings())!;
        using var closed = TempWorkspace.TryClose(folder);
        if (closed is null)
        {
            return;
        }

        var named = await Sort([.. Paths, "--new-library", "--data", folder]);
        var fromEnvironment = await Sort([.. Paths, "--new-library"], ("OABO_SETTINGS_PATH", Path.Combine(folder, "settings.json")));

        Assert.Equal((ExitCodes.UnusablePath, ExitCodes.UnusablePath), (named.ExitCode, fromEnvironment.ExitCode));
        Assert.Contains($"You have no permission to open the saved settings in {folder}.", named.Error);
        Assert.Equal(OperatingSystem.IsLinux(), named.Error.Contains("sudo -u book-organizer"));
        Assert.Contains("could not be read, so nothing was done", fromEnvironment.Error);
        Assert.Empty(_workspace.DestinationFiles());
    }

    [Fact]
    public async Task Only_variables_a_sort_goes_by_are_warned_about()
    {
        var (_, _, error) = await Sort([.. Paths, "--new-library"], ("COPY_COVERS", "perhaps"), ("SORT_SCHEDULE", "sometimes"));

        Assert.Contains("Warning: COPY_COVERS=\"perhaps\" was ignored", error);
        Assert.DoesNotContain("SORT_SCHEDULE", error);
    }

    [Fact]
    public async Task A_path_that_is_not_there_is_named_with_where_it_came_from()
    {
        var saved = SaveSettings(csvPath: _csv, sourcePath: "/gone", destinationPath: _workspace.Destination);

        Assert.Contains("Name it with --csv, or set CSV_PATH.", (await Sort([])).Error);
        Assert.Contains($"{Path.GetFullPath("/gone")} (from the settings saved in {saved}).", (await Sort([], ("OABO_SETTINGS_PATH", saved))).Error);
        Assert.Contains(
            "(set by CSV_PATH).", (await Sort([], ("CSV_PATH", "/gone.csv"), ("OABO_EDITION", "server"))).Error);
        Assert.Contains(
            "inside the container", (await Sort([], ("CSV_PATH", "/gone.csv"), ("OABO_EDITION", "docker"))).Error);
    }

    // ── What scripts go by ───────────────────────────────────────────────────────

    [Fact]
    public async Task Json_is_the_only_thing_on_stdout()
    {
        var (exitCode, output, error) = await Sort([.. Paths, "--new-library", "--json", "--verbose"]);

        Assert.Equal(ExitCodes.Done, exitCode);
        Assert.Contains("First Study", error);
        var json = JsonDocument.Parse(output).RootElement;
        Assert.Equal("sort", json.GetProperty("command").GetString());
        Assert.Equal(1, json.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(1, json.GetProperty("counts").GetProperty("notFound").GetInt32());
        Assert.Equal("notFound", json.GetProperty("problems")[0].GetProperty("kind").GetString());
        Assert.Equal(_workspace.Destination, json.GetProperty("destinationPath").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("error").ValueKind);
        Assert.False(json.TryGetProperty("items", out _));
        Assert.Empty((await Sort([.. Paths, "--json"])).Error);
    }

    [Fact]
    public async Task A_refused_sort_is_json_too()
    {
        var (exitCode, output, _) = await Sort([.. Paths, "--json"]);

        Assert.Equal(ExitCodes.UnusablePath, exitCode);
        var json = JsonDocument.Parse(output).RootElement;
        Assert.Equal("destinationUnmounted", json.GetProperty("errorCode").GetString());
        Assert.Equal("destinationPath", json.GetProperty("errorField").GetString());
    }

    [Fact]
    public async Task A_book_that_fails_is_a_failure_that_even_a_quiet_sort_tells()
    {
        await Sort([.. Paths, "--new-library"]);
        Assert.Equal((ExitCodes.Done, "", ""), await Sort([.. Paths, "--quiet"]));

        // A folder where the book's file has to go.
        Directory.Delete(Path.Combine(_workspace.Destination, "Ann Author"), recursive: true);
        Directory.CreateDirectory(Path.Combine(_workspace.Destination, Sorted));
        _workspace.WriteDestinationFile($"{Sorted}/in the way", "x");
        var (exitCode, output, _) = await Sort([.. Paths, "--quiet"]);

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.StartsWith("  Failed      First Study — Ann Author", output);
        Assert.DoesNotContain("Second Study", output);
    }

    [Theory]
    [InlineData("--quiet")]
    [InlineData("--verbose")]
    [InlineData("--json")]
    public async Task Why_a_book_failed_is_told_however_many_were_never_downloaded(string option)
    {
        // More than a run keeps, and the one that fails is sorted last.
        const int missing = 520;
        var csv = _workspace.WriteCsv([.. Enumerable.Range(1, missing).Select(i => $"Missing {i},Ann Author,m{i}"), "First Study,Ann Author,a"]);
        _workspace.WriteDestinationFile("Ann Author", "a file where the author's folder has to go");
        string[] options = ["--csv", csv, "--source", _workspace.Source, "--destination", _workspace.Destination, "--speed", "gentle", option];

        var sort = await Sort([.. options, "--new-library"]);
        var preview = await Preview(options);

        Assert.Equal((ExitCodes.Failed, ExitCodes.Failed), (sort.ExitCode, preview.ExitCode));
        foreach (var output in new[] { sort.Out, preview.Out })
        {
            if (option == "--json")
            {
                var json = JsonDocument.Parse(output).RootElement;
                Assert.Equal((SortSummary.MaxReportedProblems, missing + 1), (json.GetProperty("problems").GetArrayLength(), json.GetProperty("problemCount").GetInt32()));
                Assert.Contains(json.GetProperty("problems").EnumerateArray(), problem => problem.GetProperty("kind").GetString() == "failed");
                continue;
            }

            var lines = output.ReplaceLineEndings("\n").Split('\n');
            var failed = Array.LastIndexOf(lines, "  Failed      First Study — Ann Author");
            Assert.True(failed >= 0, output);
            Assert.StartsWith("              Could not copy the file: ", lines[failed + 1]);
            Assert.Equal(option == "--verbose" ? missing : 0, lines.Count(line => line.StartsWith("  Not found   Missing ", StringComparison.Ordinal)));
            Assert.DoesNotContain("more.", output);
        }
    }

    [Fact]
    public async Task Why_a_book_failed_is_told_before_what_is_only_worth_knowing()
    {
        const int noted = 25;
        for (var i = 0; i < noted; i++)
        {
            _workspace.WriteSourceFile($"n{i}.m4b", "download");
            _workspace.WriteDestinationFile($"Ann Author/Noted {i}/Noted {i}.m4b", "another recording");
        }

        _workspace.WriteDestinationFile("Bob Author", "a file where the author's folder has to go");
        var csv = _workspace.WriteCsv([.. Enumerable.Range(0, noted).Select(i => $"Noted {i},Ann Author,n{i}"), "First Study,Bob Author,a"]);

        var (exitCode, output, _) = await Sort(
            ["--csv", csv, "--source", _workspace.Source, "--destination", _workspace.Destination, "--new-library", "--quiet"]);

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.StartsWith("  Failed      First Study — Bob Author", output);
        Assert.Contains("  … and 6 more. Add --verbose to list them.", output);
    }

    [Fact]
    public async Task Another_sort_for_the_destination_is_told_apart()
    {
        await Sort([.. Paths, "--new-library"]);
        using var other = DestinationLock.Acquire(_workspace.Destination);

        var (exitCode, output, _) = await Sort([.. Paths, "--json"]);

        Assert.Equal(ExitCodes.Busy, exitCode);
        Assert.Equal("destinationBusy", JsonDocument.Parse(output).RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Quiet_and_verbose_do_not_go_together()
    {
        await Assert.ThrowsAsync<CliUsageException>(() => Sort(["--quiet", "--verbose"]));
    }

    // ── Canceling ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_canceled_sort_says_so_and_can_be_done_again()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var (exitCode, output, error) = await Sort([.. Paths, "--new-library"], canceled.Token);

        Assert.Equal(ExitCodes.Canceled, exitCode);
        Assert.Contains("Canceled before the first book.", output);
        Assert.Empty(error);
        Assert.Equal(ExitCodes.Done, (await Sort([.. Paths, "--new-library"])).ExitCode);
    }

    /// <summary>The real program, stopped the way a shell and "docker stop" do it, in the middle of a book.</summary>
    [Theory]
    [InlineData("INT")]
    [InlineData("TERM")]
    [InlineData("HUP")]
    public async Task A_signal_ends_a_sort_tidily(string signal)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // Takes far longer to copy than the test waits, and no room in the source.
        using (var huge = File.Create(Path.Combine(_workspace.Source, "a.m4b")))
        {
            huge.SetLength(1L << 36);
        }

        var program = typeof(CommandLine).Assembly.Location;
        using var sort = Process.Start(new ProcessStartInfo("dotnet", [program, "sort", .. Paths, "--new-library"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        await TestBackend.WaitUntil(() => _workspace.DestinationFiles().Any(file => file.StartsWith(Sorted)), "the copy to begin");

        using var kill = Process.Start("kill", [$"-{signal}", $"{sort.Id}"]);
        await sort.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(ExitCodes.Canceled, sort.ExitCode);
        Assert.Empty(_workspace.DestinationFiles());
    }

    /// <summary>The real program again, with its log on a full disk or no output at all. What it did is what its exit code tells.</summary>
    [Theory]
    [InlineData("sort", ">/dev/full 2>&1", ExitCodes.Done)]
    [InlineData("sort --json", ">&-", ExitCodes.Done)]
    [InlineData("sort", ">&- 2>&-", ExitCodes.Done)]
    [InlineData("sort --csv nope", "2>&-", ExitCodes.UnusablePath)]
    [InlineData("sort --foo", "2>/dev/full", ExitCodes.WrongUsage)]
    [InlineData("serve --foo", "2>/dev/full", ExitCodes.WrongUsage)]
    [InlineData("version", ">/dev/full", ExitCodes.Done)]
    [InlineData("help", ">&-", ExitCodes.Done)]
    public async Task Output_that_cannot_be_written_changes_nothing(string command, string redirection, int expected)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string[] options = command.Contains("--csv") ? Paths[2..] : command.StartsWith("sort") ? [.. Paths, "--new-library"] : [];
        using var program = Process.Start(new ProcessStartInfo(
            "sh", ["-c", $"exec dotnet \"$0\" {command} \"$@\" {redirection}", typeof(CommandLine).Assembly.Location, .. options])
        {
            // Warned about before anything is sorted.
            Environment = { ["COPY_COVERS"] = "maybe" }
        })!;
        await program.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(expected, program.ExitCode);
        Assert.Equal(command.StartsWith("sort") && expected == ExitCodes.Done ? [Sorted] : [], _workspace.DestinationFiles());
    }

    // ── preview ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_preview_changes_nothing_and_needs_no_library()
    {
        Directory.Delete(_workspace.Destination);

        var (exitCode, output, error) = await Preview(Paths);

        Assert.Equal(ExitCodes.Done, exitCode);
        Assert.Empty(error);
        Assert.False(Directory.Exists(_workspace.Destination));
        Assert.Contains("  New       First Study — Ann Author", output);
        Assert.Contains("            Ann Author/First Study (5 bytes)", output);
        Assert.Contains("Preview of 2 books: 5 bytes to copy. Nothing has been changed.", output);
        Assert.Contains("sort with --new-library", output);
    }

    [Fact]
    public async Task A_long_preview_is_cut_short_unless_it_is_verbose()
    {
        for (var i = 0; i < 30; i++)
        {
            _workspace.WriteSourceFile($"b{i}.m4b");
        }

        var csv = _workspace.WriteCsv([.. Enumerable.Range(0, 30).Select(i => $"Book {i},Author,b{i}")]);
        string[] paths = ["--csv", csv, "--source", _workspace.Source, "--destination", _workspace.Destination];

        Assert.Contains("  … and 10 books more. Add --verbose to list them all.", (await Preview(paths)).Out);
        var verbose = (await Preview([.. paths, "--verbose"])).Out;
        Assert.Contains("Book 29 — Author", verbose);
        Assert.DoesNotContain("more.", verbose);
        Assert.DoesNotContain("Book 0", (await Preview([.. paths, "--quiet"])).Out);
    }

    [Fact]
    public async Task What_a_title_does_to_a_terminal_is_left_out()
    {
        var csv = _workspace.WriteCsv("Evil\e]0;title\a,Ann Author,a");

        var (_, output, _) = await Preview(["--csv", csv, "--source", _workspace.Source, "--destination", _workspace.Destination]);

        Assert.DoesNotContain('\e', output);
        Assert.DoesNotContain('\a', output);
    }

    private string SaveSettings(
        string? csvPath = null, string? sourcePath = null, string? destinationPath = null,
        string? folderLayout = null, bool? copyCovers = null, bool? writeDetails = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_workspace.Root, "settings")).FullName;
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, JsonSerializer.Serialize(
            new { settings = new { csvPath, sourcePath, destinationPath, folderLayout, copyCovers, writeDetails } }));
        return path;
    }

    private static Task<(int ExitCode, string Out, string Error)> Sort(string[] options, params (string Name, string? Value)[] environment) =>
        Run("sort", options, CancellationToken.None, environment);

    private static Task<(int ExitCode, string Out, string Error)> Sort(string[] options, CancellationToken cancellationToken) =>
        Run("sort", options, cancellationToken, []);

    private static Task<(int ExitCode, string Out, string Error)> Preview(string[] options, params (string Name, string? Value)[] environment) =>
        Run("preview", options, CancellationToken.None, environment);

    private static async Task<(int ExitCode, string Out, string Error)> Run(
        string command, string[] options, CancellationToken cancellationToken, (string Name, string? Value)[] environment)
    {
        var console = new CliConsole(new StringWriter(), new StringWriter());
        var sort = new SortCommand(
            CliArguments.Parse([command, .. options]),
            name => environment.FirstOrDefault(variable => variable.Name == name).Value,
            console,
            // Stands still, so that every sort takes less than a second.
            new FakeTimeProvider());
        var exitCode = await sort.RunAsync(cancellationToken);
        return (exitCode, console.Out.ToString()!, console.Error.ToString()!);
    }
}
