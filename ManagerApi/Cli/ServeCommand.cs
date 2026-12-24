using System.Net;
using AudioFileSorter.Model;
using ManagerApi.Services;
using Microsoft.AspNetCore.Http;

namespace ManagerApi.Cli;

/// <summary>"serve": the web server, with what the options say in place of what the environment does.</summary>
internal static class ServeCommand
{
    public const string SettingsFileName = "settings.json";

    private const string DefaultPort = "5123";

    /// <exception cref="CliUsageException">An option has a value that cannot be used.</exception>
    public static ServerConfig Configure(CliArguments args, ServerConfig config)
    {
        if (args.Value(CliCommands.DataOfServer) is { } folder)
        {
            config = config with { SettingsPath = Path.Combine(Path.GetFullPath(folder), SettingsFileName) };
        }

        return Listen(args, Paths(args, config));
    }

    private static ServerConfig Paths(CliArguments args, ServerConfig config)
    {
        var options = new Dictionary<SortPathField, CliOption>
        {
            [SortPathField.Csv] = CliCommands.Csv,
            [SortPathField.Source] = CliCommands.Source,
            [SortPathField.Destination] = CliCommands.Destination
        };
        var given = options.Where(option => args.Value(option.Value) is not null).ToDictionary(option => option.Key, option => option.Value.Name);
        if (given.Count == 0)
        {
            return config;
        }

        config = config with
        {
            CsvPath = PathOf(CliCommands.Csv) ?? config.CsvPath,
            SourcePath = PathOf(CliCommands.Source) ?? config.SourcePath,
            DestinationPath = PathOf(CliCommands.Destination) ?? config.DestinationPath,
            PathOptions = given
        };

        // One of them fixes them all, so one that is missing could not be chosen on the page either.
        return config is { CsvPath: not null, SourcePath: not null, DestinationPath: not null }
            ? config
            : throw new CliUsageException(
                "Give --csv, --source and --destination together, or none of them to choose the folders on the web page.", args.Command);

        string? PathOf(CliOption option) => args.Value(option) is { } value ? Path.GetFullPath(value) : null;
    }

    /// <summary>The address to listen on, where an option only replaces its own half of the one in ASPNETCORE_URLS.</summary>
    private static ServerConfig Listen(CliArguments args, ServerConfig config)
    {
        var (host, port) = (args.Value(CliCommands.Host), args.Value(CliCommands.Port));
        if (host is null && port is null)
        {
            return config;
        }

        if (port is not null && !(int.TryParse(port, out var number) && number is > 0 and <= 65535))
        {
            throw new CliUsageException($"--port cannot be \"{port}\". Use a number from 1 to 65535.", args.Command);
        }

        var current = FirstAddress(config.BindUrl);
        return config with
        {
            BindUrl = $"{current?.Scheme ?? "http"}://{(host is null ? current?.Host ?? "127.0.0.1" : HostName(host, args.Command))}:{port ?? current?.Port.ToString() ?? DefaultPort}"
        };
    }

    /// <summary>
    /// Only an address, or localhost. The web server takes any other name to mean every address there is, and
    /// would open the page to the whole network for someone who typed the name of this computer.
    /// </summary>
    private static string HostName(string host, CliCommand command)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var address))
        {
            return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        }

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "localhost"
            : throw new CliUsageException(
                $"--host cannot be \"{host}\". Use an address: 127.0.0.1 for this computer only, or 0.0.0.0 for the whole network.", command);
    }

    /// <summary>The first address in ASPNETCORE_URLS, or null when it is none.</summary>
    public static BindingAddress? FirstAddress(string bindUrl)
    {
        try
        {
            return bindUrl.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(BindingAddress.Parse)
                .FirstOrDefault();
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
