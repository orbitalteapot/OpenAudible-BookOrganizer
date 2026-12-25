using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>Looking for new releases: what counts as one, when it asks, and that failing is quiet.</summary>
public class UpdateServiceTests
{
    private const string Page = "https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/";

    [Theory]
    [InlineData("4.1.0", "4.0.9", 1)]
    [InlineData("4.10.0", "4.9.0", 1)]
    [InlineData("4.1.0", "4.1.0-beta.2", 1)]
    [InlineData("4.1.0-beta.10", "4.1.0-beta.9", 1)]
    [InlineData("4.1.0-beta.1", "4.1.0-beta", 1)]
    [InlineData("4.1.0-rc.1", "4.1.0-beta.9", 1)]
    [InlineData("4.1.0-beta", "4.1.0-1", 1)]
    [InlineData("4.1.0", "4.1.0", 0)]
    public void Versions_are_ordered_as_semver_has_them(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(SemanticVersion.Parse(a)!.CompareTo(SemanticVersion.Parse(b))));
        Assert.Equal(-expected, Math.Sign(SemanticVersion.Parse(b)!.CompareTo(SemanticVersion.Parse(a))));
        Assert.Equal(a, SemanticVersion.Parse(a)!.ToString());
    }

    [Theory]
    [InlineData("4.1")]
    [InlineData("4.1.0.0")]
    [InlineData("v4.1.0")]
    [InlineData("4.01.0")]
    [InlineData("4.1.0-")]
    [InlineData("4.1.0\n")]
    [InlineData("4.1.0+build")]
    [InlineData("99999999999.0.0")]
    [InlineData("4.1.0-<script>")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_no_version(string? text)
    {
        Assert.Null(SemanticVersion.Parse(text));
    }

    [Fact]
    public async Task The_newest_release_is_found_wherever_it_is_in_the_list()
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(
            Release("3.9.0"), Release("4.2.0", body: "## New\n* **Covers** in [the library](https://example.com)\n<img src=x>"),
            Release("4.10.0-beta.1", isPreRelease: true), Release("5.0.0", isDraft: true), Release("4.1.0"));

        var status = await updates.Service.CheckNowAsync(CancellationToken.None);

        Assert.Equal("4.2.0", status.LatestVersion);
        Assert.True(status.UpdateAvailable);
        Assert.Equal(Page + "4.2.0", status.ReleaseUrl);
        Assert.Equal("New\n• Covers in the library", status.Notes);
        Assert.Equal(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), status.PublishedUtc);
        Assert.Equal(updates.Time.GetUtcNow().UtcDateTime, status.CheckedUtc);
        Assert.Null(status.Error);
        Assert.Equal(status, updates.Service.GetStatus());
    }

    [Theory]
    [InlineData("4.1.0", "4.0.0", false)]
    [InlineData("4.1.0", "4.2.0-beta.1", false)]
    [InlineData("4.1.0-beta.1", "4.1.0-beta.2", true)]
    [InlineData("4.1.0-beta.1", "4.1.0", true)]
    public async Task Nobody_is_offered_something_older_or_less_finished_than_they_have(string current, string release, bool offered)
    {
        using var updates = new Updates(current);
        updates.Answer(Release(release, isPreRelease: release.Contains('-')));

        Assert.Equal(offered, (await updates.Service.CheckNowAsync(CancellationToken.None)).UpdateAvailable);
    }

    [Theory]
    [InlineData("https://evil.example/releases/tag/9.0.0")]
    [InlineData("http://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/9.0.0")]
    [InlineData("https://github.com/someone/else/releases/tag/9.0.0")]
    [InlineData("https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/../../../someone/else")]
    [InlineData("https://user@github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/9.0.0")]
    [InlineData("https://github.com:8443/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/9.0.0")]
    [InlineData("javascript:alert(1)")]
    [InlineData(null)]
    public async Task A_release_whose_page_is_somewhere_else_does_not_count(string? page)
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(Release("9.0.0", page: page));

        var status = await updates.Service.CheckNowAsync(CancellationToken.None);

        Assert.Null(status.LatestVersion);
        Assert.False(status.UpdateAvailable);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1, null, {}, { \"tag_name\": 5 }]")]
    public async Task An_answer_without_releases_says_nothing(string body)
    {
        using var updates = new Updates("4.0.0");
        updates.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };

        var status = await updates.Service.CheckNowAsync(CancellationToken.None);

        Assert.Null(status.Error);
        Assert.Null(status.LatestVersion);
    }

    [Fact]
    public async Task What_is_sent_is_the_question_and_nothing_else()
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(Release("4.0.0"));

        await updates.Service.CheckNowAsync(CancellationToken.None);

        var (request, body) = Assert.Single(updates.Handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/orbitalteapot/OpenAudible-BookOrganizer/releases?per_page=20", request.RequestUri!.AbsoluteUri);
        Assert.Empty(request.Headers);
        Assert.Empty(body);
    }

    [Fact]
    public async Task Asked_again_too_soon_it_repeats_the_answer_and_later_it_only_asks_what_changed()
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(Release("4.1.0"));
        await updates.Service.CheckNowAsync(CancellationToken.None);
        updates.Time.Advance(TimeSpan.FromSeconds(30));
        await updates.Service.CheckNowAsync(CancellationToken.None);
        Assert.Single(updates.Handler.Requests);

        updates.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotModified);
        updates.Time.Advance(TimeSpan.FromMinutes(1));
        var status = await updates.Service.CheckNowAsync(CancellationToken.None);

        Assert.Equal("\"abc\"", Assert.Single(updates.Handler.Requests[1].Request.Headers.IfNoneMatch).Tag);
        Assert.Equal("4.1.0", status.LatestVersion);
        Assert.Equal(updates.Time.GetUtcNow().UtcDateTime, status.CheckedUtc);
    }

    [Fact]
    public async Task A_check_that_fails_is_only_told_to_who_asked_and_keeps_what_was_known()
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(Release("4.1.0"));
        var known = await updates.Service.CheckNowAsync(CancellationToken.None);
        updates.Time.Advance(TimeSpan.FromHours(1));

        updates.Handler.Answer = _ => throw new HttpRequestException("No route to host");
        Assert.Contains("could not be reached", (await updates.Service.CheckNowAsync(CancellationToken.None)).Error);
        updates.Time.Advance(TimeSpan.FromHours(1));
        updates.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        Assert.Contains("403", (await updates.Service.CheckNowAsync(CancellationToken.None)).Error);
        updates.Time.Advance(TimeSpan.FromHours(1));
        updates.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") };
        Assert.NotNull((await updates.Service.CheckNowAsync(CancellationToken.None)).Error);

        Assert.Equal(known, updates.Service.GetStatus());
    }

    [Fact]
    public async Task It_looks_a_minute_after_the_start_and_then_once_a_day()
    {
        using var updates = new Updates("4.0.0");
        updates.Answer(Release("4.1.0"));
        await updates.Service.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        updates.Time.Advance(TimeSpan.FromSeconds(50));
        await Task.Delay(50);
        Assert.Empty(updates.Handler.Requests);

        await AdvanceUntilRequests(updates, 1, TimeSpan.FromSeconds(5));
        var first = updates.Time.GetUtcNow();
        await AdvanceUntilRequests(updates, 2, TimeSpan.FromMinutes(30));
        Assert.InRange(updates.Time.GetUtcNow() - first, TimeSpan.FromHours(24), TimeSpan.FromHours(27));
        await updates.Service.StopAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData("0.0.0-dev", true)]
    [InlineData("1.0.0", true)]
    [InlineData("nonsense", true)]
    [InlineData("4.0.0", false)]
    public async Task Development_builds_and_whoever_turned_it_off_never_ask(string version, bool isEnabled)
    {
        using var updates = new Updates(version, isEnabled);
        updates.Answer(Release("4.1.0"));
        await updates.Service.StartAsync(CancellationToken.None);
        for (var hour = 0; hour < 30; hour++)
        {
            await Task.Delay(2);
            updates.Time.Advance(TimeSpan.FromHours(1));
        }

        await updates.Service.StopAsync(CancellationToken.None);
        Assert.Empty(updates.Handler.Requests);
        Assert.Equal(isEnabled, updates.Service.GetStatus().Enabled);

        // Turned off means not by itself; a development build has nothing to compare.
        var status = await updates.Service.CheckNowAsync(CancellationToken.None);
        Assert.Equal(isEnabled ? 0 : 1, updates.Handler.Requests.Count);
        Assert.Equal(isEnabled, status.Error is not null);
    }

    [Fact]
    public void Notes_are_plain_text_of_a_limited_length()
    {
        Assert.Equal("a < b\n\ncode and bold", ReleaseNotes.ToPlainText("<!-- hidden -->a < b\r\n\r\n\r\n\r\n`code` and **bold**\0", 4000));
        Assert.Equal(
            "Set SORT_INTERVAL (6h or 1d), and it is moved, 2 * 3 * 4.\n\ndocker pull x",
            ReleaseNotes.ToPlainText("Set `SORT_INTERVAL` (`6h` or `1d`), and it is *moved*, 2 * 3 * 4.\n\n```sh\ndocker pull x\n```", 4000));
        Assert.Equal("", ReleaseNotes.ToPlainText(null, 4000));

        var cut = ReleaseNotes.ToPlainText(string.Join("\n", Enumerable.Repeat("- a line of notes", 2000)), 4000);
        Assert.InRange(cut.Length, 3000, 4000);
        Assert.EndsWith("a line of notes\n…", cut);
        Assert.InRange(ReleaseNotes.ToPlainText(string.Concat(Enumerable.Repeat("😀", 5000)), 4000).Length, 3990, 4000);
    }

    [Fact]
    public void Notes_keep_what_stands_between_angle_brackets_in_code()
    {
        Assert.Equal(
            "app-<version>-x64.exe, not hidden\n\nsh -s -- --version <version>\n\nMore",
            ReleaseNotes.ToPlainText(
                "`app-<version>-x64.exe`, <b>not</b> <br/>hidden\n\n```sh\nsh -s -- --version <version>\n```\n\n<details open>\nMore\n</details>",
                4000));
    }

    [Fact]
    public void Each_edition_is_told_how_it_is_updated()
    {
        Assert.Equal("docker compose pull && docker compose up -d", UpdateService.HowToUpdate(AppEdition.Docker));
        Assert.Contains("https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.", UpdateService.HowToUpdate(AppEdition.Server));
        // "latest" stays with the last stable release, so somebody who tries a pre-release needs its number.
        var beta = UpdateService.HowToUpdate(AppEdition.Server, SemanticVersion.Parse("4.1.0-beta.2"))!;
        Assert.Contains("https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/download/4.1.0-beta.2/install.", beta);
        Assert.EndsWith("ersion 4.1.0-beta.2", beta);
        Assert.Contains("/latest/", UpdateService.HowToUpdate(AppEdition.Server, SemanticVersion.Parse("4.1.0")));
        Assert.Null(UpdateService.HowToUpdate(AppEdition.Desktop));
        Assert.Null(UpdateService.HowToUpdate(AppEdition.Dev));
    }

    private static async Task AdvanceUntilRequests(Updates updates, int count, TimeSpan step)
    {
        for (var i = 0; i < 100 && updates.Handler.Requests.Count < count; i++)
        {
            updates.Time.Advance(step);
            await Task.Delay(20);
        }

        Assert.Equal(count, updates.Handler.Requests.Count);
    }

    private static object Release(
        string tag, string? page = Page, bool isPreRelease = false, bool isDraft = false, string body = "") => new
    {
        tag_name = tag,
        html_url = page == Page ? Page + tag : page,
        prerelease = isPreRelease,
        draft = isDraft,
        body,
        published_at = "2026-03-01T10:00:00Z"
    };

    private sealed class Updates : IDisposable
    {
        private readonly TestBackend _backend;

        public Updates(string version, bool isEnabled = true)
        {
            _backend = new TestBackend(new ServerConfig { CheckForUpdates = isEnabled }, Time);
            Service = new UpdateService(_backend.Settings, new StubHttpClients(Handler), Time, NullLogger<UpdateService>.Instance, version);
        }

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 3, 5, 12, 0, 0, TimeSpan.Zero));
        public StubHttpHandler Handler { get; } = new();
        public UpdateService Service { get; }

        public void Answer(params object[] releases)
        {
            var body = JsonSerializer.Serialize(releases);
            Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
                Headers = { ETag = new EntityTagHeaderValue("\"abc\"") }
            };
        }

        public void Dispose()
        {
            Service.Dispose();
            _backend.Dispose();
        }
    }
}
