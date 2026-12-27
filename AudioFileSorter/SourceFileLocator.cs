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

    /// <summary>Locates the audio file for a book, or null when none of the candidates exist.</summary>
    public static string? FindAudioFile(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        foreach (var candidate in GetAudioCandidates(book, sourceRoot))
        {
            if (FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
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
    public static string? FindPdfFile(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        foreach (var candidate in GetPdfCandidates(book, sourceRoot))
        {
            if (FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The folders a book's files are looked for in: the source folder, and any other the export records
    /// them in. For watching them for new files, so a watch and a sort can never look in different places.
    /// </summary>
    public static IEnumerable<string> FoldersFor(OpenAudible book, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(book);

        return GetAudioCandidates(book, sourceRoot)
            .Concat(GetPdfCandidates(book, sourceRoot))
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
        var recorded = RecordedAudio(book);
        foreach (var candidate in recorded.SelectMany(path => InSource(path, sourceRoot)))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }

        foreach (var (marker, extension) in new[] { (book.M4B, ".m4b"), (book.MP3, ".mp3") })
        {
            if (string.IsNullOrWhiteSpace(marker) || string.IsNullOrWhiteSpace(book.Filename))
            {
                continue;
            }

            foreach (var candidate in ExpandSourceCandidates($"{book.Filename.Trim()}{extension}", sourceRoot))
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
        foreach (var candidate in recorded.SelectMany(path => ExpandSourceCandidates(path, sourceRoot)))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> GetPdfCandidates(OpenAudible book, string sourceRoot)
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

        foreach (var rawValue in new[] { book.PDF, book.Filename })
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

        // Beside the audio, where the export only says where that is.
        foreach (var candidate in RecordedAudio(book).SelectMany(path => InSource(Path.ChangeExtension(path, ".pdf"), sourceRoot)))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }

        // Of a file named in full, "Foo.m4b", it is "Foo.pdf". Not when the book is "Foo.m4b.m4b": then that is the PDF of a book "Foo".
        if (book.Filename?.Trim() is { } name && IsAudioFile(name) &&
            string.Equals(Path.GetFileName(FindAudioFile(book, sourceRoot)), GetPortableFileName(name), StringComparison.OrdinalIgnoreCase))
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

    /// <summary>Where the export says the audio was, in the columns of the formats.</summary>
    private static List<string> RecordedAudio(OpenAudible book) =>
        new[] { book.M4B, book.MP3 }.Select(value => value?.Trim().Trim('"')).OfType<string>().Where(IsAudioFile).ToList();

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
        var parts = recordedPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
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
