using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ManagerApi.Services;

/// <summary>What GET /api/update returns.</summary>
/// <param name="LatestVersion">The newest release this copy could move to, or null when it is not known.</param>
/// <param name="UpdateAvailable">Whether that is newer than <paramref name="CurrentVersion"/>.</param>
/// <param name="ReleaseUrl">The release's page on GitHub.</param>
/// <param name="Notes">What is new in it, as plain text.</param>
/// <param name="CheckedUtc">When GitHub last answered, or null when it has not since the app started.</param>
/// <param name="Enabled">Whether the app looks by itself.</param>
/// <param name="HowTo">The command that updates this copy, or null when it is not done with one.</param>
/// <param name="Error">Why the check that was just asked for found nothing out. Always null in answer to a GET.</param>
public sealed record UpdateStatus(
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    string? ReleaseUrl,
    string? Notes,
    DateTime? PublishedUtc,
    DateTime? CheckedUtc,
    bool Enabled,
    AppEdition Edition,
    string? HowTo,
    string? Error = null);

/// <summary>A release on GitHub, once everything about it has been checked.</summary>
public sealed record Release(SemanticVersion Version, string Url, string Notes, DateTime? PublishedUtc);

/// <summary>
/// Looks for new releases, for every edition alike: a minute after the start and then once a day, unless
/// that is turned off. It asks GitHub for this project's list of releases and sends nothing about the
/// person, the library or the computer. It only ever tells; nothing is downloaded or installed here.
/// </summary>
public sealed class UpdateService : BackgroundService
{
    /// <summary>The name of the HTTP client, for the host to set up.</summary>
    public const string ClientName = "github";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>A list of releases is well under 1 MB. Anything far larger is not one.</summary>
    public const int MaxResponseBytes = 4 * 1024 * 1024;

    public const int MaxNotesLength = 4000;

