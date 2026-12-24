using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace ManagerApi.Cli;

/// <summary>"update": looks for a new version now, by the same service that does so in the background.</summary>
internal static class UpdateCommand
{
    public static async Task<int> RunAsync(ServerConfig config, CliConsole console)
    {
        var services = new ServiceCollection();
        BookOrganizerServer.AddHttpClients(services);
        await using var provider = services.BuildServiceProvider();

        // The saved settings are of no use here: whether to look has just been answered.
        var settings = new SettingsService(config, new SettingsStore(null, NullLogger<SettingsStore>.Instance), TimeProvider.System);
        using var updates = new UpdateService(
            settings, provider.GetRequiredService<IHttpClientFactory>(), TimeProvider.System, NullLogger<UpdateService>.Instance);
        return await RunAsync(updates, console);
    }

    internal static async Task<int> RunAsync(UpdateService updates, CliConsole console)
    {
        var status = await updates.CheckNowAsync(CancellationToken.None);
        if (status.Error is not null)
        {
            console.Error.WriteLine($"book-organizer: {status.Error}");
            return ExitCodes.Failed;
        }

        if (!status.UpdateAvailable)
        {
            console.Out.WriteLine($"Book Organizer {status.CurrentVersion} is the newest version.");
            return ExitCodes.Done;
        }

        console.Out.WriteLine($"Book Organizer {status.LatestVersion} is available. This is {status.CurrentVersion}.");
        console.Out.WriteLine($"What is new: {status.ReleaseUrl}");
        if (status.HowTo is not null)
        {
            console.Out.WriteLine();
            console.Out.WriteLine("To update, run:");
            console.Out.WriteLine($"  {status.HowTo}");
        }

        return ExitCodes.UpdateAvailable;
    }
}
