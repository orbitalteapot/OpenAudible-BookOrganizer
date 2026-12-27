using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Finds the files belonging to a book inside the source folder. OpenAudible exports describe the
/// same file in several ways depending on version and platform, so every plausible spelling is
/// tried before a book is reported as missing.
/// </summary>
public static class SourceFileLocator
{
    /// <summary>Every audio format a book's file can have.</summary>
    internal static readonly string[] AudioExtensions = [".m4b", ".mp3", ".m4a"];

    private static readonly StringComparer PathComparer = StringComparer.FromComparison(PathSanitizer.PathComparison);

    /// <summary>Locates the audio file for a book, or null when none of the candidates exist.</summary>
    public static string? FindAudioFile(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        return GetAudioCandidates(book, sourceRoot).FirstOrDefault(FileExists);
    }

    /// <summary>
    /// The audio file of each of <paramref name="books"/>, in their order. Unlike <see cref="FindAudioFile"/> for one, this gives no book the
    /// file of another. "Y/Dune.m4b" is also looked for as "Dune.m4b", as the files may have been put together since the export, but when
    /// another book was at just that place, that is the other book's, and the first is not there.
    /// </summary>
    public static string?[] FindAudioFiles(IReadOnlyList<OpenAudible> books, string sourceRoot, int parallelism = 1, CancellationToken cancellationToken = default) =>
        FindAudioFiles(books, sourceRoot, inLibrary: null, parallelism, cancellationToken);

    /// <param name="inLibrary">What the library has of these books, which tells more of them apart than the export does.</param>
    internal static string?[] FindAudioFiles(
        IReadOnlyList<OpenAudible> books, string sourceRoot, RecordedAudio? inLibrary, int parallelism = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(books);

        var found = new string?[books.Count];
        Parallel.For(
            0,
            found.Length,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            index => found[index] = FindAudioFile(books[index], sourceRoot));

        // What a book gets in place of another's may be a third one's. Each time a book has one file less to get, so this ends.
        var ofOthers = new Dictionary<int, HashSet<string>>();
        while (true)
        {
            var mistaken = Enumerable.Range(0, found.Length)
                .Where(index => found[index] is not null)
                .GroupBy(index => FullPath(found[index]!), PathComparer)
                .SelectMany(group => NotIts(group.ToList(), group.Key).Select(index => (Index: index, File: group.Key)))
                .ToList();
            if (mistaken.Count == 0)
            {
                return found;
            }

            foreach (var (index, file) in mistaken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var taken = ofOthers.TryGetValue(index, out var known) ? known : ofOthers[index] = new HashSet<string>(PathComparer);

                // Nor is the same in another format its.
                taken.UnionWith(AudioExtensions.Select(extension => Path.ChangeExtension(file, extension)).Append(file));
                found[index] = GetAudioCandidates(books[index], sourceRoot).FirstOrDefault(candidate => !taken.Contains(FullPath(candidate)) && FileExists(candidate));
            }
        }

        // Which of the books that found this file it is not of. What this cannot tell is left as the export has it: one book, listed more than once.
        List<int> NotIts(List<int> rows, string file)
        {
            // Whatever the export says, a book never gives its copy for one that the library has as another's.
            var ofAnother = inLibrary is null ? [] : rows.Where(index => inLibrary.IsOfAnother(index, file)).ToList();
            if (ofAnother.Count > 0 || rows.Count == 1)
            {
                return ofAnother;
            }

            var places = rows.ToDictionary(index => index, index => RecordedPlaces(books[index]));
            var claims = rows.ToDictionary(index => index, index => Claim(books[index], places[index], file));
            var best = claims.Values.Max();
            var mistaken = rows.Where(index => rows.Any(other => other != index && !AreSame(index, other) && IsRathers(index, other))).ToList();

            // Once those with the best claim have lost it, the others are looked at again without them.
            return mistaken.Any(index => claims[index] == best) ? mistaken.Where(index => claims[index] == best).ToList() : mistaken;

            bool AreSame(int one, int other) =>
                HaveSameId(books[one], books[other]) ||
                (places[one].Count == 0 && places[other].Count == 0 && claims[one] == claims[other]) ||
                places[one].Select(place => string.Join('/', place)).Intersect(places[other].Select(place => string.Join('/', place)), StringComparer.OrdinalIgnoreCase).Any();

            // Whether the file is the other's, or at least may be, while the library has different audio of this one that would be replaced by it.
            bool IsRathers(int index, int other)
            {
                var hasOtherAudio = inLibrary?.IsOf(index, file) == false;
                if (claims[index] == best)
                {
                    // Of two places that are as likely, or one of a file that is elsewhere now and a book that is only said to have one.
                    return hasOtherAudio && (claims[other] == best || (claims[other] == JustThere && !HaveSameName(books[index], books[other])));
                }

                // Placed elsewhere, it is another book. Placed nowhere, it may be the same, listed again.
                return claims[other] == best && (
                    places[index].Count > 0 ||
                    !IsSameText(books[index].Author, books[other].Author) ||
                    (hasOtherAudio && (inLibrary!.IsOf(other, file) is not null || !HaveSameName(books[index], books[other]))));
            }
        }
    }

