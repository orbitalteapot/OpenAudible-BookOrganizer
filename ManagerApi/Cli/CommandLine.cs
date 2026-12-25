using System.Text;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>Where the program starts: finds out what it was asked to do and hands over to that.</summary>
public static class CommandLine
{
    /// <param name="read">Looks up an environment variable.</param>
    /// <returns>The exit code; see <see cref="ExitCodes"/>.</returns>
    public static int Run(string[] args, Func<string, string?> read)
    {
        CliArguments parsed;
        try
        {
            parsed = CliArguments.Parse(args);
            if (parsed is { WantsHelp: false } && parsed.Command == CliCommands.Serve)
            {
                // Outside of what the other commands do with the console: this one is also run by services
                // that have none.
                return BookOrganizerServer.Run(parsed.HostArguments, ServeCommand.Configure(parsed, ServerConfig.FromEnvironment(read)));
            }
        }
        catch (CliUsageException ex)
        {
            return Refuse(ex, new CarefreeWriter(Console.Error));
        }

        // Windows would otherwise use the code page of decades ago, and print "?" for half the world's titles.
        // Put back at the end, because the setting is the window's and not this program's.
        var encoding = OperatingSystem.IsWindows() ? UseUtf8() : null;
        try
        {
            return RunAsync(parsed, read, CliConsole.ForThisProcess(read)).GetAwaiter().GetResult();
        }
        finally
        {
            if (encoding is not null)
            {
                Console.OutputEncoding = encoding;
            }
        }
    }

    /// <summary>Everything but the server.</summary>
    internal static async Task<int> RunAsync(CliArguments args, Func<string, string?> read, CliConsole console)
    {
        try
        {
            if (args.WantsHelp)
            {
                console.Out.WriteLine(CliHelp.For(args.Command));
                return ExitCodes.Done;
            }

            switch (args.Command.Name)
            {
                case "sort" or "preview":
                    return await new SortCommand(args, read, console, TimeProvider.System).RunUntilStoppedAsync();
                case "health":
                    return await HealthCommand.RunAsync(args, ServerConfig.FromEnvironment(read), console);
                case "update":
                    return await UpdateCommand.RunAsync(ServerConfig.FromEnvironment(read), console);
                case "version":
                    console.Out.WriteLine($"Book Organizer {AppInfo.Version}");
                    return ExitCodes.Done;
                default:
                    console.Out.WriteLine(CliHelp.Overview());
                    return ExitCodes.Done;
            }
        }
        catch (CliUsageException ex)
        {
            return Refuse(ex, console.Error);
        }
    }

    private static int Refuse(CliUsageException ex, TextWriter error)
    {
        error.WriteLine($"book-organizer: {CliConsole.Clean(ex.Message)}");
        error.WriteLine($"See \"book-organizer help{(ex.Command is null ? "" : $" {ex.Command.Name}")}\".");
        return ExitCodes.WrongUsage;
    }

    /// <returns>What was used before, or null when there is no console to change.</returns>
    private static Encoding? UseUtf8()
    {
        try
        {
            var before = Console.OutputEncoding;
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            return before;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
