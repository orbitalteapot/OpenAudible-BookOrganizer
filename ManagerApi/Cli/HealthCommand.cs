using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ManagerApi.Endpoints;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>"health": asks the server on this computer whether it is well, for Docker and for scripts that wait for it to start.</summary>
internal static class HealthCommand
{
    /// <summary>Well within the ten seconds Docker gives the whole command.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static async Task<int> RunAsync(CliArguments args, ServerConfig config, CliConsole console)
    {
        var server = args.Value(CliCommands.Url) is { } given
            ? Uri.TryCreate(given, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
                ? url.GetLeftPart(UriPartial.Path).TrimEnd('/')
                : throw new CliUsageException($"--url cannot be \"{given}\". Use an address like {ServerConfig.DefaultBindUrl}.", args.Command)
            : null;
        if (server is null)
        {
            // The server does not start with such an address, and there is nothing to ask at it.
            if (BookOrganizerServer.AddressProblem(config.BindUrl) is { } reason)
            {
                return NotRunning(config.BindUrl, reason);
            }

            server = LocalAddress(config.BindUrl);
        }

        string problem;
        try
        {
            // Never through a proxy: the server is on this computer, or somewhere just as near.
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout };
            using var response = await client.GetAsync($"{server}{PasswordGate.OpenPath}");

            // Read as well as counted: whatever else is on that port may answer every address with a page of its own.
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<HealthResponse>() is { Status: "ok" })
            {
                console.Out.WriteLine($"The Book Organizer is running at {server}");
                return ExitCodes.Done;
            }

            problem = $"it answered {(int)response.StatusCode}, which is not what the Book Organizer says";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            problem = ex is JsonException or InvalidOperationException ? "something else is answering there" : ex.Message;
        }
        catch (OperationCanceledException)
        {
            problem = $"no answer within {Timeout.TotalSeconds} seconds";
        }

        return NotRunning(server, problem);

        int NotRunning(string address, string why)
        {
            console.Error.WriteLine($"The Book Organizer is not running at {CliConsole.Clean(address)}: {CliConsole.Clean(why)}");
            return ExitCodes.Failed;
        }
    }

    /// <summary>Where a server that listens on <paramref name="bindUrl"/> can be reached from this computer.</summary>
    public static string LocalAddress(string bindUrl)
    {
        if (ServeCommand.FirstAddress(bindUrl) is not { } address)
        {
            return ServerConfig.DefaultBindUrl;
        }

        if (!IPAddress.TryParse(address.Host is "*" or "+" ? "0.0.0.0" : address.Host, out var ip))
        {
            return $"{address.Scheme}://{address.Host}:{address.Port}";
        }

        // Every address of the computer; its own is one of them.
        ip = ip.Equals(IPAddress.Any) ? IPAddress.Loopback : ip.Equals(IPAddress.IPv6Any) ? IPAddress.IPv6Loopback : ip;

        // Puts the brackets around an IPv6 address, which the web server does without and a request does not.
        return $"{address.Scheme}://{new IPEndPoint(ip, address.Port)}";
    }
}