    private static bool HaveSameId(OpenAudible book, OpenAudible other) =>
        new[] { (book.ASIN, other.ASIN), (book.Key, other.Key), (book.ProductID, other.ProductID) }.Any(ids => !string.IsNullOrWhiteSpace(ids.Item1) && IsSameText(ids.Item1, ids.Item2));

    private static bool HaveSameName(OpenAudible book, OpenAudible other) => IsSameText(book.Title, other.Title) && IsSameText(book.Author, other.Author);

    private static bool IsSameText(string? text, string? other) => string.Equals(text?.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>How much speaks for <paramref name="file"/> being the book's: where the export places that, or else whether it says that there is one.</summary>
    private static (int Same, int LeftOver) Claim(OpenAudible book, List<string[]> places, string file) =>
        places.Count > 0 ? places.Select(place => Agreement(place, file)).Max()
        : new[] { book.M4B, book.MP3, book.FilePaths }.All(string.IsNullOrWhiteSpace) ? NotThere
        : JustThere;

    private static readonly (int Same, int LeftOver) JustThere = (0, 0);
    private static readonly (int Same, int LeftOver) NotThere = (-1, 0);

    /// <summary>Where the export says the book's audio was, each as its folders and its name. Without the names alone, which say of no folder.</summary>
    private static List<string[]> RecordedPlaces(OpenAudible book) =>
        new[] { RecordedPath(book.M4B), RecordedPath(book.MP3) }.OfType<string>()
            .Concat(EnumerateFilePaths(book.FilePaths).Where(IsAudioFile))
            .Select(Parts)
            .Where(parts => parts.Length > 1)
            .ToList();

    /// <summary>
    /// How well a file is at a place of the export: by how many folders and names, from the last on, are the same, and then by how few folders are
    /// left over. Of "/data/books/Dune.m4b" and "/data/books/Y/Dune.m4b", the first is the "Dune.m4b" of a source folder, whatever that is called.
    /// </summary>
    private static (int Same, int LeftOver) Agreement(string[] place, string file)
    {
        var same = Parts(file).Reverse().Zip(place.Reverse()).TakeWhile(pair => string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase)).Count();
        return (same, same - place.Length);
    }

    private static string[] Parts(string path) => path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

    private static string FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>
    /// Whether the book's audio file is there but empty, which <see cref="FindAudioFile"/> does not
    /// count as the book: see <see cref="FileExists"/>.
    /// </summary>
    public static bool HasEmptyAudioFile(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        return GetAudioCandidates(book, sourceRoot).Any(candidate => Length(candidate) == 0);
    }

    /// <summary>Locates the companion PDF for a book, or null when there is none.</summary>
    public static string? FindPdfFile(OpenAudible book, string sourceRoot) => FindPdfFile(book, sourceRoot, FindAudioFile(book, sourceRoot));

    /// <param name="audioFile">The book's audio, as <see cref="FindAudioFiles"/> found it.</param>
    public static string? FindPdfFile(OpenAudible book, string sourceRoot, string? audioFile)
    {
        ArgumentNullException.ThrowIfNull(book);

        var placed = EnumerateFilePaths(book.FilePaths).Append(book.PDF?.Trim().Trim('"') ?? string.Empty).Select(Parts).ToList();
        return GetPdfCandidates(book, sourceRoot, audioFile).FirstOrDefault(candidate => FileExists(candidate) && !IsBesideAnother(candidate));

        // "Dune.pdf" beside "Dune.m4b" is that one's, not that of the "Dune" in a folder of its own. Unless the export has it in that very folder.
        bool IsBesideAnother(string pdf) =>
            audioFile is not null && !placed.Any(place => Agreement(place, pdf).Same > 1) &&
            !string.Equals(Path.GetDirectoryName(FullPath(pdf)), Path.GetDirectoryName(FullPath(audioFile)), PathSanitizer.PathComparison) &&
            AudioExtensions.Any(extension => File.Exists(Path.ChangeExtension(pdf, extension)));
    }

