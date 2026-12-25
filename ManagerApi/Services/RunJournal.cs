namespace ManagerApi.Services;

/// <summary>
/// Where every finished run is reported, whoever started it: it goes into the history and, when one is
/// set, to the webhook. A failure the history only counts as a repeat has been told once already.
/// </summary>
public sealed class RunJournal(RunHistory history, WebhookNotifier webhook)
{
    /// <summary>The run that was cut off when the organizer last stopped, or null.</summary>
    public RunStatus? Interrupted => history.Interrupted;

    public void Begin(RunStatus run) => history.Begin(run);

    public void Record(RunStatus run)
    {
        if (history.Add(run))
        {
            webhook.Notify(run);
        }
    }
}
