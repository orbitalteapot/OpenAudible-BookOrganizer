using System.Net;
using AudioFileSorter.Model;
using ManagerApi;
using ManagerApi.Cli;
using ManagerApi.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace AudioFileSorter.Tests;

/// <summary>What is typed after the program's name: how it is read, and what it refuses.</summary>
public class CommandLineTests
{
    [Theory]
    [InlineData("", "serve")]
    [InlineData("--port 8080", "serve")]
    [InlineData("serve", "serve")]
    [InlineData("sort --quiet", "sort")]
    [InlineData("--help", "help")]
    [InlineData("-h", "help")]
    [InlineData("--version", "version")]
    public void Without_a_command_it_is_the_server(string line, string command)
    {
        Assert.Equal(command, Parse(line).Command.Name);
    }

    [Theory]
    [InlineData("--csv /x/books.json")]
    [InlineData("--csv=/x/books.json")]
    [InlineData("--export /x/books.json")]
    [InlineData("--csv /x/books.json --export /x/books.json")]
    public void An_option_can_be_written_in_more_than_one_way(string options)
    {
        Assert.Equal("/x/books.json", Parse($"sort {options}").Value(CliCommands.Csv));
    }

    [Fact]
    public void A_switch_is_on_off_or_not_given()
    {
        Assert.True(Parse("sort --covers").Switch(CliCommands.Covers));
        Assert.False(Parse("sort --no-covers").Switch(CliCommands.Covers));
        Assert.Null(Parse("sort").Switch(CliCommands.Covers));
    }

    [Theory]
    [InlineData("srot", "There is no command \"srot\". Did you mean sort?")]
    [InlineData("xyzzy", "There is no command \"xyzzy\".")]
    [InlineData("help srot", "There is no command \"srot\". Did you mean sort?")]
    [InlineData("sort --surce x", "There is no option --surce. Did you mean --source?")]
    [InlineData("sort --layuot=x", "There is no option --layuot. Did you mean --layout?")]
    [InlineData("--prot 80", "There is no option --prot. Did you mean --port?")]
    [InlineData("sort --frobnicate", "There is no option --frobnicate.")]
    [InlineData("preview --new-library", "\"preview\" has no option --new-library. It belongs to \"sort\".")]
    [InlineData("sort --csv", "--csv needs a value: --csv <file>.")]
    [InlineData("sort --csv --source x", "--csv needs a value: --csv <file>.")]
    [InlineData("sort --source=", "--source needs a value: --source <folder>.")]
    [InlineData("sort --layout", "--layout needs a value: --layout <layout>. Use bookNumber, bookNumberTitle, seriesTitle or authorTitle.")]
    [InlineData("sort --layout seriesTitel", "--layout cannot be \"seriesTitel\". Use bookNumber, bookNumberTitle, seriesTitle or authorTitle. Did you mean seriesTitle?")]
    [InlineData("sort --check fast", "--check cannot be \"fast\". Use quick or full.")]
    [InlineData("sort --json=yes", "--json does not take a value.")]
    [InlineData("sort books.csv", "\"books.csv\" is not an option. A path with spaces in it needs quotes around it.")]
    [InlineData("sort --covers --no-covers", "--covers and --no-covers cannot be used together.")]
    [InlineData("sort --source a --source b", "--source is given twice, with different values.")]
    [InlineData("help sort preview", "Ask for help with one command at a time.")]
    public void What_it_does_not_understand_it_refuses(string line, string message)
    {
        Assert.Equal(message, Assert.Throws<CliUsageException>(() => Parse(line)).Message);
    }

    [Fact]
    public void An_option_nobody_knows_is_refused_by_every_command()
    {
        foreach (var command in CliCommands.All.Where(command => command != CliCommands.HelpCommand))
        {
            Assert.Equal("There is no option --frobnicate.", Refusal("--frobnicate"));
            Assert.Equal("There is no option -x.", Refusal("-x"));
            Assert.Equal("There is no option --hepl. Did you mean --help?", Refusal("--hepl"));

            string Refusal(string option) => Assert.Throws<CliUsageException>(() => Parse($"{command.Name} {option}")).Message;
        }
    }