    /// <summary>
    /// The folders a book's files are looked for in: the source folder, and any other the export records
    /// them in. For watching them for new files, so a watch and a sort can never look in different places.
    /// </summary>
    public static IEnumerable<string> FoldersFor(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        return GetAudioCandidates(book, sourceRoot)
            .Concat(GetPdfCandidates(book, sourceRoot, audioFile: null))
            .Select(candidate => Path.GetDirectoryName(candidate))
            .Where(folder => !string.IsNullOrEmpty(folder))
            .Select(folder => folder!)
            .Distinct(StringComparer.Ordinal);
    }

    /// <summary>Whether <paramref name="path"/> is named like a file a sort copies for a book: its audio or its PDF.</summary>
    public static bool IsBookFile(string path)
    {
        var extension = Path.GetExtension(path);
        return IsAudioExtension(extension) || string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> GetAudioCandidates(OpenAudible book, string sourceRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The M4B/MP3 columns say which format was downloaded, so honour them first to keep the
        // extension of an already-organised library stable. Most exports have the file's whole path there,
        // and OpenAudible can keep books in folders of their own: the file name alone would not find those.
        foreach (var (marker, extension) in new[] { (book.M4B, ".m4b"), (book.MP3, ".mp3") })
        {
            if (string.IsNullOrWhiteSpace(marker))
            {
                continue;
            }

            var placed = RecordedPath(marker) is { } path ? InSource(path, sourceRoot) : [];
            var named = string.IsNullOrWhiteSpace(book.Filename) ? [] : ExpandSourceCandidates($"{book.Filename.Trim()}{extension}", sourceRoot);
            foreach (var candidate in placed.Concat(named))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }

        foreach (var filePath in EnumerateFilePaths(book.FilePaths))
        {
            if (!IsAudioExtension(Path.GetExtension(filePath)))
            {
                continue;
            }

            foreach (var candidate in ExpandSourceCandidates(filePath, sourceRoot))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }

        // Last resort: probe the source folder directly. Exports produced by older OpenAudible
        // versions leave the format columns empty even though the file is right there.
        if (!string.IsNullOrWhiteSpace(book.Filename))
        {
            foreach (var extension in AudioExtensions)
            {
                foreach (var candidate in ExpandSourceCandidates($"{book.Filename.Trim()}{extension}", sourceRoot))
                {
                    if (seen.Add(candidate))
                    {
                        yield return candidate;
                    }
                }
            }
        }

        // An export edited by hand or by another tool may name the file in full, "Foo.m4b".
        if (IsAudioExtension(Path.GetExtension(book.Filename?.Trim())))
        {
            foreach (var candidate in ExpandSourceCandidates(book.Filename!, sourceRoot))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }

        // Where it was when the export was written, or a file of its name. Last, as the person chose the source folder.
        foreach (var candidate in new[] { book.M4B, book.MP3 }.Select(RecordedPath).OfType<string>().SelectMany(path => ExpandSourceCandidates(path, sourceRoot)))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> GetPdfCandidates(OpenAudible book, string sourceRoot, string? audioFile)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var filePath in EnumerateFilePaths(book.FilePaths))
        {
            if (!string.Equals(Path.GetExtension(filePath), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var candidate in ExpandSourceCandidates(filePath, sourceRoot))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }

        // Beside the audio, unless the export says otherwise: another book can have a PDF of that name in another folder.
        foreach (var rawValue in new[] { book.PDF, audioFile is null ? null : Path.ChangeExtension(audioFile, ".pdf"), book.Filename })
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                continue;
            }

            var value = rawValue.Trim();
            foreach (var candidate in ExpandSourceCandidates(value, sourceRoot))
            {
                if (seen.Add(candidate) && string.Equals(Path.GetExtension(candidate), ".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    yield return candidate;
                }
            }

            if (string.Equals(Path.GetExtension(value), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var candidate in ExpandSourceCandidates($"{value}.pdf", sourceRoot))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }

        // Of a file named in full, "Foo.m4b", it is "Foo.pdf". Not when the book is "Foo.m4b.m4b": then that is the PDF of a book "Foo".
        if (book.Filename?.Trim() is { } name && IsAudioFile(name) &&
            string.Equals(Path.GetFileName(audioFile), GetPortableFileName(name), StringComparison.OrdinalIgnoreCase))
        {
            foreach (var candidate in ExpandSourceCandidates(Path.ChangeExtension(name, ".pdf"), sourceRoot))
            {
                if (seen.Add(candidate))
                {
                    yield return candidate;
                }
            }
        }
    }

    /// <summary>Where the column of a format says the audio was. It may also just say that there is one.</summary>
    private static string? RecordedPath(string? marker) => marker?.Trim().Trim('"') is { } path && IsAudioFile(path) ? path : null;

    private static IEnumerable<string> EnumerateFilePaths(string? rawFilePaths)
    {
        if (string.IsNullOrWhiteSpace(rawFilePaths))
        {
            yield break;
        }

        var entries = rawFilePaths.Split(
            ['|', ';', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var entry in entries)
        {
            var candidate = entry.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> ExpandSourceCandidates(string value, string sourceRoot)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        var trimmed = value.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            yield break;
        }

        foreach (var candidate in InSource(trimmed, sourceRoot))
        {
            yield return candidate;
        }

        if (Path.IsPathRooted(trimmed))
        {
            yield return trimmed;
        }
        else
        {
            yield return Path.Combine(sourceRoot, trimmed);
        }

        // The recorded path is where the file was when the export was written, which is very
        // often not where it is now: a different machine, a different drive letter, or a path
        // written on Windows and read on Linux. Fall back to the bare file name inside the
        // source folder the user actually chose.
        var fileName = GetPortableFileName(trimmed);
        if (!string.IsNullOrWhiteSpace(fileName) && !string.Equals(fileName, trimmed, StringComparison.Ordinal))
        {
            yield return Path.Combine(sourceRoot, fileName);
        }
    }

    /// <summary>
    /// Where the file that was at <paramref name="recordedPath"/> can be in a source folder that is somewhere else now:
    /// "/data/books/Author/Title/Title.m4b" is "Author/Title/Title.m4b" in a folder "books", whatever that is in here. The most folders
    /// first, so that a book is never taken for another of its title, and by the file name alone only where that is all there was.
    /// </summary>
    private static IEnumerable<string> InSource(string recordedPath, string sourceRoot)
    {
        var parts = Parts(recordedPath);
        if (parts.Length < 2 || parts.Contains("..") || parts.Contains("."))
        {
            yield break;
        }

        // Below the folder named like the source, which is nearly always it: the first guess is then the only file asked for.
        var sourceName = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourceRoot));
        var below = Array.FindIndex(parts, part => string.Equals(part, sourceName, StringComparison.OrdinalIgnoreCase)) + 1;
        if (below > 0 && below < parts.Length)
        {
            yield return Combine(below);
        }

        for (var first = parts[0].EndsWith(':') ? 1 : 0; first < parts.Length - 1; first++)
        {
            if (first != below || below == 0)
            {
                yield return Combine(first);
            }
        }

        string Combine(int first) => Path.Combine([sourceRoot, .. parts[first..]]);
    }

