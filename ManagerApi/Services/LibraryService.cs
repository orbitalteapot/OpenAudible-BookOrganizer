using System.Security.Cryptography;
using System.Text;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>The library as read from the export at one moment.</summary>
/// <param name="Token">
/// Different for every reading, so a cover's address is never one a browser kept for another book. It begins
/// with what the export looked like (see <see cref="LibraryService.MarkOf"/>).
/// </param>
/// <param name="ExportPath">The export it was read from.</param>
/// <param name="ExportStamp">What the export looked like then (see <see cref="LibraryService.Stamp"/>).</param>
public sealed record LoadedLibrary(
    List<OpenAudible> Books,
    string Token,
    string ExportPath,
    (DateTime LastWriteUtc, long Length)? ExportStamp)
{
    public static readonly LoadedLibrary None = new([], "", "", null);

    /// <summary>
    /// The covers in the source folder they were last looked for in. Kept with the reading, as they are
    /// listed only once: Reload is how someone sees the covers added since.
    /// </summary>
    internal (string? Source, CoverLocator Locator)? Covers { get; set; }
}

/// <summary>A cover to send: where it is, and what kind of image it says it is.</summary>
public sealed record CoverFile(string Path, string ContentType);

/// <summary>Reads the library export for the page and for sorts, and looks up the books' files in the source folder.</summary>
public sealed class LibraryService(SettingsService settings)
{
    /// <summary>Books looked for in the source folder at once: on a network share nearly all of the time is waiting for answers.</summary>
    private const int LookupParallelism = 8;

    /// <summary>How many of the pages that are open can still ask for their covers.</summary>
    internal const int KeptReadings = 8;

    private readonly object _lock = new();
    private readonly SemaphoreSlim _readingAgain = new(1);

    /// <summary>
    /// What was read for a page, the last used first. Each device that opens the page has the export read
    /// again, and those that had it open go on asking for the covers of the reading they were given.
    /// </summary>
    private readonly List<LoadedLibrary> _readings = [];

    /// <summary>
    /// What the page last read. A sort reads the export again when it has changed, and keeps that to
    /// itself: the page goes by the place of a book in its list, which must not move under it.
    /// </summary>
    private LoadedLibrary? _shown;

    /// <summary>What was read last, by the page or by a sort.</summary>
    private LoadedLibrary _latest = LoadedLibrary.None;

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
            UseFirst(library);
            ShareBooksOf(library);
        }

        return (library, result);
    }

    /// <summary>Puts <paramref name="library"/> first among the readings kept for the pages that are open.</summary>
    private void UseFirst(LoadedLibrary library)
    {
        _readings.RemoveAll(reading => reading.Token == library.Token);
        _readings.Insert(0, library);
        if (_readings.Count > KeptReadings)
        {
            _readings.RemoveAt(KeptReadings);
        }
    }

    /// <summary>
    /// Has the other readings of the same, unchanged export use the list of <paramref name="library"/>, or each
    /// time the page is opened would keep another copy of all the books. The newest list rather than the first,
    /// so that Reload always shows what is in the file.
    /// </summary>
    private void ShareBooksOf(LoadedLibrary library)
    {
        for (var i = 0; i < _readings.Count; i++)
        {
            var reading = _readings[i];
            if (reading.ExportStamp is not null && reading.ExportStamp == library.ExportStamp && reading.ExportPath == library.ExportPath)
            {
                _readings[i] = reading with { Books = library.Books };
            }
        }
    }

    /// <summary>The reading <paramref name="token"/> stands for, or null when it is no longer in memory.</summary>
    private LoadedLibrary? ReadingOf(string token)
    {
        if (_readings.Find(reading => reading.Token == token) is not { } library)
        {
            // Read by a sort before any page asked, and given to whoever asked for the books since.
            return _latest.Token == token ? _latest : null;
        }

        UseFirst(library);
        return library;
    }

    /// <summary>
    /// The reading <paramref name="token"/> stands for, made again when it is no longer in memory, as after a
    /// restart. Only when the export is still what it was, or the places in the list could be other books'.
    /// </summary>
    public async Task<LoadedLibrary?> ReadingOfAsync(string token, CancellationToken cancellationToken)
    {
        if (InMemory() is { } library || !IsOfCurrentExport())
        {
            return InMemory();
        }

        // A page asks for a screenful of covers at once, and one reading serves them all.
        await _readingAgain.WaitAsync(cancellationToken);
        try
        {
            if (InMemory() is { } readMeanwhile)
            {
                return readMeanwhile;
            }

            var current = await LoadCurrentAsync(settings.Effective.CsvPath!, cancellationToken);
            if (!token.StartsWith(MarkOf(current.ExportPath, current.ExportStamp), StringComparison.Ordinal))
            {
                return null;
            }

            library = current with { Token = token };
            lock (_lock)
            {
                UseFirst(library);
            }

            return library;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
        finally
        {
            _readingAgain.Release();
        }

        LoadedLibrary? InMemory()
        {
            lock (_lock)
            {
                return ReadingOf(token);
            }
        }

        bool IsOfCurrentExport() =>
            settings.Effective.CsvPath is { } csvPath && Stamp(csvPath) is { } stamp &&
            token.StartsWith(MarkOf(csvPath, stamp), StringComparison.Ordinal);
    }

    /// <summary>A short mark for the export at a path as it looked at one moment. The same in every run of the program.</summary>
    private static string MarkOf(string csvPath, (DateTime LastWriteUtc, long Length)? stamp)
    {
        var look = $"{Path.GetFullPath(csvPath)}\n{stamp?.LastWriteUtc.Ticks}\n{stamp?.Length}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(look)))[..12];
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
        var token = MarkOf(csvPath, stamp) + Guid.NewGuid().ToString("N")[..12];
        var library = new LoadedLibrary(result.Books, token, Path.GetFullPath(csvPath), stamp);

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
    /// The reading of the library <paramref name="index"/> is a place in. One of an export that has changed
    /// since, and is no longer in memory, has no covers, rather than whichever book is in that place now. Null means the one on the page.
    /// </param>
    public async Task<CoverFile?> FindCoverAsync(int index, string? token, CancellationToken cancellationToken = default)
    {
        var library = token is null ? Shown : await ReadingOfAsync(token, cancellationToken);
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

    /// <summary>
    /// One locator for a whole library, as it lists each folder only once. One made while the source folder
    /// cannot be seen, or is an empty one in place of a drive, is not kept: a drive connected later would
    /// have no covers until the export is read again.
    /// </summary>
    private CoverLocator CoversOf(LoadedLibrary library, string? source)
    {
        lock (_lock)
        {
            if (library.Covers is { } covers && covers.Source == source)
            {
                return covers.Locator;
            }
        }

        // Not under the lock: a network share that is gone can take long to say so.
        var locator = new CoverLocator(source);
        if (SortPathValidator.ValidateSource(source) is not null || SortPathValidator.IsEmptyFolder(source))
        {
            return locator;
        }

        lock (_lock)
        {
            if (library.Covers is not { } covers || covers.Source != source)
            {
                covers = (source, locator);
                library.Covers = covers;
            }

            return covers.Locator;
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
