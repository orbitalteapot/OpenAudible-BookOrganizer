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
    private (string Subject, IReadOnlyList<string> Folders, string? Books, string? Details)? _folders;

    public virtual LibraryScan Scan(AppSettings settings)
    {
        if ((SortPathValidator.ValidateCsv(settings.CsvPath) ?? SortPathValidator.ValidateSource(settings.SourcePath)) is { } problem)
        {
            return LibraryScan.Unavailable(config.Explain(problem).Message);
        }

        try
        {
            return Scan(settings.CsvPath!, Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.SourcePath!)), settings.CopyCovers ?? false, settings.WriteDetails ?? false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return LibraryScan.Unavailable($"The library export or the source folder could not be read: {ex.Message}");
        }
    }

    private LibraryScan Scan(string exportPath, string source, bool withImages, bool withDetails)
    {
        var export = new FileInfo(exportPath);
        var exportStamp = Stamp(export);
        if (export.Length == 0)
        {
            return LibraryScan.Unavailable("The library export is empty. It may still be being written.");
        }

        var (folders, books, details) = Read(exportPath, exportStamp, source);
        var files = new List<(string Folder, string Entry)>();
        var images = new List<(string Folder, string Entry)>();
        var emptyFiles = new List<string>();
        var imageFolders = withImages ? new CoverLocator(source).Folders : [];

        // The source is, also where a folder it is in may not be looked at, as can be on a network share.
        var isThere = new Dictionary<string, bool>(StringComparer.Ordinal) { [source] = true };
        foreach (var folder in folders.Concat(imageFolders).Distinct(StringComparer.Ordinal))
        {
            if (!IsThere(folder, isThere))
            {
                continue;
            }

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
                Marks = new FileMarks(Marks(files), Marks(images)),
                Books = books,
                Details = withDetails ? details : null
            },
            null);
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is there, asked of the disk only when the folder it is in is. Each book may be in any
    /// of a few folders, and in a large library that makes thousands, most of them in one that does not exist.
    /// </summary>
    private static bool IsThere(string folder, Dictionary<string, bool> known)
    {
        if (!known.TryGetValue(folder, out var isThere))
        {
            var parent = Path.GetDirectoryName(folder);
            isThere = (parent is null || IsThere(parent, known)) && Directory.Exists(folder);
            known[folder] = isThere;
        }

        return isThere;
    }

    private (IReadOnlyList<string> Folders, string? Books, string? Details) Read(string exportPath, string exportStamp, string source)
    {
        var subject = string.Join('\n', exportPath, exportStamp, source);
        lock (_lock)
        {
            if (_folders?.Subject == subject)
            {
                return (_folders.Value.Folders, _folders.Value.Books, _folders.Value.Details);
            }
        }

        // An export that cannot be made sense of only leaves the source folder itself to watch; the sort
        // that follows says what is wrong with it.
        IReadOnlyList<OpenAudible> books;
        var isExport = true;
        try
        {
            books = LibraryReader.ParseAsync(exportPath, CancellationToken.None).GetAwaiter().GetResult().Books;
        }
        catch (InvalidDataException)
        {
            books = [];
            isExport = false;
        }

        var folders = books
            .SelectMany(book => SourceFileLocator.FoldersFor(book, source))
            .Prepend(source)
            .Select(folder => Path.TrimEndingDirectorySeparator(folder))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var digest = isExport ? DigestOf(books, SortedBy) : null;
        var details = isExport ? DigestOf(books, OnlyInDetails) : null;
        lock (_lock)
        {
            _folders = (subject, folders, digest, details);
        }

        return (folders, digest, details);
    }

    // OpenAudible can write the same list again and again. What others think of a book, or whether it has been listened to, is no reason to sort.
    private static object?[] SortedBy(OpenAudible book) =>
        [book.Key, book.ProductID, book.ASIN, book.Title, book.ShortTitle, book.Author, book.SeriesName, book.SeriesSequence, book.Filename, book.FilePaths, book.M4B, book.MP3, book.PDF];

    /// <summary>What a sort uses for the details files alone (see <see cref="DetailsFile"/>), with the book it is about.</summary>
    private static object?[] OnlyInDetails(OpenAudible book) =>
        [book.Key, book.ProductID, book.ASIN, book.Title, book.NarratedBy, book.Publisher, book.ReleaseDate?.ToString("O", CultureInfo.InvariantCulture), book.Language, book.Genre, book.Description, book.Summary];

    /// <summary>A digest of <paramref name="fields"/> of the books, whatever their order.</summary>
    private static string DigestOf(IReadOnlyList<OpenAudible> books, Func<OpenAudible, object?[]> fields)
    {
        var entries = books.Select(book => string.Join('\u001f', fields(book)));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in entries.Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(entry + '\u001e'));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset())[..32];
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
