using System.Net;
using Microsoft.Net.Http.Headers;

namespace ManagerApi.Services;

/// <summary>
/// Keeps web sites out of the backend.
///
/// CORS only stops a page from reading an answer; it does not stop a page on any web site from
/// sending a simple GET or POST to the backend, which is enough to start or cancel a sort. So a request
/// that does something must not be a GET, and any other must be JSON, which a browser will not send
/// cross-site without a preflight the CORS policy refuses. That holds for the container as much as for
/// the desktop app.
///
/// The desktop backend also checks where a change comes from, and only answers to its own host
/// names (see <see cref="IsKnownName"/>): without that a site can rebind its own name to 127.0.0.1
/// and read the settings and the library.
/// </summary>
public static class LocalRequestGuard
{
    /// <summary>The Vite dev server, whose page talks to a backend started by hand.</summary>
    public static readonly string[] DevServerOrigins = ["http://localhost:5173", "http://127.0.0.1:5173"];

    /// <summary>
    /// What the desktop window's own page sends: it is loaded from disk, and depending on the Electron
    /// version that is sent as "null", as "file://" or not at all. A web site cannot send these with a
    /// JSON body, because the preflight fails.
    /// </summary>
    private static readonly string[] AppPageOrigins = ["null", "file://"];

    /// <summary>
    /// The name <paramref name="request"/> was sent to, as it was sent. <see cref="HttpRequest.Host"/> turns
    /// "xn--bcher-kva" into "bücher", which is not how a name is allowed, and fails on one it cannot turn.
    /// </summary>
    public static string NameOf(HttpRequest request) => new HostString(request.Headers.Host.ToString()).Host;

    /// <summary>
    /// Whether the name <paramref name="request"/> was sent to can be this server's own. A web site can point
    /// its name at the server's address, and to the browser its page is then the server's own. It cannot do
    /// that with an IP address or localhost.
    ///
    /// A server open to the network, often through a reverse proxy, is reached by names it cannot know, so it
    /// answers to all of them until ALLOWED_HOSTS lists them. The health check always answers, as it says
    /// nothing. What a proxy says in X-Forwarded-Host counts for nothing: such a page can send that as well.
    /// </summary>
    public static bool IsKnownName(HttpRequest request, ServerConfig config)
    {
        if ((config.AllowedHosts is null && !config.IsLoopbackOnly) || request.Path == PasswordGate.OpenPath)
        {
            return true;
        }

        // A browser always names a host; only a simple monitoring tool leaves it out. The dot some write at
        // the end is not part of the name.
        var host = NameOf(request).TrimEnd('.');
        return host.Length == 0 ||
               IPAddress.TryParse(host, out _) ||
               string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               IsAllowedHost(host, config);
    }

    /// <summary>
    /// Why <paramref name="request"/> is refused, or null to let it through.
    ///
    /// Whether a change comes from the app's own page is only checked on the desktop backend, which knows what
    /// that looks like: a container is often reached through a reverse proxy that changes the scheme or
    /// the host name the backend sees, so its own page's origin would not match and every change
    /// would be refused. The JSON rule alone already keeps other sites' requests out there.
    /// </summary>
    public static (int Status, string Error)? Refusal(HttpRequest request, ServerConfig config)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return null;
        }

        var origin = request.Headers.Origin.ToString();
        if (config.IsLoopbackOnly && origin.Length > 0 && !IsAllowedOrigin(origin, request, config))
        {
            return (StatusCodes.Status403Forbidden, "Requests from other web sites are not accepted.");
        }

        return MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) &&
               contentType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) &&
               (!contentType.Charset.HasValue ||
                HeaderUtilities.RemoveQuotes(contentType.Charset).Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            ? null
            : (StatusCodes.Status415UnsupportedMediaType, "Send the request as JSON in UTF-8 (Content-Type: application/json).");
    }

    private static bool IsAllowedOrigin(string origin, HttpRequest request, ServerConfig config)
    {
        return DevServerOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
               AppPageOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
               string.Equals(origin, $"{request.Scheme}://{request.Headers.Host}", StringComparison.OrdinalIgnoreCase) ||
               (Uri.TryCreate(origin, UriKind.Absolute, out var page) && IsAllowedHost(page.IdnHost, config));
    }

    private static bool IsAllowedHost(string host, ServerConfig config) =>
        config.AllowedHosts?.Contains(host, StringComparer.OrdinalIgnoreCase) == true;
}