    /// <summary>The file name in <paramref name="value"/>, a path written on this system or any other.</summary>
    internal static string GetPortableFileName(string value)
    {
        var separatorIndex = value.LastIndexOfAny(['/', '\\']);
        return separatorIndex >= 0 ? value[(separatorIndex + 1)..] : value;
    }

    /// <summary><paramref name="name"/> without its extension when that is an audio one: "Mr. Fox" has none.</summary>
    internal static string WithoutAudioExtension(string name) =>
        IsAudioExtension(Path.GetExtension(name)) ? Path.GetFileNameWithoutExtension(name) : name;

    internal static bool IsAudioFile(string path) => IsAudioExtension(Path.GetExtension(path));

    private static bool IsAudioExtension(string? extension)
    {
        return !string.IsNullOrEmpty(extension) &&
               AudioExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a file with something in it. An empty one is what OpenAudible
    /// leaves while a download or a conversion is still going, or after one failed: taken for the
    /// book, it would be copied over the good copy in the library.
    /// </summary>
    private static bool FileExists(string path)
    {
        return Length(path) is { } length && (length > 0 || IsLink(path));
    }

    /// <summary>Whether <paramref name="path"/> is a link to a file rather than one. Windows says that a link has no length, as if it were still being downloaded.</summary>
    internal static bool IsLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The size of the file at <paramref name="path"/>, or null when there is none.</summary>
    private static long? Length(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            // A malformed candidate is simply not a match; it must never abort the whole sort.
            return null;
        }
    }
}
