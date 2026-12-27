using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// The last line of defence against one book overwriting another, or a person's own work. Whatever the planner
/// decided, a file already in the destination is only replaced, or moved into a book's folder, when it is
/// provably that book's: the record says so (see <see cref="LibraryManifest"/>), or its content is
/// the book's own download. A wrong guess about which folder belongs to which book then costs a
/// book being skipped with a message, never someone's only copy.
/// </summary>
internal sealed class FileOwnership(LibraryManifest manifest, SourceFiles sources)
{
    /// <summary>
    /// What <paramref name="path"/> held when it went on record as the book's, given that the quick check sees no
    /// change in it by what it holds <paramref name="now"/>, never by its name alone (see
    /// <see cref="LibraryManifest.IsRecorded"/>). Null otherwise. The record in memory is only changed once every book is done.
    /// </summary>
    public ContentStamp? Recorded(string? bookId, string path, ContentStamp? now) =>
        bookId is not null && now is { } stamp ? manifest.RecordedStamp(bookId, path, stamp) : null;

    /// <summary>
    /// What <paramref name="file"/> is known to hold, when it may be moved into place for the book, whose download
    /// <paramref name="ifTheBooks"/> compares it with when there is one; null when it may not. Never by its name or where it
    /// lies alone, not even a PDF named like the book beside the book's own audio: older versions numbered each type of file on its
    /// own, so beside one book's "Title.m4b" lies the "Title.pdf" of a same-titled book that had only
    /// its PDF then, and that may be its only copy. Moved in, it would go on record as the book's,
    /// and the book's next download of its PDF would replace it.
    ///
    /// The quick check is enough here for a file on record, so that changing the layout does not read the whole library: a
    /// person's change it misses moves along with the book, and is still seen before the file is replaced.
    /// </summary>
    public async Task<(ContentStamp Stamp, bool IsDownload)?> MayMoveAsync(string? bookId, string file, Func<string, Task<ContentStamp?>>? ifTheBooks)
    {
        // It is the book's by its content, and still not the sort's to move.
        if (sources.Contains(file))
        {
            return null;
        }

        return Recorded(bookId, file, FileComparison.Stamp(file)) is { } recorded ? (recorded, false)
            : ifTheBooks is not null && await ifTheBooks(file) is { } download ? (download, true)
            : null;
    }

    /// <summary>
    /// Whether the file at <paramref name="path"/>, which now looks like <paramref name="seen"/>, is as untouched as the
    /// book's own copy has to be to be replaced, which is for good. Known by <paramref name="own"/>:
    /// <list type="bullet">
    /// <item>The hash of all it held, where a sort of this version wrote it or compared it in full. The file is read
    /// whole for that, and only ever a file about to be replaced.</item>
    /// <item>Without one, the time it was last written, when that is on record.</item>
    /// <item>
    /// In a record of a version that kept neither, only its size and sample. That has to do, or every library sorted
    /// until now would refuse its new downloads. But a download those cannot tell from the file, and that differs from
    /// it all the same, gives them away: the change lies where they do not look, and may well be the person's.
    /// </item>
    /// </list>
    /// </summary>
    /// <param name="download">What the file is to be replaced with looks like.</param>
    /// <returns>False when the file is known to have changed, null when it cannot be told; neither is to be replaced.</returns>
    public static async Task<bool?> IsUntouchedAsync(string path, ContentStamp seen, ContentStamp own, ContentStamp? download, CancellationToken cancellationToken)
    {
        if (!seen.LooksLike(own) || own.Hash == ContentStamp.Changed)
        {
            return false;
        }

        if (FileComparison.IsSampledWhole(path, seen.Size))
        {
            return true;
        }

        if (own.Hash is not null)
        {
            return await FileComparison.HashAsync(path, cancellationToken) is { } hash ? hash == own.Hash : null;
        }

        var timeHolds = own.WrittenUtc is not { } recorded || (seen.WrittenUtc is { } written && FileComparison.SameTime(recorded, written));
        return timeHolds && !(download?.LooksLike(seen) ?? false) ? true : null;
    }

    /// <summary>
    /// Whether an untouched file (see <see cref="IsUntouchedAsync"/>) is only taken for one, as nothing on record says what all of it held: the
    /// person may have changed it where the samples do not look, before it went on record. It is replaced, but not for good.
    /// </summary>
    public static bool IsOnlyPresumed(string path, ContentStamp own) => own.Hash is null && !FileComparison.IsSampledWhole(path, own.Size);

    /// <summary>
    /// Whether the file at <paramref name="path"/>, which looks like <paramref name="seen"/>, is the book's
    /// <paramref name="download"/> to the quick check and yet holds something else. Only when both could be read whole: a full
    /// comparison also comes out as different when one of them could not be.
    /// </summary>
    public static async Task<bool> IsChangedUnseenAsync(string path, ContentStamp seen, string download, CancellationToken cancellationToken)
    {
        return FileComparison.Stamp(download) is { } offered && offered.LooksLike(seen) &&
               await FileComparison.HashAsync(path, cancellationToken) is { } held &&
               await FileComparison.HashAsync(download, cancellationToken) is { } wanted && held != wanted;
    }
}
