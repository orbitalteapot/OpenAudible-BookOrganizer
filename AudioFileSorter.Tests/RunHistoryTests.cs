using System.Net;
using System.Text;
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

    /// <summary>The first sort after the folder opens again would otherwise save its own run over all of them.</summary>
    [Fact]
    public void Runs_in_a_folder_that_is_closed_are_not_taken_for_none()
    {
        using var workspace = new TempWorkspace();
        var folder = Path.Combine(workspace.Root, "settings");
        var config = new ServerConfig { SettingsPath = Path.Combine(folder, "settings.json") };
        new RunHistory(config, NullLogger<RunHistory>.Instance).Add(Finished(RunTrigger.Manual, minute: 1));
        var saved = File.ReadAllText(config.HistoryPath!);

        RunHistory history;
        using (var closed = TempWorkspace.TryClose(folder))
        {
            if (closed is null)
            {
                return;
            }

            history = new RunHistory(config, NullLogger<RunHistory>.Instance);
        }

        history.Add(Finished(RunTrigger.Manual, minute: 2));

        Assert.Equal(saved, File.ReadAllText(config.HistoryPath!));
        Assert.Equal([config.HistoryPath!], Directory.GetFiles(folder));
    }

    [Fact]
    public async Task A_sort_cut_off_by_a_crash_is_in_the_history_after_the_restart()
    {
        using var workspace = new TempWorkspace();
        var config = new ServerConfig { SettingsPath = Path.Combine(workspace.Root, "settings.json") };
        var history = new RunHistory(config, NullLogger<RunHistory>.Instance);
        history.Add(Finished(RunTrigger.Manual, minute: 1));
        history.Begin(RunStatus.Starting(RunTrigger.Scheduled, Now.AddMinutes(5)));

        using var restarted = new TestBackend(config);

        Assert.Equal(2, restarted.History.Runs.Count);
        var run = restarted.History.Runs[0];
        Assert.Equal((Now.AddMinutes(5), null, RunTrigger.Scheduled, "interrupted"), (run.StartedUtc!.Value, run.FinishedUtc, run.Trigger, run.ErrorCode));
        Assert.Equal((RunState.Finished, run.Error), (restarted.Sort.GetStatus().State, restarted.Sort.GetStatus().Error));

        // Told once, and not of a sort that did end.
        using var again = new TestBackend(config);
        Assert.Equal(2, again.History.Runs.Count);
        Assert.Equal(RunState.Idle, again.Sort.GetStatus().State);
        var paths = new AppSettingsPatch { CsvPath = workspace.WriteCsv("Dune,Herbert,dune"), SourcePath = workspace.Source, DestinationPath = workspace.Destination };
        Assert.True(again.Settings.TryUpdate(paths, out _));
        Assert.True(again.Sort.TryStartSort(RunTrigger.Manual, SortOptions.Default, out var sort));
        await sort;
        Assert.Null(new RunHistory(config, NullLogger<RunHistory>.Instance).Interrupted);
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
    public void The_same_books_failing_again_and_nothing_else_happening_is_a_repeat()
    {
        var history = new RunHistory(new ServerConfig(), NullLogger<RunHistory>.Instance);

        Assert.True(history.Add(LeftBehind(minute: 1, "Dune", "Emma") with { Counts = new SortCounts(3, 0, 0, 0, 0, 2) }));
        Assert.False(history.Add(LeftBehind(minute: 16, "Emma", "Dune")));
        Assert.Equal(1, Assert.Single(history.Runs).Repeats);

        Assert.True(history.Add(LeftBehind(minute: 76, "Dune", "Middlemarch")));
        Assert.True(history.Add(LeftBehind(minute: 80, "Dune", "Middlemarch") with { Counts = new SortCounts(1, 0, 0, 0, 0, 2) }));
        Assert.True(history.Add(LeftBehind(minute: 90, "Dune", "Middlemarch") with { Trigger = RunTrigger.Manual }));
        Assert.True(history.Add(LeftBehind(minute: 95, "Dune", "Middlemarch")));
        Assert.True(history.Add(Finished(RunTrigger.Scheduled, minute: 100)));
        Assert.True(history.Add(Finished(RunTrigger.Scheduled, minute: 110)));
    }

    [Fact]
    public void Why_a_book_failed_is_kept_however_many_are_not_downloaded()
    {
        var history = new RunHistory(new ServerConfig(), NullLogger<RunHistory>.Instance);
        var missing = Enumerable.Range(0, 200).Select(i => new SortProblem(SortProblemKind.NotFound, $"Book {i}", "Not found")).ToList();

        Assert.True(history.Add(Run(minute: 1, "Dune")));
        Assert.Contains(history.Runs[0].Problems, problem => problem.Book == "Dune");
        Assert.False(history.Add(Run(minute: 16, "Dune")));
        Assert.True(history.Add(Run(minute: 76, "Emma")));

        RunStatus Run(int minute, string failed)
        {
            var run = LeftBehind(minute, failed);
            return run with { Problems = [.. missing, .. run.Problems], ProblemCount = 201, Counts = new SortCounts(0, 0, 0, 5, 200, 1) };
        }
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

    [Fact]
    public void The_history_keeps_what_needs_someone_most()
    {
        var history = new RunHistory(new ServerConfig(), NullLogger<RunHistory>.Instance);
        var problems = new[] { (SortProblemKind.NotFound, 150), (SortProblemKind.Warning, 150), (SortProblemKind.Failed, 30) }
            .SelectMany(kind => Enumerable.Range(0, kind.Item2).Select(i => new SortProblem(kind.Item1, $"Book {i}", "Why")))
            .ToList();

        history.Add(Finished(RunTrigger.Manual, minute: 1) with { Problems = problems, ProblemCount = problems.Count });

        var kept = Assert.Single(history.Runs).Problems;
        Assert.Equal((30, 70, 0), (Count(SortProblemKind.Failed), Count(SortProblemKind.Warning), Count(SortProblemKind.NotFound)));

        int Count(SortProblemKind kind) => kept.Count(problem => problem.Kind == kind);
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
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        // Without a length it is sent in chunks, which a simple receiver does not understand.
        Assert.Equal(Encoding.UTF8.GetByteCount(body), request.Content.Headers.ContentLength);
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

    /// <summary>An automatic run that copied nothing and could not copy <paramref name="books"/>.</summary>
    private static RunStatus LeftBehind(int minute, params string[] books) => Finished(RunTrigger.Scheduled, minute) with
    {
        Counts = new SortCounts(0, 0, 0, 3, 0, books.Length),
        Problems = [.. books.Select(book => new SortProblem(SortProblemKind.Failed, book, "Could not copy the file: No space left on device"))],
        ProblemCount = books.Length
    };

    private static RunStatus Failed(int minute) => Finished(RunTrigger.Scheduled, minute) with
    {
        Error = "The destination folder was not found: /books",
        ErrorCode = "destinationNotFound"
    };
}
