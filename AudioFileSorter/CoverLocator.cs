using System.Collections.Concurrent;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Finds a book's cover among the images OpenAudible keeps: beside its audio, in the source folder or an
/// "art", "images" or "covers" folder in it, or in such a folder beside the source folder, as OpenAudible
/// keeps its "books" folder next to "art".
///
/// Each folder is listed once, on first use, and every book looked up in that list: asking the disk
/// for each name a cover could have, in each folder, would be dozens of round trips per book on a
/// network share. So one instance sees the images as they were then; make a new one to look again. Only
/// ever returns a file it found in one of those folders, whatever the export says, and never throws: a
/// folder that cannot be read holds no covers. Safe to use from several threads.
/// </summary>
public sealed class CoverLocator
{
    /// <summary>The kinds of image a cover can be, the likeliest first.</summary>
    public static readonly IReadOnlyList<string> ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    private static readonly string[] CoverFolderNames = ["art", "images", "covers"];

    /// <summary>The images in each folder looked into so far, by file name.</summary>
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<string, string>>> _images = new(StringComparer.Ordinal);

    private readonly Lazy<IReadOnlyList<string>> _folders;

    /// <param name="sourceRoot">The source folder of the sort. One that is not set or not there has no covers.</param>
    public CoverLocator(string? sourceRoot)
    {
        _folders = new Lazy<IReadOnlyList<string>>(() => CandidateFolders(sourceRoot));
    }

    /// <summary>The folders every book's cover is looked for in, besides the one its audio is in.</summary>
    public IReadOnlyList<string> Folders => _folders.Value;

    /// <summary>Whether <paramref name="path"/> is named like an image that can be a cover.</summary>
    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The full path of the book's cover, or null when it has none here.</summary>
    /// <param name="audioFile">
    /// The book's audio (see <see cref="SourceFileLocator.FindAudioFile"/>), or null when it is not known or
    /// not there: the cover of a book that is not downloaded is still found by the names in the export.
    /// </param>
    public string? Find(OpenAudible book, string? audioFile = null)
    {
        ArgumentNullException.ThrowIfNull(book);

        var folders = _folders.Value;
        if (FolderOf(audioFile) is { } besideAudio)
        {
            folders = [besideAudio, .. folders];
        }

        return NamesFor(book, audioFile)
            .SelectMany(name => folders.Select(folder => Images(folder).GetValueOrDefault(name)))
            .FirstOrDefault(file => file is not null && HoldsSomething(file));
    }

    /// <summary>
    /// The file names the book's cover can have: the one in the export's Image column, without the folder
    /// it was in on the machine that wrote the export, and then the audio's name.
    /// </summary>
    private static IEnumerable<string> NamesFor(OpenAudible book, string? audioFile)
    {
        var names = new List<string>();
        var image = SourceFileLocator.GetPortableFileName(book.Image?.Trim() ?? string.Empty);
        if (IsImage(image))
        {
            names.Add(image);
        }

        var stems = new[]
        {
            image,
            Path.GetFileNameWithoutExtension(audioFile),
            SourceFileLocator.WithoutAudioExtension(SourceFileLocator.GetPortableFileName(book.Filename?.Trim() ?? string.Empty))
        };
        names.AddRange(stems.Where(stem => !string.IsNullOrWhiteSpace(stem)).SelectMany(stem => ImageExtensions.Select(extension => stem + extension)));
        return names.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> CandidateFolders(string? sourceRoot)
    {
        if (string.IsNullOrWhiteSpace(sourceRoot))
        {
            return [];
        }

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceRoot));
            return [root, .. CoverFoldersIn(root), .. CoverFoldersIn(Path.GetDirectoryName(root))];
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return [];
        }
    }

    /// <summary>The folders in <paramref name="parent"/> named like one that holds covers, in whatever case.</summary>
    private static IEnumerable<string> CoverFoldersIn(string? parent)
    {
        if (parent is null)
        {
            return [];
        }

        try
        {
            return Directory.EnumerateDirectories(parent)
                .Select(folder => (Path: folder, Rank: Array.IndexOf(CoverFolderNames, Path.GetFileName(folder).ToLowerInvariant())))
                .Where(folder => folder.Rank >= 0)
                .OrderBy(folder => folder.Rank)
                .ThenBy(folder => folder.Path, StringComparer.Ordinal)
                .Select(folder => folder.Path)
                .ToList();
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return [];
        }
    }

    private IReadOnlyDictionary<string, string> Images(string folder)
    {
        return _images.GetOrAdd(folder, path => new Lazy<IReadOnlyDictionary<string, string>>(() => ListImages(path))).Value;
    }

    /// <summary>
    /// The images in <paramref name="folder"/>, looked up in any case: exports are written on Windows and
    /// read on Linux. Of two names that differ only in case, always the same one.
    /// </summary>
    private static Dictionary<string, string> ListImages(string folder)
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder).Where(IsImage).Order(StringComparer.Ordinal))
            {
                images.TryAdd(Path.GetFileName(file), file);
            }
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            // Not there, or cannot be read right now: a book without its cover is still the book.
        }

        return images;
    }

    private static string? FolderOf(string? file)
    {
        try
        {
            return string.IsNullOrWhiteSpace(file) ? null : Path.GetDirectoryName(Path.GetFullPath(file));
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return null;
        }
    }

    /// <summary>Not an image OpenAudible is still downloading, or one it failed to.</summary>
    private static bool HoldsSomething(string file)
    {
        try
        {
            return new FileInfo(file) is { Exists: true, Length: > 0 };
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false;
        }
    }

    private static bool IsFileSystemError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;
}