    /// <summary>The shell puts the home folder in "--data ~/books", but not in "--data=~/books".</summary>
    [Fact]
    public void The_home_folder_can_be_written_as_a_tilde()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal(Path.Combine(home, "library"), Given("~/library"));
        Assert.Equal(Path.GetFullPath(home), Given("~"));
        Assert.Equal(Path.GetFullPath("./~/library"), Given("./~/library"));
        Assert.Equal(Path.GetFullPath("~ann/library"), Given("~ann/library"));
        Assert.Equal(Path.GetFullPath("library~"), Given("library~"));

        Assert.Equal(Path.Combine(home, "data", "settings.json"), Serve("--data=~/data").SettingsPath);
        var config = Serve("--csv=~/books.csv --source=~/books --destination=~/library");
        Assert.Equal(
            (Path.Combine(home, "books.csv"), Path.Combine(home, "books"), Path.Combine(home, "library")),
            (config.CsvPath, config.SourcePath, config.DestinationPath));

        static string? Given(string path) => Parse($"sort --destination={path}").FullPath(CliCommands.Destination);
    }

    /// <summary>A script's variable that is not set arrives as nothing at all, which must not fall back to some other folder.</summary>
    [Fact]
    public void An_empty_path_is_refused()
    {
        Assert.Throws<CliUsageException>(() => CliArguments.Parse(["sort", "--destination", ""]));
        Assert.Throws<CliUsageException>(() => CliArguments.Parse(["sort", "--destination", " "]));
    }

    [Fact]
    public async Task Every_command_is_in_the_help_and_every_option_in_that_of_its_command()
    {
        var (exitCode, overview, _) = await Run("help");
        Assert.Equal(ExitCodes.Done, exitCode);
        foreach (var command in CliCommands.All)
        {
            Assert.Contains($"\n  {command.Name} ", overview);
            Assert.True(command.Notes is null || command.Notes.Split('\n').All(line => line.Length <= 80), command.Name);

            foreach (var line in new[] { $"help {command.Name}", $"{command.Name} --help", $"{command.Name} -h" }.Where(_ => command != CliCommands.HelpCommand))
            {
                var help = await Run(line);
                Assert.Equal(ExitCodes.Done, help.ExitCode);
                Assert.Contains($"Usage: book-organizer {command.Name}", help.Out);
                Assert.All(command.Options.SelectMany(option => option.Names), name => Assert.Contains(name, help.Out));
                Assert.All(help.Out.Split('\n'), text => Assert.True(text.Length <= 80, text));
            }
        }
    }

    [Fact]
    public async Task Help_is_given_even_when_the_rest_is_wrong()
    {
        Assert.Equal(ExitCodes.Done, (await Run("sort --surce x --help")).ExitCode);
    }

    [Fact]
    public async Task It_tells_its_version()
    {
        var (exitCode, output, _) = await Run("version");

        Assert.Equal(ExitCodes.Done, exitCode);
        Assert.Equal($"Book Organizer {AppInfo.Version}", output.Trim());
    }

    // ── serve ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("", null, "http://127.0.0.1:5123")]
    [InlineData("--port 8080", null, "http://127.0.0.1:8080")]
    [InlineData("--host 0.0.0.0", null, "http://0.0.0.0:5123")]
    [InlineData("--host ::1 --port 80", null, "http://[::1]:80")]
    [InlineData("--host localhost", null, "http://localhost:5123")]
    [InlineData("", "http://+:80", "http://+:80")]
    [InlineData("--port 8080", "http://0.0.0.0:5123", "http://0.0.0.0:8080")]
    [InlineData("--port 8080", "http://+:80;http://[::]:80", "http://+:8080")]
    [InlineData("--host 127.0.0.1", "http://0.0.0.0:9000", "http://127.0.0.1:9000")]
    [InlineData("--port 8080", "nonsense", "http://127.0.0.1:8080")]
    [InlineData("--host 0.0.0.0", "http://127.0.0.1:9000a", "http://0.0.0.0:5123")]
    public void The_address_of_the_server_can_be_given_in_part(string options, string? urls, string expected)
    {
        Assert.Equal(expected, Serve(options, ("ASPNETCORE_URLS", urls)).BindUrl);
    }

    /// <summary>The web server takes any name to mean every address there is.</summary>
    [Theory]
    [InlineData("--host nas.local")]
    [InlineData("--host *")]
    [InlineData("--port 0")]
    [InlineData("--port 70000")]
    [InlineData("--port http")]
    public void An_address_that_cannot_be_listened_on_is_refused(string options)
    {
        Assert.Throws<CliUsageException>(() => Serve(options));
    }

    [Fact]
    public void The_server_keeps_its_settings_and_history_in_the_data_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "data");

        var config = Serve($"--data {folder}", ("OABO_SETTINGS_PATH", "/elsewhere/settings.json"));

        Assert.Equal(Path.Combine(folder, "settings.json"), config.SettingsPath);
        Assert.Equal(Path.Combine(folder, "history.json"), config.HistoryPath);
    }

    [Fact]
    public void Paths_given_to_the_server_are_fixed_and_messages_name_the_option()
    {
        var config = Serve("--csv books.csv --source nowhere", ("DESTINATION_PATH", "/library"), ("OABO_EDITION", "server"));

        Assert.True(config.PathsLocked);
        Assert.Equal(Path.GetFullPath("books.csv"), config.CsvPath);
        Assert.Equal("/library", config.DestinationPath);
        Assert.EndsWith("nowhere (set by --source).", config.Explain(SortPathValidator.ValidateSource(config.SourcePath)!).Message);
        Assert.EndsWith("(set by DESTINATION_PATH).", config.Explain(SortPathValidator.InspectDestination(null, config.DestinationPath)!).Message);
    }

    /// <summary>One path fixes them all, so the page would have no way to choose the missing ones.</summary>
    [Fact]
    public void The_server_wants_all_of_the_paths_or_none()
    {
        Assert.Throws<CliUsageException>(() => Serve("--source books"));
    }

    [Fact]
    public void A_port_another_program_has_ends_the_server_with_a_plain_failure()
    {
        using var other = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;

        Assert.Equal(ExitCodes.Failed, CommandLine.Run(["serve", "--port", $"{port}"], Variables()));
    }

    [Theory]
    [InlineData("http://127.0.0.1:99999", "The port in \"http://127.0.0.1:99999\" has to be a number from 1 to 65535.")]
    [InlineData("http://127.0.0.1:99999999999", "The port in \"http://127.0.0.1:99999999999\" has to be a number from 1 to 65535.")]
    [InlineData("http://127.0.0.1:5123a", "The port in \"http://127.0.0.1:5123a\" has to be a number from 1 to 65535.")]
    [InlineData("http://[::1]:5123a", "The port in \"http://[::1]:5123a\" has to be a number from 1 to 65535.")]
    [InlineData("http://127.0.0.1:0;http://127.0.0.1:-1", "The port in \"http://127.0.0.1:-1\" has to be a number from 1 to 65535.")]
    [InlineData("http://0.0.0.0:5123/books", "\"http://0.0.0.0:5123/books\" has to end after the port, without \"/books\".")]
    [InlineData("ftp://127.0.0.1:5123", "\"ftp://127.0.0.1:5123\" has to start with http://.")]
    [InlineData("5123", "\"5123\" is not an address. Use one like http://127.0.0.1:5123.")]
    public async Task An_address_the_web_server_cannot_use_ends_the_server_with_the_reason(string urls, string reason)
    {
        Assert.Equal(reason, BookOrganizerServer.AddressProblem(urls));
        Assert.Equal(ExitCodes.Failed, CommandLine.Run(["serve"], Variables(("ASPNETCORE_URLS", urls))));

        var (exitCode, output, error) = await Run("health", ("ASPNETCORE_URLS", urls));
        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.Empty(output);
        Assert.Equal($"The Book Organizer is not running at {urls}: {reason}", error.TrimEnd());
    }

    /// <summary>The web server takes it for a name, and would open the page to the whole network.</summary>
    [Theory]
    [InlineData("http://300.1.1.1:5123")]
    [InlineData("http://127.0.0.l:5123")]
    [InlineData("http://127.0.0.1.:5123")]
    [InlineData("http://127.0.0.1 :5123")]
    [InlineData("http://[::1:5123")]
    [InlineData("http://[127.0.0.1]:5123")]
    [InlineData("http://::1")]
    public void A_mistyped_ip_address_is_not_taken_for_a_name(string url)
    {
        Assert.Equal($"\"{url}\" is not an address. Use one like http://127.0.0.1:5123.", BookOrganizerServer.AddressProblem(url));
    }

    /// <summary>Only the web server itself finds out about this one.</summary>
    [Fact]
    public void An_address_that_leaves_no_way_to_listen_is_a_plain_failure_too()
    {
        Assert.Equal(ExitCodes.Failed, CommandLine.Run(["serve"], Variables(("ASPNETCORE_URLS", "http://localhost:0"))));
    }

    [Theory]
    [InlineData("http://0.0.0.0:5123")]
    [InlineData("http://+:80;http://[::]:80/")]
    [InlineData("HTTPS://*:443")]
    [InlineData("http://127.0.0.1:0")]
    [InlineData("http://unix:/run/books.sock")]
    [InlineData("http://pipe:/books")]
    [InlineData("http://::1:5123")]
    [InlineData("http://[fe80::1%1]:5123")]
    [InlineData("http://localhost")]
    [InlineData("http://nas:5123")]
    [InlineData("http://book_server-2:5123")]
    [InlineData("http://3dprinter.local:5123")]
    [InlineData("http://bücher.example:5123")]
    public void Any_other_address_is_left_to_the_web_server(string urls)
    {
        if (OperatingSystem.IsWindows() && urls.Contains("unix:"))
        {
            // Such a path is no path there.
            return;
        }

        Assert.Null(BookOrganizerServer.AddressProblem(urls));
    }

    // ── health ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("http://0.0.0.0:5123", "http://127.0.0.1:5123")]
    [InlineData("http://+:80", "http://127.0.0.1:80")]
    [InlineData("http://*:8080/;http://localhost:1", "http://127.0.0.1:8080")]
    [InlineData("http://[::]:5123", "http://[::1]:5123")]
    [InlineData("http://::1:5123", "http://[::1]:5123")]
    [InlineData("http://nas:5123", "http://nas:5123")]
    [InlineData("http://192.168.1.5:5123", "http://192.168.1.5:5123")]
    [InlineData("nonsense", "http://127.0.0.1:5123")]
    public void The_server_is_looked_for_where_it_listens(string bindUrl, string expected)
    {
        Assert.Equal(expected, HealthCommand.LocalAddress(bindUrl));
    }

    [Theory]
    [InlineData("""{"status":"ok"}""", 200, ExitCodes.Done)]
    [InlineData("""{"status":"broken"}""", 200, ExitCodes.Failed)]
    [InlineData("<html>some other program</html>", 200, ExitCodes.Failed)]
    [InlineData("""{"status":"ok"}""", 500, ExitCodes.Failed)]
    public async Task Only_the_organizer_itself_counts_as_healthy(string body, int status, int expected)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/api/health", () => Results.Text(body, "application/json", statusCode: status));
        await server.StartAsync();

        Assert.Equal(expected, (await Run($"health --url {server.Urls.Single()}/")).ExitCode);
    }

    [Fact]
    public async Task A_server_that_is_not_there_is_not_healthy()
    {
        var (exitCode, output, error) = await Run("health", ("ASPNETCORE_URLS", $"http://0.0.0.0:{FreePort()}"));

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.Empty(output);
        Assert.Contains("is not running at http://127.0.0.1:", error);
    }

    [Fact]
    public async Task An_address_without_a_scheme_is_refused()
    {
        Assert.Equal(ExitCodes.WrongUsage, (await Run("health --url localhost:5123")).ExitCode);
    }

    // ── update ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("4.0.0", ExitCodes.UpdateAvailable, "Book Organizer 4.1.0 is available. This is 4.0.0.")]
    [InlineData("4.1.0", ExitCodes.Done, "Book Organizer 4.1.0 is the newest version.")]
    public async Task It_tells_whether_there_is_a_newer_version(string current, int expected, string firstLine)
    {
        var (exitCode, output, _) = await Update(current, _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """[{"tag_name":"4.1.0","html_url":"https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/4.1.0"}]""")
        });

        Assert.Equal(expected, exitCode);
        Assert.StartsWith(firstLine, output);
        Assert.Equal(expected == ExitCodes.UpdateAvailable, output.Contains("releases/latest/download/install."));
    }

    [Theory]
    [InlineData("4.0.0")]
    [InlineData("0.0.0-dev")]
    public async Task A_check_that_finds_nothing_out_is_a_failure(string current)
    {
        var (exitCode, output, error) = await Update(current, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.Empty(output);
        Assert.NotEmpty(error);
    }

    private static async Task<(int ExitCode, string Out, string Error)> Update(string current, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var settings = new SettingsService(
            new ServerConfig { Edition = AppEdition.Server }, new SettingsStore(null, NullLogger<SettingsStore>.Instance), TimeProvider.System);
        using var updates = new UpdateService(
            settings, new StubHttpClients(new StubHttpHandler { Answer = answer }), TimeProvider.System, NullLogger<UpdateService>.Instance, current);
        var console = new CliConsole(new StringWriter(), new StringWriter());
        return (await UpdateCommand.RunAsync(updates, console), console.Out.ToString()!, console.Error.ToString()!);
    }

    // ── What is printed ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(999, "999 bytes")]
    [InlineData(1500, "1.5 KB")]
    [InlineData(2000, "2 KB")]
    [InlineData(24_100_000, "24 MB")]
    [InlineData(999_600_000, "1 GB")]
    [InlineData(4_240_000_000, "4.2 GB")]
    [InlineData(1_234_000_000_000_000, "1,234 TB")]
    public void Sizes_read_as_they_do_on_the_web_page(long bytes, string expected)
    {
        Assert.Equal(expected, CliText.Bytes(bytes));
    }

    [Theory]
    [InlineData(0.4, "less than a second")]
    [InlineData(1, "1 second")]
    [InlineData(59.9, "59 seconds")]
    [InlineData(61, "1 minute")]
    [InlineData(3600, "1 hour")]
    [InlineData(7500, "2 hours 5 minutes")]
    public void Durations_are_in_words(double seconds, string expected)
    {
        Assert.Equal(expected, CliText.Duration(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData("short", 5, "short")]
    [InlineData("shorter", 5, "shor…")]
    [InlineData("三体三体", 8, "三体三体")]
    [InlineData("三体三体", 7, "三体三…")]
    [InlineData("anything", 0, "")]
    public void A_title_is_cut_to_the_columns_there_are(string text, int columns, string expected)
    {
        Assert.Equal(expected, CliText.Fit(text, columns));
    }

    [Fact]
    public void One_line_is_drawn_over_on_a_terminal_and_wiped_at_the_end()
    {
        var screen = new StringWriter();
        var progress = new ProgressDisplay(screen, redraws: true, listsChanges: true, () => 30, TimeProvider.System);

        progress.Prepare("Reading");
        progress.Report(Progress(1, SortCounts.Empty with { New = 1 }, "Bad\e[2JTitle that is very much longer than the line"));
        progress.Clear();

        Assert.Equal(
            "\rReading\r       \r" +
            $"  New         Bad [2JTitle that is very much longer than the line{Environment.NewLine}" +
            "\r 50% 1 of 2 books  Bad [2JTi…\r                             \r",
            screen.ToString());
    }

    /// <summary>The disk with the log is full, or the terminal was closed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Progress_that_cannot_be_written_stops_nothing(bool isClosed)
    {
        // What .NET makes of an output that was closed from the start.
        var problem = isClosed ? new UnauthorizedAccessException() : (Exception)new IOException("No space left on device");
        var progress = new ProgressDisplay(new BrokenWriter(problem), redraws: false, listsChanges: true, () => 80, TimeProvider.System);

        progress.Prepare("Reading");
        progress.Report(Progress(1, SortCounts.Empty with { New = 1 }, "Title"));
        progress.Clear();
    }

    private static SortProgressInfo Progress(int current, SortCounts counts, string title) => new(2, current, title, counts, [], [], 0);

    private sealed class BrokenWriter(Exception problem) : StringWriter
    {
        public override void WriteLine(string? value) => throw problem;
    }

    private static CliArguments Parse(string line) => CliArguments.Parse(Split(line));

    private static ServerConfig Serve(string options, params (string Name, string? Value)[] environment) =>
        ServeCommand.Configure(Parse($"serve {options}"), ServerConfig.FromEnvironment(Variables(environment)));

    private static async Task<(int ExitCode, string Out, string Error)> Run(string line, params (string Name, string? Value)[] environment)
    {
        var console = new CliConsole(new StringWriter(), new StringWriter());
        var exitCode = await CommandLine.RunAsync(Parse(line), Variables(environment), console);
        return (exitCode, console.Out.ToString()!, console.Error.ToString()!);
    }

    private static string[] Split(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Func<string, string?> Variables(params (string Name, string? Value)[] variables) =>
        name => variables.FirstOrDefault(variable => variable.Name == name).Value;

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