    /// <summary>Where the first check leaves the app time to start, and a container that keeps restarting does not hammer GitHub.</summary>
    public static readonly TimeSpan FirstCheckAfter = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);

    /// <summary>At most this much later, so that copies started together do not all ask at the same moment.</summary>
    private static readonly TimeSpan MaxJitter = TimeSpan.FromHours(1);

    /// <summary>A timer does not count the time a laptop sleeps, so the clock is looked at again at least this often.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    /// <summary>Asking by hand more often than this gets the last answer again.</summary>
    public static readonly TimeSpan MinimumBetweenChecks = TimeSpan.FromMinutes(1);

    private static readonly string ReleasesUrl = $"https://api.github.com/repos/{AppInfo.Repository}/releases?per_page=20";

    /// <summary>Where every release has the scripts that install it, and that update it when run again.</summary>
    private const string InstallersUrl = $"{ReleasesPage}/latest/download";

    private const string ReleasesPage = $"https://github.com/{AppInfo.Repository}/releases";

    private readonly SettingsService _settings;
    private readonly IHttpClientFactory _clients;
    private readonly TimeProvider _time;
    private readonly ILogger<UpdateService> _logger;
    private readonly string _currentText;
    private readonly SemanticVersion? _current;

    /// <summary>One check at a time.</summary>
    private readonly SemaphoreSlim _checking = new(1, 1);

    private readonly object _lock = new();
    private Release? _latest;
    private DateTime? _checkedUtc;
    private DateTime? _askedUtc;
    private string? _error;
    private EntityTagHeaderValue? _etag;

    public UpdateService(SettingsService settings, IHttpClientFactory clients, TimeProvider time, ILogger<UpdateService> logger)
        : this(settings, clients, time, logger, AppInfo.Version)
    {
    }

    /// <param name="currentVersion">The version to compare with, for tests.</param>
    internal UpdateService(
        SettingsService settings, IHttpClientFactory clients, TimeProvider time, ILogger<UpdateService> logger, string currentVersion)
    {
        _settings = settings;
        _clients = clients;
        _time = time;
        _logger = logger;
        _currentText = currentVersion;
        _current = IsDevelopmentBuild(currentVersion) ? null : SemanticVersion.Parse(currentVersion);
    }

    /// <summary>What is known now, without asking anyone.</summary>
    public UpdateStatus GetStatus()
    {
        lock (_lock)
        {
            return new UpdateStatus(
                _currentText,
                _latest?.Version.ToString(),
                _latest is not null && _current is not null && _latest.Version.CompareTo(_current) > 0,
                _latest?.Url,
                _latest?.Notes,
                _latest?.PublishedUtc,
                _checkedUtc,
                _settings.Effective.CheckForUpdates,
                _settings.Config.Edition,
                HowToUpdate(_settings.Config.Edition, _latest?.Version));
        }
    }

    /// <summary>
    /// Asks now, because a person did, so also when the app does not look by itself. Unlike a check nobody
    /// asked for, it says when it did not work.
    /// </summary>
    public async Task<UpdateStatus> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (_current is null)
        {
            return GetStatus() with { Error = "This copy was not built from a release, so there is nothing to compare it with." };
        }

        await _checking.WaitAsync(cancellationToken);
        try
        {
            if (_askedUtc is not { } asked || UtcNow() - asked >= MinimumBetweenChecks || UtcNow() < asked)
            {
                await AskAsync(cancellationToken);
            }

            return GetStatus() with { Error = _error };
        }
        finally
        {
            _checking.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_current is null)
        {
            return;
        }

        var next = UtcNow() + FirstCheckAfter;
        try
        {
            while (true)
            {
                var wait = next - UtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait < MaxWait ? wait : MaxWait, _time, stoppingToken);
                    continue;
                }

                if (_settings.Effective.CheckForUpdates)
                {
                    await CheckNowAsync(stoppingToken);
                    next = UtcNow() + CheckEvery + MaxJitter * Random.Shared.NextDouble();
                }
                else
                {
                    // Looked at again soon, in case it is turned on.
                    next = UtcNow() + MaxWait;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is closing.
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _checking.Dispose();
    }

    private async Task AskAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var client = _clients.CreateClient(ClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
            if (_etag is not null)
            {
                request.Headers.IfNoneMatch.Add(_etag);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.NotModified)
            {
                response.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
                var latest = NewestRelease(document.RootElement, includePreReleases: _current!.IsPreRelease);
                lock (_lock)
                {
                    _latest = latest;
                }

                _etag = response.Headers.ETag;
            }

            lock (_lock)
            {
                _checkedUtc = UtcNow();
            }

            _error = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException ||
                                   (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Nothing a person has to do anything about: plenty of servers cannot reach the internet at all.
            _logger.LogDebug(ex, "Could not look for new releases");
            _error = ex is HttpRequestException { StatusCode: { } status }
                ? $"GitHub answered {(int)status} when asked for new releases. Try again later."
                : "GitHub could not be reached to look for new releases. Check the internet connection, then try again.";
        }

        // Not when whoever asked gave up before there was an answer: the next one to ask should get one.
        _askedUtc = UtcNow();
    }

    /// <summary>
    /// The newest release in GitHub's answer, or null when there is none. The answer comes from outside, so
    /// only what looks exactly like one of this project's releases counts: a version that is one, and a
    /// page under this repository. Drafts never count, and pre-releases only for someone who runs one.
    /// </summary>
    public static Release? NewestRelease(JsonElement releases, bool includePreReleases)
    {
        if (releases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return releases.EnumerateArray()
            .Select(release => ReadRelease(release, includePreReleases))
            .OfType<Release>()
            .MaxBy(release => release.Version);
    }

    private static Release? ReadRelease(JsonElement release, bool includePreReleases)
    {
        if (release.ValueKind != JsonValueKind.Object || IsTrue("draft") ||
            SemanticVersion.Parse(Text("tag_name")) is not { } version ||
            ((version.IsPreRelease || IsTrue("prerelease")) && !includePreReleases) ||
            ReleasePage(Text("html_url")) is not { } url)
        {
            return null;
        }

        DateTime? published = DateTime.TryParse(
            Text("published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;
        return new Release(version, url, ReleaseNotes.ToPlainText(Text("body"), MaxNotesLength), published);

        string? Text(string name) =>
            release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        bool IsTrue(string name) => release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    /// <summary><paramref name="address"/> when it is a page under this repository's releases, or null.</summary>
    private static string? ReleasePage(string? address)
    {
        // Compared once parsed, so that "/releases/../../elsewhere" has been resolved to where it leads.
        return Uri.TryCreate(address, UriKind.Absolute, out var url) &&
               url is { Scheme: "https", Host: "github.com", IsDefaultPort: true, UserInfo: "", Query: "", Fragment: "" } &&
               url.AbsolutePath.StartsWith($"/{AppInfo.Repository}/releases/", StringComparison.OrdinalIgnoreCase)
            ? url.AbsoluteUri
            : null;
    }

    /// <summary>A build nobody gave a version: the project's own default, or .NET's.</summary>
    public static bool IsDevelopmentBuild(string version) =>
        SemanticVersion.Parse(version) is not { } parsed || parsed.Core is (0, 0, 0) or (1, 0, 0);

    /// <summary>The command that updates a copy of <paramref name="edition"/> on this computer to <paramref name="latest"/>.</summary>
    public static string? HowToUpdate(AppEdition edition, SemanticVersion? latest = null) => edition switch
    {
        AppEdition.Docker => "docker compose pull && docker compose up -d",
        // "latest" is never a pre-release, so that is asked for by its number.
        AppEdition.Server when latest is { IsPreRelease: true } => OperatingSystem.IsWindows()
            ? $"& ([scriptblock]::Create((irm {ReleasesPage}/download/{latest}/install.ps1))) -Version {latest}"
            : $"curl -fsSL {ReleasesPage}/download/{latest}/install.sh | sh -s -- --version {latest}",
        AppEdition.Server when OperatingSystem.IsWindows() =>
            $"irm {InstallersUrl}/install.ps1 | iex",
        AppEdition.Server => $"curl -fsSL {InstallersUrl}/install.sh | sh",
        _ => null
    };

    private DateTime UtcNow() => _time.GetUtcNow().UtcDateTime;
}
