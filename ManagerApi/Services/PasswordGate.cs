using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ManagerApi.Services;

/// <summary>
/// Asks for a name and a password, with HTTP Basic, when the server's environment sets one
/// (OABO_PASSWORD). Basic because every browser asks for it by itself and every script can send it; over
/// anything but the home network it needs HTTPS in front, as it does not hide the password.
/// </summary>
public sealed class PasswordGate : IDisposable
{
    /// <summary>Answered without a password, so that a health check needs none. It says nothing but that the server runs.</summary>
    public const string OpenPath = "/api/health";

    private const string Challenge = "Basic realm=\"Book Organizer\", charset=\"UTF-8\"";

    /// <summary>One line at most for so long, however many passwords are tried.</summary>
    internal static readonly TimeSpan LogInterval = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time;
    private readonly ILogger<PasswordGate> _logger;

    private readonly Lock _refusals = new();
    private int _refused;
    private string? _lastRefused;

    /// <summary>Runs from the first refusal until a <see cref="LogInterval"/> without one.</summary>
    private ITimer? _logTimer;

    /// <summary>A digest of the name and the password, or null when none is asked for.</summary>
    private readonly byte[]? _expected;

    public PasswordGate(ServerConfig config, TimeProvider time, ILogger<PasswordGate> logger)
    {
        _time = time;
        _logger = logger;
        _expected = config.Password is null ? null : Digest($"{config.Username}:{config.Password}");
    }

    /// <summary>Lets <paramref name="request"/> through, or adds the header that has the browser ask to <paramref name="response"/>.</summary>
    public bool Admits(HttpRequest request, HttpResponse response)
    {
        if (_expected is null || ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && request.Path == OpenPath))
        {
            return true;
        }

        // Digests are of one length and are compared in full, so how long the answer takes says nothing
        // about how much of the password was right.
        if (Credentials(request.Headers.Authorization.ToString()) is { } given &&
            CryptographicOperations.FixedTimeEquals(Digest(given), _expected))
        {
            return true;
        }

        // Without the header nobody has tried anything: every browser asks like that first.
        if (request.Headers.Authorization.Count > 0)
        {
            CountRefusal(request.HttpContext.Connection.RemoteIpAddress);
        }

        response.Headers.WWWAuthenticate = Challenge;
        return false;
    }

    public void Dispose()
    {
        lock (_refusals)
        {
            _logTimer?.Dispose();
        }
    }

    /// <summary>
    /// Says in the log that somebody is trying passwords. It only says so: behind a reverse proxy everybody has the
    /// proxy's address, so turning an address away would let a stranger's guesses lock the owner out.
    /// </summary>
    private void CountRefusal(IPAddress? address)
    {
        lock (_refusals)
        {
            _lastRefused = (address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address)?.ToString() ?? "an unknown address";
            if (_logTimer is not null)
            {
                _refused++;
                return;
            }

            // Never what was given: a mistyped password is nearly the right one.
            _logger.LogWarning("Wrong user name or password, from {Address}.", _lastRefused);
            _logTimer = _time.CreateTimer(_ => LogRefusals(), null, LogInterval, LogInterval);
        }
    }

    private void LogRefusals()
    {
        lock (_refusals)
        {
            if (_refused == 0)
            {
                _logTimer?.Dispose();
                _logTimer = null;
                return;
            }

            _logger.LogWarning("Wrong user name or password, {Count} more in the last minute, the last from {Address}.", _refused, _lastRefused);
            _refused = 0;
        }
    }

    /// <summary>The "name:password" in an Authorization header, or null when it holds none.</summary>
    private static string? Credentials(string header)
    {
        const string scheme = "Basic ";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(header[scheme.Length..].Trim()));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[] Digest(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}
