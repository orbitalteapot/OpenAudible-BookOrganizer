using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>Which finished runs the webhook is told about.</summary>
public enum WebhookTrigger
{
    /// <summary>Those that did something, or failed: a book was new, updated or moved, or something went wrong.</summary>
    Changes,

    /// <summary>
    /// Those that failed or had problems. A book that is in the export but not downloaded is not one here,
    /// as most libraries have some at every run.
    /// </summary>
    Problems,

    /// <summary>All of them.</summary>
    Always
}

/// <summary>What the webhook is sent.</summary>
/// <param name="Text">The run in a sentence. Slack shows a property of this name.</param>
/// <param name="Content">The same sentence. Discord shows a property of this name.</param>
public sealed record WebhookMessage(
    string Event,
    RunTrigger? Trigger,
    DateTime? StartedUtc,
    DateTime? FinishedUtc,
    SortCounts Counts,
    int ProblemCount,
    bool IsCanceled,
    string? Error,
    string Text,
    string Content);

/// <summary>
/// Tells another service about finished runs, by a POST to WEBHOOK_URL. Sent from a queue of its own, so
/// a service that is slow or down neither holds up nor fails a sort.
/// </summary>
public sealed class WebhookNotifier(
    ServerConfig config, IHttpClientFactory clients, TimeProvider time, ILogger<WebhookNotifier> logger) : BackgroundService
{
    /// <summary>The name of the HTTP client, for the host to set up.</summary>
    public const string ClientName = "webhook";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>Discord refuses a message over 2,000 characters, and a long path in an error can make one.</summary>
    private const int MaxTextLength = 1900;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Messages wait here. The oldest is dropped when a service has been down for that many runs.</summary>
    private readonly Channel<WebhookMessage> _queue = Channel.CreateBounded<WebhookMessage>(
        new BoundedChannelOptions(20) { FullMode = BoundedChannelFullMode.DropOldest });

    /// <summary>Queues a message about <paramref name="run"/>, if there is someone to tell and it is one they want to hear about.</summary>
    public void Notify(RunStatus run)
    {
        if (config.WebhookUrl is not null && Wants(config.WebhookOn, run))
        {
            _queue.Writer.TryWrite(MessageFor(run));
        }
    }

    public static bool Wants(WebhookTrigger trigger, RunStatus run)
    {
        var counts = run.Counts;
        var failed = (run.Error is not null && !run.IsCanceled) || counts.Failed > 0;
        return trigger switch
        {
            WebhookTrigger.Always => true,
            WebhookTrigger.Problems => failed || run.ProblemCount > counts.NotFound,
            _ => failed || counts.New + counts.Updated + counts.Moved > 0
        };
    }

    public static WebhookMessage MessageFor(RunStatus run)
    {
        var text = RunSummary.Describe(run);
        text = text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "…";
        return new WebhookMessage(
            "sort.finished", run.Trigger, run.StartedUtc, run.FinishedUtc, run.Counts, run.ProblemCount, run.IsCanceled, run.Error, text, text);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (config.WebhookUrl is not { } url)
        {
            return;
        }

        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await SendAsync(url, message, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is closing.
        }
    }

    private async Task SendAsync(Uri url, WebhookMessage message, CancellationToken stoppingToken)
    {
        var (problem, canRetry) = await TrySendAsync(url, message, stoppingToken);
        if (problem is not null && canRetry)
        {
            await Task.Delay(RetryDelay, time, stoppingToken);
            (problem, _) = await TrySendAsync(url, message, stoppingToken);
        }

        if (problem is not null)
        {
            // Never the address: for Slack, Discord and most others, knowing it is all it takes to post there.
            logger.LogWarning("Could not tell the webhook at {Host} about the finished sort: {Problem}", url.Host, problem);
        }
    }

    /// <returns>What went wrong, or null, and whether trying again could help.</returns>
    private async Task<(string? Problem, bool CanRetry)> TrySendAsync(Uri url, WebhookMessage message, CancellationToken stoppingToken)
    {
        try
        {
            using var client = clients.CreateClient(ClientName);
            // Not PostAsJsonAsync: it leaves out the length of the message, which a simple receiver cannot do without.
            using var content = new StringContent(JsonSerializer.Serialize(message, JsonOptions), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(url, content, stoppingToken);
            return response.IsSuccessStatusCode
                ? (null, false)
                : ($"it answered {(int)response.StatusCode}", (int)response.StatusCode is >= 500 or 408 or 429);
        }
        catch (HttpRequestException ex)
        {
            return (ex.Message, true);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            return ($"it did not answer within {Timeout.TotalSeconds:0} seconds", true);
        }
    }
}
