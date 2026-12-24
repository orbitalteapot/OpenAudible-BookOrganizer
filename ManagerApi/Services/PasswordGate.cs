using System.Security.Cryptography;
using System.Text;

namespace ManagerApi.Services;

/// <summary>
/// Asks for a name and a password, with HTTP Basic, when the server's environment sets one
/// (OABO_PASSWORD). Basic because every browser asks for it by itself and every script can send it; over
/// anything but the home network it needs HTTPS in front, as it does not hide the password.
/// </summary>
public sealed class PasswordGate
{
    /// <summary>Answered without a password, so that a health check needs none. It says nothing but that the server runs.</summary>
    public const string OpenPath = "/api/health";

    private const string Challenge = "Basic realm=\"Book Organizer\", charset=\"UTF-8\"";

    /// <summary>A digest of the name and the password, or null when none is asked for.</summary>
    private readonly byte[]? _expected;

    public PasswordGate(ServerConfig config)
    {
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

        response.Headers.WWWAuthenticate = Challenge;
        return false;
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
