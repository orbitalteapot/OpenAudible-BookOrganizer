using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ManagerApi.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>
/// Drives the real application host. Each test hands the app its own <see cref="ServerConfig"/>
/// instead of setting environment variables, so tests running side by side cannot see each other's.
/// </summary>
public class ApiEndpointTests
{
    [Fact]
    public async Task Settings_show_locked_paths_and_whether_each_can_be_found()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig
        {
            Edition = AppEdition.Docker,
            CsvPath = Path.Combine(workspace.Root, "missing.csv"),
            SourcePath = workspace.Source,
            // A subfolder of a working mount that nobody has made yet.
            DestinationPath = Path.Combine(workspace.Destination, "Audiobooks"),
            MountPointOf = folder => folder == workspace.Destination ? workspace.Destination : null
        };
        workspace.WriteSourceFile("the-hobbit.m4b");
        await using var app = new ApiFactory(config);
        using var client = app.CreateClient();

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");

        Assert.Equal(config.SourcePath, settings.GetProperty("sourcePath").GetString());
        Assert.True(settings.GetProperty("locks").GetProperty("paths").GetBoolean());
        Assert.False(settings.GetProperty("locks").GetProperty("schedule").GetBoolean());
        Assert.Equal("notFound", settings.GetProperty("pathStatus").GetProperty("csv").GetString());
        Assert.Equal("ok", settings.GetProperty("pathStatus").GetProperty("source").GetString());
        Assert.Equal("notFound", settings.GetProperty("pathStatus").GetProperty("destination").GetString());

