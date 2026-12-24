using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>What one look at the export and the source folder found.</summary>
/// <param name="Fingerprint">What they hold, or null when they could not be looked at.</param>
/// <param name="Problem">Why they could not be looked at, worded for the user.</param>
public sealed record LibraryScan(LibraryFingerprint? Fingerprint, string? Problem)
{
    public static LibraryScan Unavailable(string problem) => new(null, problem);
}

/// <summary>
/// Looks at the export and at the files in the source folder that a sort would use, by name, size and
/// date only, in the folders the sorter itself looks in. Never writes, and never opens a book.
/// </summary>
public class LibraryScanner(ServerConfig config)
{
    private readonly object _lock = new();

    /// <summary>
    /// The folders the export's books are looked for in, kept until the export changes: reading it once a
    /// minute to find that nothing has would be the most expensive part of looking.
    /// </summary>
    private (string Subject, IReadOnlyList<string> Folders)? _folders;

    public virtual LibraryScan Scan(AppSettings settings)
    {
        if ((SortPathValidator.ValidateCsv(settings.CsvPath) ?? SortPathValidator.ValidateSource(settings.SourcePath)) is { } problem)
        {
            return LibraryScan.Unavailable(config.Explain(problem).Message);
        }

        try
        {
            return Scan(settings.CsvPath!, Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.SourcePath!)), settings.CopyCovers ?? false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return LibraryScan.Unavailable($"The library export or the source folder could not be read: {ex.Message}");
        }
    }

    private LibraryScan Scan(string exportPath, string source, bool withImages)
    {
        var export = new FileInfo(exportPath);
        var exportStamp = Stamp(export);
        if (export.Length == 0)
        {
            return LibraryScan.Unavailable("The library export is empty. It may still be being written.");
        }

        var folders = FoldersFor(exportPath, exportStamp, source);
        var files = new List<(string Folder, string Entry)>();
        var images = new List<(string Folder, string Entry)>();
        var emptyFiles = new List<string>();
        var imageFolders = withImages ? new CoverLocator(source).Folders : [];
        foreach (var folder in folders.Concat(imageFolders).Distinct(StringComparer.Ordinal))
        {
            foreach (var file in FilesIn(folder, isRequired: folder == source))
            {
                var isImage = withImages && CoverLocator.IsImage(file.Path);
                if (isImage)
                {
                    images.Add((folder, Entry(file)));
                }
                else if (SourceFileLocator.IsBookFile(file.Path) && file.Length == 0)
                {
                    emptyFiles.Add(file.Path);
                }
                else if (SourceFileLocator.IsBookFile(file.Path))
                {
                    files.Add((folder, Entry(file)));
                }
            }
        }

        emptyFiles.Sort(StringComparer.Ordinal);
        return new LibraryScan(
            new LibraryFingerprint(exportPath, exportStamp, source, Digest(files), withImages ? Digest(images) : null, emptyFiles)
            {
                Marks = new FileMarks(Marks(files), Marks(images))
            },
            null);
    }

    private IReadOnlyList<string> FoldersFor(string exportPath, string exportStamp, string source)
    {
        var subject = string.Join('\n', exportPath, exportStamp, source);
        lock (_lock)
        {
            if (_folders?.Subject == subject)
            {
                return _folders.Value.Folders;
            }
        }

        // An export that cannot be made sense of only leaves the source folder itself to watch; the sort
        // that follows says what is wrong with it.
        IReadOnlyList<OpenAudible> books;
        try
        {
            books = LibraryReader.ParseAsync(exportPath, CancellationToken.None).GetAwaiter().GetResult().Books;
        }
        catch (InvalidDataException)
        {
            books = [];
        }

        var folders = books
            .SelectMany(book => SourceFileLocator.FoldersFor(book, source))
            .Prepend(source)
            .Select(folder => Path.TrimEndingDirectorySeparator(folder))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        lock (_lock)
        {
            _folders = (subject, folders);
        }

        return folders;
    }

    private static List<(string Path, long Length, DateTime Modified)> FilesIn(string folder, bool isRequired)
    {
        var files = new List<(string, long, DateTime)>();
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                try
                {
                    files.Add((file.FullName, file.Length, file.LastWriteTimeUtc));
                }
                catch (FileNotFoundException)
                {
                    // Gone since the folder was listed, or a link that leads nowhere.
                }
            }
        }
        catch (Exception ex) when (!isRequired && ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Only where the export says a book once was, on this or another computer: the folder need not
            // be there. The source folder itself must, or its books would all seem to be gone. A folder listed
            // in part would have the rest of it seem gone, which one that is not there at all does not.
            files.Clear();
        }

        return files;
    }

    private static string Stamp(FileInfo file) =>
        string.Create(CultureInfo.InvariantCulture, $"{file.Length} {file.LastWriteTimeUtc:O}");

    private static string Entry((string Path, long Length, DateTime Modified) file) =>
        string.Create(CultureInfo.InvariantCulture, $"{file.Path}\0{file.Length}\0{file.Modified.Ticks}");

    private static string Digest(List<(string Folder, string Entry)> files)
    {
        if (files.Count == 0)
        {
            return "";
        }

        var entries = files.Select(file => file.Entry).Order(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', entries))))[..32];
    }

    private static Dictionary<string, byte[]> Marks(List<(string Folder, string Entry)> files)
    {
        return files
            .GroupBy(file => file.Folder, file => SHA256.HashData(Encoding.UTF8.GetBytes(file.Entry))[..8], StringComparer.Ordinal)
            .ToDictionary(folder => folder.Key, folder => folder.SelectMany(mark => mark).ToArray(), StringComparer.Ordinal);
    }
}
