using System.Collections.Concurrent;
using System.Net;
using ManagerApi.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>
/// The backend's services wired together the way Program.cs wires them, without a web host, so
/// the service and scheduler tests can control the clock and the app's shutdown.
/// </summary>
public sealed class TestBackend : IDisposable
{
    public TestBackend(ServerConfig config, TimeProvider? time = null, LibraryScanner? scanner = null)
    {
        Time = time ?? TimeProvider.System;
        Settings = new SettingsService(
            config, new SettingsStore(config.SettingsPath, NullLogger<SettingsStore>.Instance), Time);
        Library = new LibraryService(Settings);
        Scanner = scanner ?? new LibraryScanner(config);
        Preview = new PreviewService(Settings, Library, Time, Lifetime, NullLogger<PreviewService>.Instance);
        History = new RunHistory(config, NullLogger<RunHistory>.Instance);
        Webhook = new WebhookNotifier(config, new StubHttpClients(WebhookCalls), Time, NullLogger<WebhookNotifier>.Instance);
        Journal = new RunJournal(History, Webhook);
        Sort = new SortService(Settings, Library, Scanner, Preview, Journal, Time, Lifetime, NullLogger<SortService>.Instance)
        {
            Sorter = new FileSorter
            {
                NewFiles = manifest =>
                {
                    OnSort?.Invoke();
                    return new HookedFiles(manifest) { OnCopy = file => OnCopy?.Invoke(file) };
                }
            }
        };
    }

    public TimeProvider Time { get; }
    public TestLifetime Lifetime { get; } = new();
    public SettingsService Settings { get; }
    public LibraryService Library { get; }
    public LibraryScanner Scanner { get; }
    public PreviewService Preview { get; }
    public RunHistory History { get; }
    public StubHttpHandler WebhookCalls { get; } = new();
    public WebhookNotifier Webhook { get; }
    public RunJournal Journal { get; }
    public SortService Sort { get; }

    /// <summary>Called with the destination before anything is copied to it.</summary>
    private Action<string>? OnCopy { get; set; }

    /// <summary>Called before a sort looks at its first book.</summary>
    private Action? OnSort { get; set; }

    /// <summary>Has the next sort wait before its first book, until told to go on.</summary>
    public HeldUpCopy HoldUpSorting()
    {
        var sort = new HeldUpCopy();
        OnSort = sort.Wait;
        return sort;
    }

    /// <summary>Has the next sort wait with the first book it copies, until told to go on.</summary>
    public HeldUpCopy HoldUpCopying()
    {
        var copy = new HeldUpCopy();
        OnCopy = _ => copy.Wait();
        return copy;
    }

    /// <summary>A backend whose three paths are fixed, as a container's would be.</summary>
    public static TestBackend LockedTo(
        TempWorkspace workspace, string csvPath, int? intervalMinutes = null, string? destination = null, TimeProvider? time = null)
    {
        return new TestBackend(
            new ServerConfig
            {
                Edition = AppEdition.Docker,
                CsvPath = csvPath,
                SourcePath = workspace.Source,
                DestinationPath = destination ?? workspace.Destination,
                Schedule = intervalMinutes is null ? null : Every(intervalMinutes.Value)
            },
            time);
    }

    /// <summary>A schedule that sorts every so many minutes.</summary>
    public static SchedulePlan Every(int minutes) => new() { Mode = ScheduleMode.Interval, IntervalMinutes = minutes };

    /// <summary>What the scheduler created by <see cref="CreateScheduler"/> has logged, so a test can see it join a run.</summary>
    public RecordingLogger<SortScheduler> SchedulerLog { get; } = new();

    public SortScheduler CreateScheduler()
    {
        return new SortScheduler(
            Sort, Settings, new LibraryWatch(Settings, Scanner, Time, NullLogger<LibraryWatch>.Instance), Journal, Time, SchedulerLog);
    }

    public void Dispose()
    {
        // Leaves no run copying into a workspace that is about to be deleted.
        Sort.CancelSort();
        Lifetime.Dispose();
    }

    /// <summary>Polls until <paramref name="condition"/> holds, failing the test when it never does. Long, as build machines can be slow.</summary>
    public static async Task WaitUntil(Func<bool> condition, string what, int seconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for {what}.");
            }

            await Task.Delay(10);
        }
    }
}

/// <summary>A copy that is under way until told to go on, or until the test that asked for it has ended.</summary>
public sealed class HeldUpCopy : IDisposable
{
    private readonly TaskCompletionSource _goOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _isUnderWay;

    public bool IsUnderWay => _isUnderWay;

    public void Wait()
    {
        _isUnderWay = true;
        _goOn.Task.Wait();
    }

    public void GoOn() => _goOn.TrySetResult();

    public void Dispose() => GoOn();
}

/// <summary>A clock that only moves when told, and that can be set, as a computer's can: that says nothing about how long anything took.</summary>
public class SettableClock(DateTimeOffset now) : FakeTimeProvider(now)
{
    private long _setByTicks;

    public override long GetTimestamp() => base.GetTimestamp() - _setByTicks;

    /// <summary>Sets the clock on by so much, or back.</summary>
    public void Set(TimeSpan by)
    {
        _setByTicks += by.Ticks;
        AdjustTime(GetUtcNow() + by);
    }
}

/// <summary>Answers HTTP requests in place of the internet, and keeps what was sent.</summary>
public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<(HttpRequestMessage Request, string Body)> _requests = new();

    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

    public IReadOnlyList<(HttpRequestMessage Request, string Body)> Requests => [.. _requests];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requests.Enqueue((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        return Answer(request);
    }
}

/// <summary>Hands out clients that all go through one <see cref="StubHttpHandler"/>.</summary>
public sealed class StubHttpClients(StubHttpHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

/// <summary>An app lifetime a test can stop, to see what the backend does when the app closes.</summary>
public sealed class TestLifetime : IHostApplicationLifetime, IDisposable
{
    private readonly CancellationTokenSource _started = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationTokenSource _stopped = new();

    public CancellationToken ApplicationStarted => _started.Token;
    public CancellationToken ApplicationStopping => _stopping.Token;
    public CancellationToken ApplicationStopped => _stopped.Token;

    public void StopApplication() => _stopping.Cancel();

    public void Dispose()
    {
        _started.Dispose();
        _stopping.Dispose();
        _stopped.Dispose();
    }
}

/// <summary>A logger that keeps every message, for tests that wait on something only the log shows.</summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => _messages;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        _messages.Enqueue(formatter(state, exception));
    }
}
