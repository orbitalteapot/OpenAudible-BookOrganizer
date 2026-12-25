using System.Collections.Immutable;

namespace AudioFileSorter.Model;

/// <summary>Where the organizer filed one book, as recorded in the <see cref="LibraryManifest"/>.</summary>
/// <param name="Folder">The book's folder, as a full path inside the destination.</param>
/// <param name="Files">The names of the book's files in <paramref name="Folder"/>: its audio, and its PDF, cover and details when it has them.</param>
/// <param name="Title">The book as a person would name it, so someone reading the file can tell which book an entry is.</param>
public sealed record ManifestEntry(string Folder, IReadOnlyList<string> Files, string Title)
{
    /// <summary>
    /// What each of <see cref="Files"/> held when it went on record, by name. A name alone proves nothing:
    /// a record a sort could not save stays on disk as it was, and by the time it is read again another
    /// book's file may be under that name. A recorded file is the book's only while it still holds this
    /// (see <see cref="LibraryManifest.IsRecorded"/>). <see cref="LibraryManifest.Set"/> takes what a
    /// file holds at the time for each file it is given no stamp for.
    /// </summary>
    public IReadOnlyDictionary<string, ContentStamp> Stamps { get; init; } = ImmutableDictionary<string, ContentStamp>.Empty;
}

/// <summary>
/// What a file held when it was proven to be its book's, for telling later whether it still does. The size and
/// sample are what the quick content check sees (see <see cref="FileComparison.AreSameQuick"/>), and cheap to
/// ask of every file on every sort; two files alike in both are the same to it. They miss an edit that keeps the
/// size and lies between the samples, as a tag editor makes, so before a file is replaced more is asked:
/// <see cref="Hash"/>, or without one <see cref="WrittenUtc"/> (see <see cref="FileOwnership"/>).
/// </summary>
/// <param name="Size">The file's length in bytes.</param>
/// <param name="Sample">A SHA-256 of the sampled chunks, in lower-case hex.</param>
public readonly record struct ContentStamp(long Size, string Sample)
{
    /// <summary>A <see cref="Hash"/> no file has: of one whose content was found to be no longer the book's.</summary>
    internal const string Changed = "";

    /// <summary>
    /// A SHA-256 of the whole file, in lower-case hex, where it was read whole: as it was copied, or by a full
    /// comparison. <see cref="Changed"/> once the file was found to hold something else, so that it is not read
    /// whole again on every sort to find that out. Null when only the sample is known, as in a record of a
    /// version that kept no more.
    /// </summary>
    public string? Hash { get; init; }

    /// <summary>
    /// When the file was last written. Kept on record only where there is no <see cref="Hash"/>: an editor can be told
    /// to put the time back, and disks disagree on it (see <see cref="FileComparison.SameTime"/>).
    /// </summary>
    public DateTime? WrittenUtc { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same to the quick content check.</summary>
    internal bool LooksLike(ContentStamp other) => Size == other.Size && Sample == other.Sample;
}
