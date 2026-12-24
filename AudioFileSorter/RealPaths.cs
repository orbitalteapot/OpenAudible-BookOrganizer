using System.Collections.Concurrent;

namespace AudioFileSorter;

/// <summary>
/// Where paths lead once every link in them is followed, so that a folder reached in two ways is seen to be one.
/// Each folder is looked up once. Safe to use from several threads.
/// </summary>
internal sealed class RealPaths
{
    /// <summary>More links in one path than any system follows.</summary>
    private const int MaxLinks = 40;

    private readonly ConcurrentDictionary<string, string> _folders = new(StringComparer.Ordinal);

    /// <summary>The real path of the folder to know again under any name, and what tells it from others.</summary>
    private readonly (string Path, (DateTime Created, DateTime Written) Times, HashSet<string> Names)? _known;

    /// <param name="known">
    /// A folder to know again also where no link leads to it, as when a container has it mounted once on its own
    /// and once as part of the folder around it. Null for none.
    /// </param>
    public RealPaths(string? known)
    {
        if (known is not null)
        {
            var path = Folder(known);
            _folders.Clear();
            _known = TimesOf(path) is { } times && NamesIn(path) is { Count: > 0 } names ? (path, times, names) : null;
        }
    }

    public string Folder(string folder) => Folder(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), MaxLinks);

    /// <summary><paramref name="file"/> in the real path of its folder. A file that is a link itself is not followed.</summary>
    public string File(string file)
    {
        var path = Path.GetFullPath(file);
        return Path.GetDirectoryName(path) is { } folder ? Path.Combine(Folder(folder, MaxLinks), Path.GetFileName(path)) : path;
    }

    private string Folder(string folder, int linksLeft)
    {
        return _folders.TryGetValue(folder, out var found) ? found : _folders[folder] = Follow(folder, linksLeft);
    }

    private string Follow(string folder, int linksLeft)
    {
        if (Path.GetDirectoryName(folder) is not { } parent)
        {
            return folder;
        }

        var path = Path.Combine(Folder(parent, linksLeft), Path.GetFileName(folder));
        try
        {
            if (linksLeft > 0 && Directory.ResolveLinkTarget(path, returnFinalTarget: false) is { } target)
            {
                return Folder(Path.TrimEndingDirectorySeparator(target.FullName), linksLeft - 1);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return path; // Not there, or it cannot be told: the path as it is.
        }

        return IsKnown(path) ? _known!.Value.Path : path;
    }

    /// <summary>
    /// .NET cannot tell which folder on the disk a path names. But one created and last changed at the very same moments,
    /// that holds files of all the same names, is the same one. The moments alone do not do: a system's clock moves in
    /// steps of some milliseconds, in which a sort makes several folders.
    /// </summary>
    private bool IsKnown(string folder) =>
        _known is { } known && TimesOf(folder) == known.Times && NamesIn(folder) is { } names && known.Names.SetEquals(names);

    private static (DateTime Created, DateTime Written)? TimesOf(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            return info.Exists ? (info.CreationTimeUtc, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static HashSet<string>? NamesIn(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry)).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
