using System.Globalization;

namespace ManagerApi.Services;

public enum BrowseEntryKind
{
    Folder,
    File
}

public sealed record BrowseEntry(string Name, string Path, BrowseEntryKind Kind);

/// <summary>One folder on the server.</summary>
/// <param name="Parent">The folder it is in, or null at the top.</param>
/// <param name="Entries">The folders in it, and then the files that were asked for.</param>
/// <param name="Roots">Places to start from: the home folder, the drives, and where others are usually mounted.</param>
/// <param name="Truncated">There are more entries than are listed.</param>
public sealed record BrowseResult(
    string Path, string? Parent, IReadOnlyList<BrowseEntry> Entries, IReadOnlyList<string> Roots, bool Truncated);

/// <summary>
/// Lists the server's folders, so that someone using the web page can choose paths there: a browser's own
/// folder picker only knows the computer it runs on. Names only, and of files only those that can be a
/// library export.
/// </summary>
public static class FolderBrowser
{
    public const int MaxEntries = 1000;

    private static readonly string[] ExportExtensions = [".csv", ".json"];

    /// <summary>"Disc 2" before "Disc 10", as a file manager has them.</summary>
    private static readonly StringComparer NaturalOrder =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    /// <param name="path">A full path, or blank for the home folder.</param>
    /// <param name="withExports">List the files that can be a library export as well.</param>
    /// <param name="problem">Why the folder cannot be listed, worded for the user.</param>
    /// <returns>The folder, or null when it cannot be listed.</returns>
    public static BrowseResult? List(string? path, bool withExports, out string? problem)
    {
        problem = null;
        var requested = string.IsNullOrWhiteSpace(path) ? Home() : path.Trim();
        if (!Path.IsPathFullyQualified(requested))
        {
            problem = $"Give the full path of a folder, not \"{requested}\".";
            return null;
        }

        try
        {
            var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(requested)));

            // Hidden entries are skipped by the default options: nobody keeps a library in one.
            var found = folder.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false })
                .Where(entry => entry is DirectoryInfo || (withExports && IsExport(entry.Name)))
                .OrderBy(entry => entry is not DirectoryInfo)
                .ThenBy(entry => entry.Name, NaturalOrder)
                .ThenBy(entry => entry.Name, StringComparer.Ordinal)
                .Take(MaxEntries + 1)
                .Select(entry => new BrowseEntry(
                    entry.Name, entry.FullName, entry is DirectoryInfo ? BrowseEntryKind.Folder : BrowseEntryKind.File))
                .ToList();

            return new BrowseResult(
                folder.FullName, folder.Parent?.FullName, found.Take(MaxEntries).ToList(), Roots(), found.Count > MaxEntries);
        }
        catch (DirectoryNotFoundException)
        {
            problem = $"The folder was not found: {requested}";
        }
        catch (UnauthorizedAccessException)
        {
            problem = $"The folder may not be read: {requested}";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            problem = $"The folder could not be read: {ex.Message}";
        }

        return null;
    }

    private static bool IsExport(string name) => ExportExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    private static string Home()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(home) ? home : Path.GetPathRoot(AppContext.BaseDirectory) ?? "/";
    }

    private static List<string> Roots()
    {
        // Elsewhere than on Windows the drives .NET lists include dozens that only the system has a use for.
        var places = OperatingSystem.IsWindows()
            ? DriveInfo.GetDrives().Select(drive => drive.Name)
            : new[] { "/", "/mnt", "/media", "/Volumes" }.Where(Directory.Exists);
        return places.Prepend(Home()).Distinct(StringComparer.Ordinal).ToList();
    }
}