        // Each missing server-set path in the words a refused start and the schedule card use.
        var messages = settings.GetProperty("pathMessages");
        Assert.StartsWith($"The library export {config.CsvPath} was not found inside the container", messages.GetProperty("csv").GetString());
        Assert.Equal(JsonValueKind.Null, messages.GetProperty("source").ValueKind);
        Assert.StartsWith($"The folder Audiobooks does not exist inside {workspace.Destination}", messages.GetProperty("destination").GetString());
        Assert.Equal("quick", settings.GetProperty("comparisonMode").GetString());
        Assert.Equal("normal", settings.GetProperty("copySpeed").GetString());
    }

    [Fact]
    public async Task A_locked_path_cannot_be_changed_from_the_page()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(new ServerConfig { CsvPath = "/data/books.csv" });
        using var client = app.CreateClient();

        var response = await client.PutAsJsonAsync("/api/settings", new { csvPath = "/elsewhere.csv" });

        var body = await ExpectStatus(response, HttpStatusCode.BadRequest);
        Assert.Equal("csvPath", body.GetProperty("field").GetString());
        Assert.Contains("CSV_PATH", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Saving_settings_returns_what_is_now_in_force()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var response = await client.PutAsJsonAsync("/api/settings", new
        {
            sourcePath = workspace.Source,
            destinationPath = Path.Combine(workspace.Root, "not-yet"),
            copySpeed = "gentle"
        });

        var body = await ExpectStatus(response, HttpStatusCode.OK);
        Assert.Equal(workspace.Source, body.GetProperty("sourcePath").GetString());
        Assert.Equal("gentle", body.GetProperty("copySpeed").GetString());
        Assert.Equal("notFound", body.GetProperty("pathStatus").GetProperty("destination").GetString());
        Assert.Equal("notSet", body.GetProperty("pathStatus").GetProperty("csv").GetString());
        // Paths the page chose: "Folder not found" says it all, so there is no server wording.
        Assert.Equal(JsonValueKind.Null, body.GetProperty("pathMessages").GetProperty("destination").ValueKind);

        var reloaded = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("gentle", reloaded.GetProperty("copySpeed").GetString());
    }

    [Fact]
    public async Task An_interval_below_the_minimum_is_refused()
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var response = await client.PutAsJsonAsync("/api/settings", new { schedule = new { mode = "interval", intervalMinutes = 5 } });

        var body = await ExpectStatus(response, HttpStatusCode.BadRequest);
        Assert.Equal("schedule", body.GetProperty("field").GetString());
    }

    [Fact]
    public async Task Automatic_sorting_needs_paths_that_work_before_it_can_be_turned_on()
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var response = await client.PutAsJsonAsync("/api/settings", new { schedule = new { mode = "interval", intervalMinutes = 360 } });

        var body = await ExpectStatus(response, HttpStatusCode.BadRequest);
        Assert.Equal("csvPath", body.GetProperty("field").GetString());
    }

    /// <summary>A browser can go on showing the page of version 3 after the update.</summary>
    [Theory]
    [InlineData("""{"scheduleIntervalMinutes":720}""")]
    [InlineData("""{"scheduleIntervalMinutes":null,"keepRunningInBackground":false,"openAtLogin":false}""")]
    public async Task Automatic_sorting_changed_on_the_page_of_version_3_is_refused_rather_than_lost(string change)
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var response = await client.PutAsync("/api/settings", new StringContent(change, Encoding.UTF8, "application/json"));

        var body = await ExpectStatus(response, HttpStatusCode.BadRequest);
        Assert.Contains("Reload the page", body.GetProperty("error").GetString());
        // That page shows a refusal about no one field above everything else.
        Assert.Equal(JsonValueKind.Null, body.GetProperty("field").ValueKind);

        // What else it can change still means the same, and what nobody knows is ignored as before.
        await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { copySpeed = "gentle", someday = 1 }), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sort_interval_off_leaves_automatic_sorting_to_the_page()
    {
        using var workspace = new TempWorkspace();
        var config = ServerConfig.FromEnvironment(name => name == "SORT_INTERVAL" ? "off" : null);
        await using var app = new ApiFactory(config);
        using var client = app.CreateClient();

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.False(settings.GetProperty("locks").GetProperty("schedule").GetBoolean());

        var response = await client.PutAsJsonAsync("/api/settings", new
        {
            csvPath = workspace.WriteCsv(),
            sourcePath = workspace.Source,
            destinationPath = workspace.Destination,
            schedule = new { mode = "interval", intervalMinutes = 720 }
        });
        await ExpectStatus(response, HttpStatusCode.OK);

        var schedule = await client.GetFromJsonAsync<JsonElement>("/api/schedule");
        Assert.Equal(720, schedule.GetProperty("intervalMinutes").GetInt32());
        Assert.False(schedule.GetProperty("locked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, schedule.GetProperty("blockedReason").ValueKind);
    }

    [Fact]
    public async Task An_unreadable_sort_interval_is_shown_as_a_server_warning()
    {
        var config = ServerConfig.FromEnvironment(name => name == "SORT_INTERVAL" ? "6x" : null);
        await using var app = new ApiFactory(config);
        using var client = app.CreateClient();

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");

        Assert.False(settings.GetProperty("locks").GetProperty("schedule").GetBoolean());
        var warning = Assert.Single(settings.GetProperty("serverWarnings").EnumerateArray());
        Assert.StartsWith("SORT_INTERVAL=\"6x\" was ignored", warning.GetString());
    }

    [Fact]
    public async Task A_started_sort_is_running_and_then_finished()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteLargeLibrary(20, 10_000)));
        using var client = app.CreateClient();

        // No body at all: every field of a start request is optional.
        var response = await client.PostAsync("/api/sort/start", EmptyJson());

        var started = await ExpectStatus(response, HttpStatusCode.Accepted);
        Assert.Equal("running", started.GetProperty("state").GetString());
        Assert.Equal("manual", started.GetProperty("trigger").GetString());

        var finished = await WaitForFinish(client);
        Assert.Equal(20, finished.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(0, finished.GetProperty("counts").GetProperty("upToDate").GetInt32());
        Assert.Equal(100, finished.GetProperty("percentage").GetDouble());
        Assert.False(finished.GetProperty("isCanceled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, finished.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task Starting_while_a_sort_runs_is_a_conflict_and_cancel_stops_it()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteEndlessLibrary()));
        using var client = app.CreateClient();

        // One book at a time, so the run is still going when the next requests arrive.
        await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { copySpeed = "gentle" }), HttpStatusCode.OK);
        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.Accepted);

        var second = await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.Conflict);
        Assert.Equal("alreadyRunning", second.GetProperty("code").GetString());

        await ExpectStatus(await client.PostAsync("/api/sort/cancel", EmptyJson()), HttpStatusCode.OK);

        var finished = await WaitForFinish(client);
        Assert.True(finished.GetProperty("isCanceled").GetBoolean());
        await ExpectStatus(await client.PostAsync("/api/sort/cancel", EmptyJson()), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_cancel_sent_by_the_quitting_desktop_app_says_the_app_closed()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteEndlessLibrary()));
        using var client = app.CreateClient();
        await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { copySpeed = "gentle" }), HttpStatusCode.OK);
        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.Accepted);

        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/cancel", new { reason = "appClosing" }), HttpStatusCode.OK);

        var finished = await WaitForFinish(client);
        Assert.True(finished.GetProperty("isCanceled").GetBoolean());
        Assert.Equal("Canceled because the app closed.", finished.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_missing_destination_is_reported_and_only_created_once_confirmed()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var missing = Path.Combine(workspace.Root, "new-destination");
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();
        await ExpectStatus(
            await client.PutAsJsonAsync("/api/settings", new
            {
                csvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
                sourcePath = workspace.Source,
                destinationPath = missing
            }),
            HttpStatusCode.OK);

        var refused = await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.BadRequest);
        Assert.Equal("destinationMissing", refused.GetProperty("code").GetString());
        Assert.Equal("destinationPath", refused.GetProperty("field").GetString());
        Assert.False(Directory.Exists(missing));

        await ExpectStatus(
            await client.PostAsJsonAsync("/api/sort/start", new { createDestination = true }), HttpStatusCode.Accepted);

        var finished = await WaitForFinish(client);
        Assert.Equal(1, finished.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.True(Directory.Exists(missing));
    }

    [Fact]
    public async Task A_destination_set_by_the_server_is_never_created_whoever_asks()
    {
        // In a container that is a forgotten mount; creating it would copy the library into the
        // container, to be lost when it is recreated.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var missing = Path.Combine(workspace.Root, "unmounted", "Audiobooks");
        await using var app = new ApiFactory(
            Locked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"), missing) with { Edition = AppEdition.Docker });
        using var client = app.CreateClient();

        var refused = await ExpectStatus(
            await client.PostAsJsonAsync("/api/sort/start", new { createDestination = true }), HttpStatusCode.BadRequest);

        Assert.Equal("destinationMissing", refused.GetProperty("code").GetString());
        Assert.False(Directory.Exists(missing));

        // Worded for the container's admin, not for someone with a USB drive.
        Assert.Equal(
            $"The destination folder {missing} was not found inside the container. Check the volume mapping for DESTINATION_PATH.",
            refused.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Start_sorting_asks_before_filling_a_destination_that_has_lost_its_marker()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit")));
        using var client = app.CreateClient();
        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.Accepted);
        await WaitForFinish(client);

        // After a reboot the drive is not mounted, and an empty folder stands at the same path.
        Directory.Delete(workspace.Destination, recursive: true);
        Directory.CreateDirectory(workspace.Destination);

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("unmounted", settings.GetProperty("pathStatus").GetProperty("destination").GetString());
        Assert.Contains(LibraryManifest.FileName, settings.GetProperty("pathMessages").GetProperty("destination").GetString());

        var refused = await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.BadRequest);
        Assert.Equal("destinationUnmounted", refused.GetProperty("code").GetString());
        Assert.Empty(workspace.DestinationFiles());

        await ExpectStatus(
            await client.PostAsJsonAsync("/api/sort/start", new { confirmUnmounted = true }), HttpStatusCode.Accepted);
        await WaitForFinish(client);
        Assert.Equal(["Tolkien/The Hobbit/The Hobbit.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Problems_are_listed_with_their_kind_once_the_run_is_finished()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit")));
        using var client = app.CreateClient();

        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { }), HttpStatusCode.Accepted);

        var finished = await WaitForFinish(client);
        var problem = Assert.Single(finished.GetProperty("problems").EnumerateArray());
        Assert.Equal("notFound", problem.GetProperty("kind").GetString());
        Assert.Contains("The Hobbit", problem.GetProperty("book").GetString());
        Assert.Equal(1, finished.GetProperty("counts").GetProperty("notFound").GetInt32());
    }

    [Fact]
    public async Task Loading_the_library_reads_the_export_in_the_settings()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var missing = await ExpectStatus(await client.PostAsync("/api/books/parse", EmptyJson()), HttpStatusCode.BadRequest);
        Assert.Equal("csvPath", missing.GetProperty("field").GetString());
        Assert.Equal("notSet", missing.GetProperty("code").GetString());

        await ExpectStatus(
            await client.PutAsJsonAsync("/api/settings", new { csvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit") }),
            HttpStatusCode.OK);

        var parsed = await ExpectStatus(await client.PostAsync("/api/books/parse", EmptyJson()), HttpStatusCode.OK);
        Assert.Equal(1, parsed.GetProperty("books").GetArrayLength());
        var library = await client.GetFromJsonAsync<JsonElement>("/api/books");
        Assert.Equal(1, library.GetProperty("books").GetArrayLength());
        Assert.Equal(parsed.GetProperty("coverToken").GetString(), library.GetProperty("coverToken").GetString());
    }

    [Fact]
    public async Task The_old_config_and_schedule_endpoints_are_gone()
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/config")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/schedule", new { intervalMinutes = 60 })).StatusCode);
    }

    private static ServerConfig Locked(TempWorkspace workspace, string csvPath, string? destination = null) => new()
    {
        CsvPath = csvPath,
        SourcePath = workspace.Source,
        DestinationPath = destination ?? workspace.Destination
    };

    private static async Task<JsonElement> ExpectStatus(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> WaitForFinish(HttpClient client, string path = "/api/sort/progress")
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var status = await client.GetFromJsonAsync<JsonElement>(path);
            if (status.GetProperty("state").GetString() == "finished")
            {
                return status;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting for {path} to finish.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task The_desktop_backend_refuses_requests_from_web_sites()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(Locked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit")));
        using var client = app.CreateClient();

        // A page on any site can send a simple POST to 127.0.0.1; CORS only hides the answer.
        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/sort/start") { Content = EmptyJson() };
        crossSite.Headers.Add("Origin", "https://evil.example");
        await ExpectStatus(await client.SendAsync(crossSite), HttpStatusCode.Forbidden);

        // Without JSON a browser sends it cross-site with no preflight, so it is refused as well.
        await ExpectStatus(await client.PostAsync("/api/sort/start", null), HttpStatusCode.UnsupportedMediaType);

        // A name rebound to 127.0.0.1 must not be able to read the library.
        using var rebound = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        rebound.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(rebound)).StatusCode);

        Assert.Equal("idle", (await client.GetFromJsonAsync<JsonElement>("/api/sort/progress")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task The_page_of_the_dev_server_and_of_the_desktop_window_may_send_changes()
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        foreach (var origin in new[] { "http://localhost:5173", "null", "file://" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/settings") { Content = JsonContent.Create(new { copySpeed = "gentle" }) };
            request.Headers.Add("Origin", origin);
            await ExpectStatus(await client.SendAsync(request), HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task A_container_refuses_changes_a_web_site_can_send_without_a_preflight()
    {
        using var workspace = new TempWorkspace();
        var config = Locked(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit")) with { BindUrl = "http://0.0.0.0:5123" };
        await using var app = new ApiFactory(config);
        using var client = app.CreateClient();

        // fetch(..., { method: 'POST', mode: 'no-cors' }) from any page: no body, no preflight.
        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/sort/start");
        crossSite.Headers.Add("Origin", "https://evil.example");
        await ExpectStatus(await client.SendAsync(crossSite), HttpStatusCode.UnsupportedMediaType);
        await ExpectStatus(await client.PostAsync("/api/sort/cancel", null), HttpStatusCode.UnsupportedMediaType);

        Assert.Equal("idle", (await client.GetFromJsonAsync<JsonElement>("/api/sort/progress")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_containers_own_page_may_send_changes_through_a_proxy_that_changes_its_address()
    {
        await using var app = new ApiFactory(new ServerConfig { BindUrl = "http://0.0.0.0:5123" });
        using var client = app.CreateClient();

        // TLS ends at the proxy, which forwards plain http under another name.
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/settings") { Content = JsonContent.Create(new { copySpeed = "gentle" }) };
        request.Headers.Add("Origin", "https://books.example.com");
        await ExpectStatus(await client.SendAsync(request), HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_container_answers_to_any_name()
    {
        await using var app = new ApiFactory(new ServerConfig { BindUrl = "http://0.0.0.0:5123" });
        using var client = app.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.Host = "nas.local";
        await ExpectStatus(await client.SendAsync(request), HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("http://0.0.0.0:5123", null)]
    [InlineData("http://0.0.0.0:5123", "secret")]
    [InlineData(ServerConfig.DefaultBindUrl, null)]
    public async Task With_allowed_hosts_set_only_those_names_and_addresses_are_answered(string bindUrl, string? password)
    {
        var config = ServerConfig.FromEnvironment(name => name == "ALLOWED_HOSTS" ? "books.example.com, NAS.local, bücher.example" : null);
        await using var app = new ApiFactory(config with { BindUrl = bindUrl, Password = password });
        // The test server cannot be sent a name like "xn--a", which decodes to nothing.
        app.UseKestrel(0);
        app.StartServer();
        using var client = app.CreateClient();
        var admitted = password is null ? HttpStatusCode.OK : HttpStatusCode.Unauthorized;

        foreach (var host in new[] { "books.example.com", "Books.Example.com:8443", "nas.local.", "xn--bcher-kva.example", "XN--BCHER-KVA.example:80", "localhost:5123", "192.168.1.20:5123", "[fd00::20]:5123" })
        {
            await ExpectStatus(await Get("/api/settings", host), admitted);
        }

        foreach (var host in new[] { "evil.example", "books.example.com.evil.example", "example.com", "192.168.1.20.evil.example", "xn--mnchen-3ya.example", "xn--a" })
        {
            foreach (var path in new[] { "/api/settings", "/", "/api/openapi.json" })
            {
                var refused = await Get(path, host);
                Assert.Empty(refused.Headers.WwwAuthenticate);
                var body = await ExpectStatus(refused, HttpStatusCode.BadRequest);
                Assert.Contains($"\"{host}\"", body.GetProperty("error").GetString());
                Assert.Contains("ALLOWED_HOSTS", body.GetProperty("error").GetString());
            }

            await ExpectStatus(await Get("/api/health", host), HttpStatusCode.OK);
        }

        // Anyone can send this one, so it proves nothing.
        using var forwarded = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        forwarded.Headers.Host = "evil.example";
        forwarded.Headers.Add("X-Forwarded-Host", "books.example.com");
        await ExpectStatus(await client.SendAsync(forwarded), HttpStatusCode.BadRequest);

        Task<HttpResponseMessage> Get(string path, string host)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Host = host;
            return client.SendAsync(request);
        }
    }

    [Fact]
    public async Task A_page_under_an_allowed_name_may_send_changes_to_a_server_only_its_proxy_can_reach()
    {
        await using var app = new ApiFactory(new ServerConfig { AllowedHosts = ["books.example.com", "xn--bcher-kva.example"] });
        using var client = app.CreateClient();

        foreach (var name in new[] { "books.example.com", "xn--bcher-kva.example" })
        {
            await ExpectStatus(await Save(name, $"https://{name}"), HttpStatusCode.OK);
            await ExpectStatus(await Save(name, "https://evil.example"), HttpStatusCode.Forbidden);
            await ExpectStatus(await Save(name, "https://xn--a"), HttpStatusCode.Forbidden);
        }

        Task<HttpResponseMessage> Save(string host, string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, "/api/settings") { Content = JsonContent.Create(new { copySpeed = "gentle" }) };
            request.Headers.Host = host;
            request.Headers.Add("Origin", origin);
            return client.SendAsync(request);
        }
    }

    [Fact]
    public async Task Settings_say_everything_the_page_needs_and_a_part_of_the_schedule_can_be_changed()
    {
        using var workspace = new TempWorkspace();
        await using var app = new ApiFactory(new ServerConfig { Edition = AppEdition.Server });
        using var client = app.CreateClient();

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.True(settings.GetProperty("canBrowse").GetBoolean());
        Assert.Equal(AppInfo.Version, settings.GetProperty("version").GetString());
        Assert.Equal("""{"mode":"off","intervalMinutes":1440,"time":"03:00","day":"sunday"}""", settings.GetProperty("schedule").GetRawText());
        Assert.Equal("bookNumber", settings.GetProperty("folderLayout").GetString());
        Assert.False(settings.GetProperty("copyCovers").GetBoolean());
        Assert.False(settings.GetProperty("writeDetails").GetBoolean());
        Assert.True(settings.GetProperty("checkForUpdates").GetBoolean());

        var response = await client.PutAsJsonAsync("/api/settings", new
        {
            csvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"),
            sourcePath = workspace.Source,
            destinationPath = workspace.Destination,
            folderLayout = "seriesTitle",
            copyCovers = true,
            writeDetails = true,
            checkForUpdates = false,
            schedule = new { mode = "weekly", day = "fri" }
        });

        settings = await ExpectStatus(response, HttpStatusCode.OK);
        Assert.Equal("""{"mode":"weekly","intervalMinutes":1440,"time":"03:00","day":"friday"}""", settings.GetProperty("schedule").GetRawText());
        Assert.Equal("seriesTitle", settings.GetProperty("folderLayout").GetString());
        Assert.True(settings.GetProperty("copyCovers").GetBoolean());

        var schedule = await client.GetFromJsonAsync<JsonElement>("/api/schedule");
        Assert.Equal("weekly", schedule.GetProperty("mode").GetString());
        Assert.Equal("friday", schedule.GetProperty("day").GetString());
        Assert.NotEqual(JsonValueKind.Null, schedule.GetProperty("nextRunUtc").ValueKind);
        Assert.NotEmpty(schedule.GetProperty("timeZone").GetString()!);
        Assert.Equal(JsonValueKind.Null, schedule.GetProperty("watch").ValueKind);

        await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { schedule = new { mode = "changes" } }), HttpStatusCode.OK);
        await TestBackend.WaitUntil(() =>
        {
            schedule = client.GetFromJsonAsync<JsonElement>("/api/schedule").GetAwaiter().GetResult();
            return schedule.GetProperty("watch").GetProperty("lastCheckedUtc").ValueKind != JsonValueKind.Null;
        }, "the first look");
        Assert.Equal("waiting", schedule.GetProperty("watch").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, schedule.GetProperty("nextRunUtc").ValueKind);

        var body = await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { folderLayout = "flat" }), HttpStatusCode.BadRequest);
        Assert.Equal("folderLayout", body.GetProperty("field").GetString());
    }

    [Fact]
    public async Task A_preview_says_what_a_sort_would_do_until_one_has_done_it()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        var destination = Path.Combine(workspace.Root, "not-yet");
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();
        await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new
        {
            csvPath = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit", "Dune,Herbert,dune"),
            sourcePath = workspace.Source,
            destinationPath = destination
        }), HttpStatusCode.OK);

        Assert.Equal("idle", (await client.GetFromJsonAsync<JsonElement>("/api/sort/preview")).GetProperty("state").GetString());
        await ExpectStatus(await client.PostAsync("/api/sort/preview/cancel", EmptyJson()), HttpStatusCode.BadRequest);

        var started = await ExpectStatus(await client.PostAsync("/api/sort/preview", EmptyJson()), HttpStatusCode.Accepted);
        Assert.NotEqual("idle", started.GetProperty("state").GetString());
        var preview = await WaitForFinish(client, "/api/sort/preview");

        Assert.Equal(1, preview.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(1, preview.GetProperty("counts").GetProperty("notFound").GetInt32());
        Assert.Equal(5, preview.GetProperty("bytesToCopy").GetInt64());
        Assert.Equal(2, preview.GetProperty("items").GetArrayLength());
        Assert.Equal("new", preview.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.Equal(1, preview.GetProperty("problemCount").GetInt32());
        Assert.False(preview.GetProperty("isStale").GetBoolean());
        Assert.False(Directory.Exists(destination));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/history")).GetProperty("runs").EnumerateArray());

        await ExpectStatus(await client.PostAsJsonAsync("/api/sort/start", new { createDestination = true }), HttpStatusCode.Accepted);
        await WaitForFinish(client);
        preview = await client.GetFromJsonAsync<JsonElement>("/api/sort/preview");
        Assert.True(preview.GetProperty("isStale").GetBoolean());

        var run = (await client.GetFromJsonAsync<JsonElement>("/api/history")).GetProperty("runs")[0];
        Assert.Equal("manual", run.GetProperty("trigger").GetString());
        Assert.Equal(1, run.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal("notFound", run.GetProperty("problems")[0].GetProperty("kind").GetString());
        Assert.Equal(0, run.GetProperty("repeats").GetInt32());

        using var clear = new HttpRequestMessage(HttpMethod.Delete, "/api/history") { Content = EmptyJson() };
        Assert.Equal(0, (await ExpectStatus(await client.SendAsync(clear), HttpStatusCode.OK)).GetProperty("runs").GetArrayLength());
    }

    [Fact]
    public async Task A_preview_is_refused_during_a_sort_and_when_there_is_nothing_to_look_at()
    {
        using var workspace = new TempWorkspace();
        await using (var app = new ApiFactory(new ServerConfig()))
        {
            using var client = app.CreateClient();
            var body = await ExpectStatus(await client.PostAsync("/api/sort/preview", EmptyJson()), HttpStatusCode.BadRequest);
            Assert.Equal("csvPath", body.GetProperty("field").GetString());
            Assert.Equal("notSet", body.GetProperty("code").GetString());
        }

        await using (var app = new ApiFactory(Locked(workspace, workspace.WriteEndlessLibrary())))
        {
            using var client = app.CreateClient();
            await ExpectStatus(await client.PutAsJsonAsync("/api/settings", new { copySpeed = "gentle" }), HttpStatusCode.OK);
            await ExpectStatus(await client.PostAsync("/api/sort/start", EmptyJson()), HttpStatusCode.Accepted);
            var body = await ExpectStatus(await client.PostAsync("/api/sort/preview", EmptyJson()), HttpStatusCode.Conflict);
            Assert.Equal("alreadyRunning", body.GetProperty("code").GetString());
            await client.PostAsync("/api/sort/cancel", EmptyJson());
        }
    }

    [Fact]
    public async Task The_librarys_files_and_covers_come_from_the_source_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        workspace.WriteSourceFile("secret.txt", "not a picture");
        var csv = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit", "Dune,Herbert,dune");
        await using var app = new ApiFactory(Locked(workspace, csv));
        using var client = app.CreateClient();

        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/books/files")).GetProperty("count").GetInt32());
        var parsed = await ExpectStatus(await client.PostAsync("/api/books/parse", EmptyJson()), HttpStatusCode.OK);
        var token = parsed.GetProperty("coverToken").GetString();

        var files = await client.GetFromJsonAsync<JsonElement>("/api/books/files");
        Assert.Equal([true, false], files.GetProperty("inSource").EnumerateArray().Select(found => found.GetBoolean()));
        Assert.Equal(2, files.GetProperty("count").GetInt32());
        Assert.Equal(token, files.GetProperty("coverToken").GetString());

        var cover = await client.GetAsync($"/api/books/cover?index=0&v={token}");
        Assert.Equal(HttpStatusCode.OK, cover.StatusCode);
        Assert.Equal("picture", await cover.Content.ReadAsStringAsync());
        Assert.Equal("image/jpeg", cover.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", cover.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("max-age=3600, private", cover.Headers.CacheControl!.ToString());

        foreach (var query in new[] { $"index=1&v={token}", $"index=9&v={token}", $"index=-1&v={token}", "index=0&v=old", "" })
        {
            await ExpectStatus(await client.GetAsync($"/api/books/cover?{query}"), HttpStatusCode.NotFound);
        }

        // Read again, the same place may hold another book, so its covers have another address. The page
        // that has the old one open, on another device, still gets its own.
        File.WriteAllText(csv, "Title,Author,File name\nDune,Herbert,dune\nThe Hobbit,Tolkien,the-hobbit\n");
        parsed = await ExpectStatus(await client.PostAsync("/api/books/parse", EmptyJson()), HttpStatusCode.OK);
        var newToken = parsed.GetProperty("coverToken").GetString();
        Assert.NotEqual(token, newToken);
        await ExpectStatus(await client.GetAsync($"/api/books/cover?index=0&v={newToken}"), HttpStatusCode.NotFound);
        foreach (var address in new[] { $"index=1&v={newToken}", $"index=0&v={token}" })
        {
            Assert.Equal("picture", await client.GetStringAsync($"/api/books/cover?{address}"));
        }

        // The same goes for which books are downloaded.
        foreach (var (query, reading, inSource) in new[]
                 {
                     ($"?v={token}", token, new[] { true, false }),
                     ($"?v={newToken}", newToken, [false, true]),
                     ("", newToken, [false, true])
                 })
        {
            files = await client.GetFromJsonAsync<JsonElement>($"/api/books/files{query}");
            Assert.Equal(inSource, files.GetProperty("inSource").EnumerateArray().Select(found => found.GetBoolean()));
            Assert.Equal(reading, files.GetProperty("coverToken").GetString());
        }

        await ExpectStatus(await client.GetAsync("/api/books/files?v=old"), HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Covers_are_found_once_the_source_folder_is_connected(bool emptyStandIn)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        var csv = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit");
        await using var app = new ApiFactory(Locked(workspace, csv));
        using var client = app.CreateClient();
        var parsed = await ExpectStatus(await client.PostAsync("/api/books/parse", EmptyJson()), HttpStatusCode.OK);
        var address = $"/api/books/cover?index=0&v={parsed.GetProperty("coverToken").GetString()}";

        var away = workspace.Source + "-away";
        Directory.Move(workspace.Source, away);
        if (emptyStandIn)
        {
            // What a drive that is not mounted leaves in its place on Linux.
            Directory.CreateDirectory(workspace.Source);
        }

        await ExpectStatus(await client.GetAsync(address), HttpStatusCode.NotFound);

        Assert.Equal(emptyStandIn ? "empty" : "notFound", await SourceStatus());

        if (emptyStandIn)
        {
            Directory.Delete(workspace.Source);
        }

        Directory.Move(away, workspace.Source);
        Assert.Equal("ok", await SourceStatus());
        Assert.Equal("picture", await client.GetStringAsync(address));

        async Task<string?> SourceStatus() =>
            (await ExpectStatus(await client.GetAsync("/api/settings"), HttpStatusCode.OK)).GetProperty("pathStatus").GetProperty("source").GetString();
    }

    [Fact]
    public async Task The_servers_folders_can_be_looked_through_by_name()
    {
        using var workspace = new TempWorkspace();
        foreach (var name in new[] { "Disc 10", "disc 2", "Åse", ".hidden" })
        {
            var created = Directory.CreateDirectory(Path.Combine(workspace.Source, name));
            if (OperatingSystem.IsWindows() && name.StartsWith('.'))
            {
                // A dot is what hides a folder everywhere else.
                created.Attributes |= FileAttributes.Hidden;
            }
        }

        workspace.WriteSourceFile("books.CSV");
        workspace.WriteSourceFile("books.json");
        workspace.WriteSourceFile("private.txt");
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var folder = await ExpectStatus(await client.PostAsJsonAsync("/api/browse", new { path = workspace.Source, files = "export" }), HttpStatusCode.OK);
        Assert.Equal(workspace.Source, folder.GetProperty("path").GetString());
        Assert.Equal(workspace.Root, folder.GetProperty("parent").GetString());
        Assert.False(folder.GetProperty("truncated").GetBoolean());
        Assert.Equal(["Åse", "disc 2", "Disc 10", "books.CSV", "books.json"], Names(folder));
        Assert.Equal("folder", folder.GetProperty("entries")[0].GetProperty("kind").GetString());
        Assert.Equal("file", folder.GetProperty("entries")[4].GetProperty("kind").GetString());
        Assert.Equal(Path.Combine(workspace.Source, "disc 2"), folder.GetProperty("entries")[1].GetProperty("path").GetString());

        Assert.Equal(["Åse", "disc 2", "Disc 10"], Names(await ExpectStatus(await client.PostAsJsonAsync("/api/browse", new { path = workspace.Source }), HttpStatusCode.OK)));

        var home = await ExpectStatus(await client.PostAsync("/api/browse", EmptyJson()), HttpStatusCode.OK);
        Assert.Contains(home.GetProperty("path").GetString(), home.GetProperty("roots").EnumerateArray().Select(root => root.GetString()));

        // Only where nothing is at all can a new folder be made.
        foreach (var (path, code) in new[]
                 {
                     (Path.Combine(workspace.Root, "missing"), "notFound"),
                     (Path.Combine(workspace.Source, "books.json"), null),
                     ("relative/folder", null)
                 })
        {
            var body = await ExpectStatus(await client.PostAsJsonAsync("/api/browse", new { path }), HttpStatusCode.BadRequest);
            Assert.Contains(path, body.GetProperty("error").GetString());
            Assert.Equal(code, body.GetProperty("code").GetString());
        }

        if (!OperatingSystem.IsWindows())
        {
            // A link to a drive that is not mounted: nothing can be made under its name either.
            var link = Path.Combine(workspace.Root, "link");
            Directory.CreateSymbolicLink(link, Path.Combine(workspace.Root, "missing"));
            var body = await ExpectStatus(await client.PostAsJsonAsync("/api/browse", new { path = link }), HttpStatusCode.BadRequest);
            Assert.Equal($"This link does not lead to a folder: {link}", body.GetProperty("error").GetString());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("code").ValueKind);
        }

        static string[] Names(JsonElement folder) =>
            folder.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("name").GetString()!).ToArray();
    }

    [Fact]
    public async Task A_folder_with_a_great_many_others_is_cut_short()
    {
        using var workspace = new TempWorkspace();
        for (var i = 0; i < FolderBrowser.MaxEntries + 1; i++)
        {
            Directory.CreateDirectory(Path.Combine(workspace.Source, $"{i}"));
        }

        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();
        var folder = await ExpectStatus(await client.PostAsJsonAsync("/api/browse", new { path = workspace.Source }), HttpStatusCode.OK);

        Assert.True(folder.GetProperty("truncated").GetBoolean());
        Assert.Equal(FolderBrowser.MaxEntries, folder.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task Folders_cannot_be_looked_through_when_the_server_sets_them()
    {
        await using var app = new ApiFactory(new ServerConfig { SourcePath = "/books" });
        using var client = app.CreateClient();

        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("canBrowse").GetBoolean());
        var body = await ExpectStatus(await client.PostAsync("/api/browse", EmptyJson()), HttpStatusCode.Forbidden);
        Assert.Equal("browseDisabled", body.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(ServerConfig.DefaultBindUrl)]
    [InlineData("http://0.0.0.0:5123")]
    public async Task No_other_web_site_can_have_a_folder_looked_at(string bindUrl)
    {
        // On Windows, looking at \\server\share signs in to that server: the request alone does the harm.
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.Source, "Tolkien"));
        await using var app = new ApiFactory(new ServerConfig { BindUrl = bindUrl });
        using var client = app.CreateClient();

        // An <img>, a sandboxed frame, a frame of a page on disk and a plain page. What a browser says of
        // itself in Sec-Fetch-Site it only says to https and localhost, so none of them has it here.
        foreach (var origin in new[] { null, "null", "file://", "https://evil.example" })
        {
            var asked = await Send(HttpMethod.Get, "/api/browse?path=" + Uri.EscapeDataString(workspace.Source), origin);
            Assert.NotEqual(HttpStatusCode.OK, asked.StatusCode);

            // Everything else a page may send without asking the server first.
            foreach (var type in new[] { "text/plain", "application/x-www-form-urlencoded", "multipart/form-data; boundary=x" })
            {
                var sent = await Send(HttpMethod.Post, "/api/browse", origin, content: $$"""{"path":{{JsonSerializer.Serialize(workspace.Source)}}}""", type);
                Assert.False(sent.IsSuccessStatusCode);
                Assert.DoesNotContain("Tolkien", await sent.Content.ReadAsStringAsync());
            }
        }

        // JSON takes a preflight, which only the dev server's page passes.
        foreach (var origin in new[] { "null", "file://", "https://evil.example" })
        {
            Assert.False((await Preflight(origin)).Headers.Contains("Access-Control-Allow-Origin"));
        }

        Assert.True((await Preflight("http://localhost:5173")).Headers.Contains("Access-Control-Allow-Origin"));

        Task<HttpResponseMessage> Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/browse");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type");
            return client.SendAsync(request);
        }

        Task<HttpResponseMessage> Send(HttpMethod method, string path, string? origin, string? content = null, string? type = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (origin is not null)
            {
                request.Headers.Add("Origin", origin);
            }

            if (content is not null)
            {
                request.Content = new StringContent(content);
                request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type!);
            }

            return client.SendAsync(request);
        }
    }

    [Fact]
    public async Task With_a_password_set_nothing_but_the_health_check_answers_without_it()
    {
        await using var app = new ApiFactory(new ServerConfig { Username = "reader", Password = "pass:wörd", BindUrl = "http://0.0.0.0:5123" });
        using var client = app.CreateClient();

        Assert.Equal("ok", (await client.GetFromJsonAsync<JsonElement>("/api/health")).GetProperty("status").GetString());
        foreach (var path in new[] { "/api/settings", "/api/openapi.json", "/api/healthy", "/", "/index.html" })
        {
            var refused = await client.GetAsync(path);
            await ExpectStatus(refused, HttpStatusCode.Unauthorized);
            Assert.Equal("Basic", Assert.Single(refused.Headers.WwwAuthenticate).Scheme);
        }

        await ExpectStatus(await client.PostAsync("/api/health", EmptyJson()), HttpStatusCode.Unauthorized);
        foreach (var header in new[] { Basic("reader:wrong"), Basic("admin:pass:wörd"), Basic("reader"), "Basic ???", "Bearer abc" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Get(header)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await Get(Basic("reader:pass:wörd"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(Basic("reader:pass:wörd").Replace("Basic", "basic"))).StatusCode);

        Task<HttpResponseMessage> Get(string authorization)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
            return client.SendAsync(request);
        }

        static string Basic(string credentials) => "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(credentials));
    }

    [Fact]
    public async Task Wrong_passwords_are_logged_once_a_minute_and_shut_nobody_out()
    {
        var log = new RecordingLogger<PasswordGate>();
        var time = new FakeTimeProvider();
        await using var app = new ApiFactory(new ServerConfig { Password = "hunter2", CheckForUpdates = false }, log, time: time);
        using var client = app.CreateClient();

        // As every browser starts, which is no attempt at anything.
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(null));
        Assert.Empty(Lines());

        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await Status("admin:hunter3"));
        }

        Assert.Equal(HttpStatusCode.OK, await Status("admin:hunter2"));
        Assert.Single(Lines());

        // The rest is told when the minute is over, whether or not anybody tries again.
        time.Advance(PasswordGate.LogInterval);
        Assert.Equal(2, Lines().Count);
        Assert.Contains("24 more", Lines()[1]);

        time.Advance(PasswordGate.LogInterval * 5);
        Assert.Equal(2, Lines().Count);

        await Status("admin:hunter3");
        Assert.Equal(3, Lines().Count);
        Assert.DoesNotContain(log.Messages, message => message.Contains("hunter"));

        List<string> Lines() => [.. log.Messages.Where(message => message.StartsWith("Wrong user name or password"))];

        async Task<HttpStatusCode> Status(string? credentials)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
            if (credentials is not null)
            {
                request.Headers.Add("Authorization", "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(credentials)));
            }

            return (await client.SendAsync(request)).StatusCode;
        }
    }

    [Fact]
    public async Task No_web_site_can_show_the_page_in_a_frame()
    {
        using var web = new TempWorkspace();
        await using var open = WithWebPage(web);
        await using var closed = new ApiFactory(new ServerConfig { Password = "secret" });
        using var client = open.CreateClient();
        using var refused = closed.CreateClient();

        foreach (var response in new[]
                 {
                     await client.GetAsync("/"), await client.GetAsync("/library"), await client.GetAsync("/assets/index-abc.js"),
                     await client.GetAsync("/api/settings"), await client.GetAsync("/api/nothing"), await refused.GetAsync("/")
                 })
        {
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        }
    }

    [Fact]
    public async Task The_update_status_says_which_copy_this_is()
    {
        await using var app = new ApiFactory(new ServerConfig { Edition = AppEdition.Docker, CheckForUpdates = false });
        using var client = app.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/update");

        Assert.Equal("docker", status.GetProperty("edition").GetString());
        Assert.Equal("docker compose pull && docker compose up -d", status.GetProperty("howTo").GetString());
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.False(status.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal(AppInfo.Version, status.GetProperty("currentVersion").GetString());

        // This is a development build, which never asks anyone, so the check needs no internet.
        var checkedNow = await ExpectStatus(await client.PostAsync("/api/update/check", EmptyJson()), HttpStatusCode.OK);
        Assert.Contains("not built from a release", checkedNow.GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_api_describes_itself()
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();

        var description = await client.GetFromJsonAsync<JsonElement>("/api/openapi.json");

        var operations = description.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Name: $"{operation.Name} {path.Name}", operation.Value)))
            .ToList();
        Assert.Equal(19, operations.Count);
        Assert.All(operations, operation => Assert.False(string.IsNullOrWhiteSpace(operation.Value.GetProperty("summary").GetString()), operation.Name));
        Assert.Equal("OpenAudible Book Organizer", description.GetProperty("info").GetProperty("title").GetString());

        // Whoever follows the description is not refused for something it leaves out.
        var signIn = description.GetProperty("components").GetProperty("securitySchemes").GetProperty("basic");
        Assert.Equal("http", signIn.GetProperty("type").GetString());
        Assert.Equal("basic", signIn.GetProperty("scheme").GetString());
        Assert.True(description.GetProperty("security")[0].TryGetProperty("basic", out _));
        foreach (var (name, operation) in operations)
        {
            var isHealth = name == "get /api/health";
            Assert.Equal(!isHealth, DescribesRefusal(operation, "401"));
            Assert.Equal(isHealth, operation.TryGetProperty("security", out var security) && security.GetArrayLength() == 0);

            var changes = !name.StartsWith("get ", StringComparison.Ordinal);
            Assert.Equal(changes, DescribesRefusal(operation, "403"));
            Assert.Equal(changes, DescribesRefusal(operation, "415"));
            Assert.Equal(changes, operation.TryGetProperty("requestBody", out var body));
            if (changes)
            {
                Assert.True(body.GetProperty("required").GetBoolean(), name);
                Assert.Equal("application/json", Assert.Single(body.GetProperty("content").EnumerateObject()).Name);
            }
        }

        static bool DescribesRefusal(JsonElement operation, string status) =>
            operation.GetProperty("responses").TryGetProperty(status, out var response) &&
            response.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString() ==
            "#/components/schemas/ErrorResponse";
    }

    [Theory]
    [InlineData("PUT", "/api/settings", """{"copyCovers":"yes"}""", "\"copyCovers\" has a value of the wrong kind", "copyCovers")]
    [InlineData("PUT", "/api/settings", """{"schedule":{"intervalMinutes":"often"}}""", "\"schedule.intervalMinutes\" has a value of the wrong kind", "schedule")]
    [InlineData("PUT", "/api/settings", "{bad", "not valid JSON", null)]
    [InlineData("PUT", "/api/settings", """{"copyCovers":tru}""", "not valid JSON", null)]
    [InlineData("PUT", "/api/settings", """{"copyCovers":""", "not valid JSON", null)]
    [InlineData("POST", "/api/sort/start", "[]", "JSON object", null)]
    [InlineData("POST", "/api/browse", "\"/books\"", "JSON object", null)]
    [InlineData("GET", "/api/books/cover?index=x", null, "/api/openapi.json", null)]
    public async Task A_request_that_cannot_be_read_says_what_is_wrong(string method, string path, string? json, string expected, string? field)
    {
        var log = new RecordingLogger<ApiEndpointTests>();
        await using var app = new ApiFactory(new ServerConfig(), log);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (json is not null)
        {
            request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }

        var body = await ExpectStatus(await client.SendAsync(request), HttpStatusCode.BadRequest);

        var error = body.GetProperty("error").GetString()!;
        Assert.Contains(expected, error);
        Assert.Equal(field, body.GetProperty("field").GetString());
        // Names of the program's own types mean nothing to whoever sent the request.
        Assert.DoesNotContain("Nullable", error);
        Assert.DoesNotContain("Request", error);
        // The sender's mistake, not the server's.
        Assert.DoesNotContain(log.Messages, message => message.Contains("exception", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_request_that_is_too_large_says_so()
    {
        await using var app = new ApiFactory(new ServerConfig());
        // Only the real server puts a limit to the size of a request.
        app.UseKestrel(0);
        app.StartServer();
        using var client = app.CreateClient();

        using var large = new HttpRequestMessage(HttpMethod.Put, "/api/settings");
        large.Content = new StringContent(new string(' ', 31_000_000), System.Text.Encoding.UTF8, "application/json");
        // Asks before it sends all of it, as the server hangs up on whoever goes on sending.
        large.Headers.ExpectContinue = true;
        var body = await ExpectStatus(await client.SendAsync(large), HttpStatusCode.RequestEntityTooLarge);
        Assert.Contains("too large", body.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("application/json", HttpStatusCode.OK)]
    [InlineData("application/json; charset=UTF-8", HttpStatusCode.OK)]
    [InlineData("application/json; charset=\"utf-8\"", HttpStatusCode.OK)]
    [InlineData("application/json; charset=klingon", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("application/json; charset=utf-7", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("application/json; charset=utf-16", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("text/plain; charset=utf-8", HttpStatusCode.UnsupportedMediaType)]
    public async Task Only_json_in_utf_8_is_read_and_anything_else_is_told_so(string contentType, HttpStatusCode expected)
    {
        await using var app = new ApiFactory(new ServerConfig());
        using var client = app.CreateClient();
        using var content = new ByteArrayContent("""{"copySpeed":"gentle"}"""u8.ToArray());
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        var body = await ExpectStatus(await client.PutAsync("/api/settings", content), expected);

        if (expected == HttpStatusCode.OK)
        {
            Assert.Equal("gentle", body.GetProperty("copySpeed").GetString());
        }
        else
        {
            Assert.Equal("Send the request as JSON in UTF-8 (Content-Type: application/json).", body.GetProperty("error").GetString());
        }
    }

    [Fact]
    public async Task An_address_the_api_does_not_have_is_an_error_and_not_the_page()
    {
        using var web = new TempWorkspace();
        await using var app = WithWebPage(web);
        using var client = app.CreateClient();

        foreach (var request in new[]
                 {
                     new HttpRequestMessage(HttpMethod.Get, "/api/setings"),
                     new HttpRequestMessage(HttpMethod.Get, "/api"),
                     new HttpRequestMessage(HttpMethod.Get, "/api/sort/start"),
                     new HttpRequestMessage(HttpMethod.Post, "/api/history") { Content = EmptyJson() }
                 })
        {
            var body = await ExpectStatus(await client.SendAsync(request), HttpStatusCode.NotFound);
            Assert.Contains($"{request.Method} {request.RequestUri!.AbsolutePath}", body.GetProperty("error").GetString());
        }

        Assert.Equal("the page", await client.GetStringAsync("/apiary"));
        await ExpectStatus(await client.GetAsync("/api/health"), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/health"))).StatusCode);
    }

    [Theory]
    [InlineData("/", "no-cache")]
    [InlineData("/index.html", "no-cache")]
    [InlineData("/library", "no-cache")]
    [InlineData("/assets/index-abc.js", "max-age=31536000, immutable")]
    public async Task A_browser_asks_for_the_page_again_and_keeps_only_what_never_changes(string address, string caching)
    {
        using var web = new TempWorkspace();
        await using var app = WithWebPage(web);
        using var client = app.CreateClient();

        var response = await client.GetAsync(address);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(caching, Assert.Single(response.Headers.GetValues("Cache-Control")));
    }

    /// <summary>The app as the server edition ships it, with a page beside it.</summary>
    private static ApiFactory WithWebPage(TempWorkspace web)
    {
        var assets = Directory.CreateDirectory(Path.Combine(web.Root, "wwwroot", "assets"));
        File.WriteAllText(Path.Combine(web.Root, "wwwroot", "index.html"), "the page");
        File.WriteAllText(Path.Combine(assets.FullName, "index-abc.js"), "code");
        return new ApiFactory(new ServerConfig(), webRoot: Path.Combine(web.Root, "wwwroot"));
    }

    /// <summary>A POST with no body, sent as JSON the way the page sends it.</summary>
    private static StringContent EmptyJson() => new(string.Empty, System.Text.Encoding.UTF8, "application/json");

    /// <summary>The real app, with the given configuration in place of whatever the environment says.</summary>
    private sealed class ApiFactory(
        ServerConfig config, ILogger? log = null, string? webRoot = null, TimeProvider? time = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton(config);
                if (time is not null)
                {
                    services.AddSingleton(time);
                }

                if (webRoot is not null)
                {
                    // Set here, as the factory's own way is an argument, which the command line refuses.
                    var environment = services.Select(service => service.ImplementationInstance).OfType<IWebHostEnvironment>().First();
                    environment.ContentRootPath = Path.GetDirectoryName(webRoot)!;
                    environment.WebRootPath = webRoot;
                    environment.WebRootFileProvider = new PhysicalFileProvider(webRoot);
                }

                if (log is not null)
                {
                    services.AddSingleton<ILoggerProvider>(new LogInto(log));
                }
            });
        }

        private sealed class LogInto(ILogger log) : ILoggerProvider
        {
            public ILogger CreateLogger(string categoryName) => log;

            public void Dispose()
            {
            }
        }
    }
}
