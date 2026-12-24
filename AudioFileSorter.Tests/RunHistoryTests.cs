using System.Net;
using System.Text.Json;
using AudioFileSorter.Model;
using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>What becomes of a finished run: the history, and the webhook.</summary>
public class RunHistoryTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Runs_are_kept_newest_first_across_a_restart_and_can_be_cleared()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        var history = new RunHistory(config, NullLogger<RunHistory>.Instance);

        Assert.True(history.Add(Finished(RunTrigger.Manual, minute: 1)));
        Assert.True(history.Add(Finished(RunTrigger.Scheduled, minute: 2) with { Counts = new SortCounts(1, 2, 3, 4, 5, 6) }));

        var restarted = new RunHistory(config, NullLogger<RunHistory>.Instance);
        Assert.Equal(new[] { Now.AddMinutes(2), Now.AddMinutes(1) }, restarted.Runs.Select(run => run.FinishedUtc!.Value));
        Assert.Equal(history.Runs[0] with { Problems = [] }, restarted.Runs[0] with { Problems = [] });

        restarted.Clear();
        Assert.Empty(new RunHistory(config, NullLogger<RunHistory>.Instance).Runs);
    }

    [Fact]
    public void A_scheduled_failure_that_repeats_is_one_entry_with_a_count()
    {
        var history = new RunHistory(new ServerConfig(), NullLogger<RunHistory>.Instance);

        Assert.True(history.Add(Failed(minute: 1)));
        Assert.False(history.Add(Failed(minute: 16)));
        Assert.False(history.Add(Failed(minute: 31)));

        var run = Assert.Single(history.Runs);
        Assert.Equal(2, run.Repeats);
        Assert.Equal(Now.AddMinutes(31), run.FinishedUtc);

        // Another error, one a person ran into, and the first again after a success are all news.
        Assert.True(history.Add(Failed(minute: 46) with { Error = "Something else" }));
        Assert.True(history.Add(Failed(minute: 47) with { Error = "Something else", Trigger = RunTrigger.Manual }));
        Assert.True(history.Add(Failed(minute: 48) with { Error = "Something else" }));
        Assert.True(history.Add(Finished(RunTrigger.Scheduled, minute: 50)));
        Assert.True(history.Add(Failed(minute: 65)));
        Assert.Equal(6, history.Runs.Count);
    }

    [Fact]
    public void The_history_does_not_grow_without_end()
    {
        var history = new RunHistory(new ServerConfig(), NullLogger<RunHistory>.Instance);
        var problems = Enumerable.Range(0, 250).Select(i => new SortProblem(SortProblemKind.NotFound, $"Book {i}", "Not found")).ToList();

        for (var minute = 0; minute < 105; minute++)
        {
            history.Add(Finished(RunTrigger.Manual, minute) with { Problems = problems, ProblemCount = 250 });
        }

        Assert.Equal(RunHistory.MaxRuns, history.Runs.Count);
        Assert.Equal(Now.AddMinutes(104), history.Runs[0].FinishedUtc);
        Assert.Equal(RunHistory.MaxProblems, history.Runs[0].Problems.Count);
        Assert.Equal(250, history.Runs[0].ProblemCount);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{ "runs": 3 }""")]
    public void An_unreadable_history_is_set_aside(string content)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "history.json");
        File.WriteAllText(path, content);

        var history = new RunHistory(new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") }, NullLogger<RunHistory>.Instance);
        history.Add(Finished(RunTrigger.Manual, minute: 1));

        Assert.Single(history.Runs);
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(workspace.Root, "history.json.unreadable-*"))));
        Assert.Contains("\"runs\"", File.ReadAllText(path));
    }

    [Fact]
    public void A_run_that_cannot_be_read_does_not_take_the_others_with_it()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        new RunHistory(config, NullLogger<RunHistory>.Instance).Add(Finished(RunTrigger.Manual, minute: 1));
        var saved = File.ReadAllText(config.HistoryPath!);
        File.WriteAllText(config.HistoryPath!, saved.Replace("\"runs\":[", "\"runs\":[{\"id\":\"x\"},7,"));

        Assert.Equal(Now.AddMinutes(1), Assert.Single(new RunHistory(config, NullLogger<RunHistory>.Instance).Runs).FinishedUtc);
    }

    [Fact]
    public async Task Every_run_ends_up_in_the_history_whoever_started_it()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit", "Dune,Herbert,dune"));

        Assert.True(backend.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var run));
        await run;

        // Before the page can see that the run is over, as that is when it asks for the history.
        var entry = Assert.Single(backend.History.Runs);
        Assert.Equal(RunTrigger.Manual, entry.Trigger);
        Assert.Equal((1, 1, 1), (entry.Counts.New, entry.Counts.NotFound, entry.ProblemCount));
        Assert.Equal("Dune — Herbert", Assert.Single(entry.Problems).Book);
    }

    [Theory]
    [InlineData(WebhookTrigger.Changes, "nothing", false)]
    [InlineData(WebhookTrigger.Changes, "missing", false)]
    [InlineData(WebhookTrigger.Changes, "new", true)]
    [InlineData(WebhookTrigger.Changes, "failedBook", true)]
    [InlineData(WebhookTrigger.Changes, "error", true)]
    [InlineData(WebhookTrigger.Changes, "canceled", false)]
    [InlineData(WebhookTrigger.Problems, "new", false)]
    [InlineData(WebhookTrigger.Problems, "missing", false)]
    [InlineData(WebhookTrigger.Problems, "warning", true)]
    [InlineData(WebhookTrigger.Problems, "failedBook", true)]
    [InlineData(WebhookTrigger.Problems, "error", true)]
    [InlineData(WebhookTrigger.Always, "nothing", true)]
    [InlineData(WebhookTrigger.Always, "canceled", true)]
    public void The_webhook_hears_about_the_runs_it_was_set_for(WebhookTrigger trigger, string outcome, bool expected)
    {
        var run = Finished(RunTrigger.Scheduled, minute: 1);
        run = outcome switch
        {
            "new" => run with { Counts = SortCounts.Empty with { New = 1 } },
            "missing" => run with { Counts = SortCounts.Empty with { NotFound = 3 }, ProblemCount = 3 },
            "warning" => run with { Counts = SortCounts.Empty with { NotFound = 3 }, ProblemCount = 4 },
            "failedBook" => run with { Counts = SortCounts.Empty with { Failed = 1 }, ProblemCount = 1 },
            "error" => run with { Error = "The drive is gone" },
            "canceled" => run with { IsCanceled = true },
            _ => run
        };

        Assert.Equal(expected, WebhookNotifier.Wants(trigger, run));
    }

    [Fact]
    public async Task The_webhook_is_sent_the_run_and_tried_once_more_when_the_service_is_down()
    {
        var time = new FakeTimeProvider(Now);
        using var backend = new TestBackend(new ServerConfig { WebhookUrl = new Uri("https://hooks.example.com/services/T0/secret") }, time);
        var answers = new Queue<HttpStatusCode>([HttpStatusCode.BadGateway, HttpStatusCode.OK]);
        backend.WebhookCalls.Answer = _ => new HttpResponseMessage(answers.Dequeue());
        await backend.Webhook.StartAsync(CancellationToken.None);

        var run = Failed(minute: 1);
        backend.Journal.Record(run);
        await TestBackend.WaitUntil(() => backend.WebhookCalls.Requests.Count == 1, "the first attempt");
        await TestBackend.WaitUntil(() =>
        {
            time.Advance(WebhookNotifier.RetryDelay);
            return backend.WebhookCalls.Requests.Count == 2;
        }, "the second attempt");

        // The same failure again is not worth another message.
        backend.Journal.Record(Failed(minute: 16));
        await Task.Delay(50);
        await backend.Webhook.StopAsync(CancellationToken.None);

        Assert.Equal(2, backend.WebhookCalls.Requests.Count);
        var (request, body) = backend.WebhookCalls.Requests[1];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://hooks.example.com/services/T0/secret", request.RequestUri!.AbsoluteUri);
        var message = JsonDocument.Parse(body).RootElement;
        Assert.Equal("sort.finished", message.GetProperty("event").GetString());
        Assert.Equal("scheduled", message.GetProperty("trigger").GetString());
        Assert.Equal(run.Error, message.GetProperty("error").GetString());
        Assert.Equal(0, message.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(RunSummary.Describe(run), message.GetProperty("text").GetString());
        Assert.Equal(message.GetProperty("text").GetString(), message.GetProperty("content").GetString());
    }

    [Fact]
    public async Task A_webhook_that_refuses_is_not_asked_again_and_its_address_stays_out_of_the_log()
    {
        var calls = new StubHttpHandler { Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound) };
        var log = new RecordingLogger<WebhookNotifier>();
        using var webhook = new WebhookNotifier(
            new ServerConfig { WebhookUrl = new Uri("https://hooks.example.com/services/T0/secret"), WebhookOn = WebhookTrigger.Always },
            new StubHttpClients(calls), TimeProvider.System, log);
        await webhook.StartAsync(CancellationToken.None);

        webhook.Notify(Finished(RunTrigger.Manual, minute: 1));
        await TestBackend.WaitUntil(() => log.Messages.Count > 0, "the warning");
        await webhook.StopAsync(CancellationToken.None);

        Assert.Single(calls.Requests);
        var warning = Assert.Single(log.Messages);
        Assert.Contains("hooks.example.com", warning);
        Assert.DoesNotContain("secret", warning);
    }

    [Fact]
    public void A_very_long_message_is_cut_to_what_discord_takes()
    {
        var message = WebhookNotifier.MessageFor(Failed(minute: 1) with { Error = new string('x', 5000) });

        Assert.InRange(message.Content.Length, 1000, 2000);
    }

    private static RunStatus Finished(RunTrigger trigger, int minute) => new()
    {
        State = RunState.Finished,
        Trigger = trigger,
        StartedUtc = Now,
        FinishedUtc = Now.AddMinutes(minute)
    };

    private static RunStatus Failed(int minute) => Finished(RunTrigger.Scheduled, minute) with
    {
        Error = "The destination folder was not found: /books",
        ErrorCode = "destinationNotFound"
    };
}
