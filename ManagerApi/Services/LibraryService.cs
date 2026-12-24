using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>The library as read from the export at one moment.</summary>
/// <param name="Token">Different for every reading, so a cover's address is never one a browser kept for another book.</param>
/// <param name="ExportPath">The export it was read from.</param>
/// <param name="ExportStamp">What the export looked like then (see <see cref="LibraryService.Stamp"/>).</param>
public sealed record LoadedLibrary(
    List<OpenAudible> Books,
    string Token,
    string ExportPath,
    (DateTime LastWriteUtc, long Length)? ExportStamp)
{
    public static readonly LoadedLibrary None = new([], "", "", null);
}

/// <summary>A cover to send: where it is, and what kind of image it says it is.</summary>
public sealed record CoverFile(string Path, string ContentType);

/// <summary>Reads the library export for the page and for sorts, and looks up the books' files in the source folder.</summary>
public sealed class LibraryService(SettingsService settings)
{
    /// <summary>Books looked for in the source folder at once: on a network share nearly all of the time is waiting for answers.</summary>
    private const int LookupParallelism = 8;

    private readonly object _lock = new();

    /// <summary>
    /// What the page last read. A sort reads the export again when it has changed, and keeps that to
    /// itself: the page goes by the place of a book in its list, which must not move under it.
    /// </summary>
    private LoadedLibrary? _shown;

    /// <summary>What was read last, by the page or by a sort.</summary>
    private LoadedLibrary _latest = LoadedLibrary.None;

    /// <summary>The covers of the library with this token, in this source folder.</summary>
    private (string Token, string? Source, CoverLocator Covers)? _covers;

    /// <summary>The library the page is showing, or the one a sort read when no page has asked for any yet.</summary>
    public LoadedLibrary Shown
    {
        get
        {
            lock (_lock)
            {
                return _shown ?? _latest;
            }
        }
    }

    /// <summary>
    /// Reads the library export from the settings, for the page to show. Allowed while a sort runs: the
    /// run keeps the list it started with.
    /// </summary>
    /// <exception cref="SortPathException">No export is set, or it does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not an OpenAudible export.</exception>
    public async Task<(LoadedLibrary Library, CsvParseResult Result)> ReadAsync(CancellationToken cancellationToken = default)
    {
        var csvPath = settings.Effective.CsvPath;
        if (SortPathValidator.ValidateCsv(csvPath) is { } problem)
        {
            throw new SortPathException(settings.Config.Explain(problem));
        }

        var (library, result) = await LoadAsync(csvPath!, cancellationToken);
        lock (_lock)
        {
            _shown = library;
        }

        return (library, result);
    }

    /// <summary>
    /// The library a sort or a preview works from: what is in memory, or the export read again when
    /// nothing is, when it is for another file, or when that file has changed on disk since.
    /// </summary>
    public async Task<LoadedLibrary> LoadCurrentAsync(string csvPath, CancellationToken cancellationToken)
    {
        LoadedLibrary latest;
        lock (_lock)
        {
            latest = _latest;
        }

        // OpenAudible exports over the top of the same file every time, and a container's CSV_PATH
        // never changes at all. Matching on the path alone meant that re-exporting your library and
        // pressing Start sorting quietly sorted whatever was read the first time — in a long-lived
        // container, potentially days earlier.
        var sameFile = latest.Books.Count > 0 &&
                       string.Equals(latest.ExportPath, Path.GetFullPath(csvPath), StringComparison.OrdinalIgnoreCase);
        var unchanged = latest.ExportStamp is not null && latest.ExportStamp == Stamp(csvPath);

        return sameFile && unchanged ? latest : (await LoadAsync(csvPath, cancellationToken)).Library;
    }

    private async Task<(LoadedLibrary Library, CsvParseResult Result)> LoadAsync(string csvPath, CancellationToken cancellationToken)
    {
        var stamp = Stamp(csvPath);
        var result = await LibraryReader.ParseAsync(csvPath, cancellationToken);
        var library = new LoadedLibrary(result.Books, Guid.NewGuid().ToString("N")[..12], Path.GetFullPath(csvPath), stamp);

        lock (_lock)
        {
            _latest = library;
        }

        return (library, result);
    }

    /// <summary>
    /// Whether each of <paramref name="library"/>'s books has its audio in the source folder, in their order.
    /// None has when there is no such folder.
    /// </summary>
    public bool[] FindInSource(LoadedLibrary library, CancellationToken cancellationToken)
    {
        var found = new bool[library.Books.Count];
        var source = settings.Effective.SourcePath;
        if (SortPathValidator.ValidateSource(source) is not null)
        {
            return found;
        }

        Parallel.For(
            0,
            found.Length,
            new ParallelOptions { MaxDegreeOfParallelism = LookupParallelism, CancellationToken = cancellationToken },
            index => found[index] = SourceFileLocator.FindAudioFile(library.Books[index], source!) is not null);
        return found;
    }

    /// <summary>
    /// The cover of the book at <paramref name="index"/>, or null when it has none. Only ever one that
    /// <see cref="CoverLocator"/> found: what the export says about the image is a name to look for, not a
    /// path to open.
    /// </summary>
    /// <param name="token">
    /// The reading of the library <paramref name="index"/> is a place in. One that is no longer in memory
    /// has no covers, rather than whichever book is in that place now. Null means the one on the page.
    /// </param>
    public CoverFile? FindCover(int index, string? token)
    {
        LoadedLibrary? library;
        lock (_lock)
        {
            library = token is null ? _shown ?? _latest : new[] { _shown, _latest }.FirstOrDefault(loaded => loaded?.Token == token);
        }

        if (library is null || index < 0 || index >= library.Books.Count)
        {
            return null;
        }

        var source = settings.Effective.SourcePath;
        var book = library.Books[index];
        var audioFile = string.IsNullOrWhiteSpace(source) ? null : SourceFileLocator.FindAudioFile(book, source);
        var cover = CoversOf(library, source).Find(book, audioFile);
        return cover is null ? null : new CoverFile(cover, ContentType(cover));
    }

    /// <summary>One locator for a whole library, as it lists each folder only once.</summary>
    private CoverLocator CoversOf(LoadedLibrary library, string? source)
    {
        lock (_lock)
        {
            if (_covers is not { } covers || covers.Token != library.Token || covers.Source != source)
            {
                covers = (library.Token, source, new CoverLocator(source));
                _covers = covers;
            }

            return covers.Covers;
        }
    }

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    /// <summary>
    /// How the export looks right now. Null when it cannot be inspected, which counts as
    /// "changed" — re-reading costs milliseconds, and sorting a stale library costs the user a
    /// wrong answer they have no way of noticing.
    /// </summary>
    public static (DateTime LastWriteUtc, long Length)? Stamp(string csvPath)
    {
        try
        {
            var info = new FileInfo(csvPath);
            return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
