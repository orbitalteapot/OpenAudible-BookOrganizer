using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>Which settings the server's environment fixes, so the page shows them read-only.</summary>
public sealed record SettingsLocks(bool Paths, bool Schedule, bool CheckForUpdates);

/// <summary>What GET and PUT /api/settings return: the settings in force, and what the page needs to explain them.</summary>
/// <param name="BooksAtOnce">How many books the normal copy speed copies at once on this computer.</param>
/// <param name="CanBrowse">Whether the page may look through the server's folders to choose the paths (see <see cref="FolderBrowser"/>).</param>
/// <param name="Version">This program's version (see <see cref="AppInfo.Version"/>).</param>
public sealed record SettingsResponse(
    string? CsvPath,
    string? SourcePath,
    string? DestinationPath,
    string FolderLayout,
    string ComparisonMode,
    string CopySpeed,
    int BooksAtOnce,
    bool CopyCovers,
    bool WriteDetails,
    ScheduleSettings Schedule,
    bool CheckForUpdates,
    bool KeepRunningInBackground,
    bool OpenAtLogin,
    SettingsLocks Locks,
    PathStatus PathStatus,
    PathMessages PathMessages,
    IReadOnlyList<string> ServerWarnings,
    bool CanBrowse,
    string Version)
{
    public static SettingsResponse From(SettingsService service)
    {
        var settings = service.Effective;
        var config = service.Config;
        var pathProblems = PathProblems.For(settings, service);

        return new SettingsResponse(
            settings.CsvPath,
            settings.SourcePath,
            settings.DestinationPath,
            SortOptions.ToWireValue(settings.FolderLayout!.Value),
            SortOptions.ToWireValue(settings.ComparisonMode!.Value),
            SortOptions.ToWireValue(settings.CopySpeed),
            config.NormalParallelism,
            settings.CopyCovers!.Value,
            settings.WriteDetails!.Value,
            ScheduleSettings.From(settings.Schedule),
            settings.CheckForUpdates,
            settings.KeepRunningInBackground,
            settings.OpenAtLogin,
            new SettingsLocks(config.PathsLocked, config.ScheduleLocked, config.CheckForUpdates is not null),
            PathStatus.From(pathProblems),
            PathMessages.From(pathProblems, config),
            service.Warnings,
            !config.PathsLocked,
            AppInfo.Version);
    }
}
