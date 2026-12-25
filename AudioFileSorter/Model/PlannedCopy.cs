namespace AudioFileSorter.Model;

/// <summary>
/// One book's share of the work: the exact files to read and the exact paths to write.
/// Produced by <see cref="SortPlanner"/> before any copying starts.
/// </summary>
public sealed record PlannedCopy
{
    public required OpenAudible Book { get; init; }

    /// <summary>The book as a person would name it, for progress and problem reports.</summary>
    public required string Title { get; init; }

    /// <summary>
    /// Who the book is, whatever its title or file is called: its ASIN, Key or ProductID (the first
    /// the export gives, compared without regard to case), or else "file:" and the name of its audio
    /// file. What the <see cref="LibraryManifest"/> records it under. Null for a book missing from
    /// the source that has none of those.
    /// </summary>
    public string? BookId { get; init; }

    /// <summary>The audio is not in the source folder, so nothing of the book is copied, not even its PDF.</summary>
    public bool IsMissingFromSource { get; init; }

    /// <summary>The book's folder, to create before copying, or null when there is nothing to copy.</summary>
    public string? TargetDirectory { get; init; }

    public string? AudioSource { get; init; }
    public string? AudioDestination { get; init; }

    /// <summary>
    /// A copy of the audio already in the destination, to be moved to <see cref="AudioDestination"/>
    /// before the update check: the book's own file from the folder the manifest records, when the
    /// book has moved (its author, series, number or title changed), or one an older version left loose that
    /// is this book's (see <see cref="SortPlanner"/>). Null when there is none.
    /// </summary>
    public string? AudioMoveFrom { get; init; }

    public string? PdfSource { get; init; }
    public string? PdfDestination { get; init; }

    /// <summary>As <see cref="AudioMoveFrom"/>, for the PDF.</summary>
    public string? PdfMoveFrom { get; init; }

    /// <summary>
    /// The book's cover in the source and where it goes, when covers are asked for and it has one. Like
    /// its details below it is a courtesy (see <see cref="IsCourtesyFile"/>): the book is sorted with or without.
    /// </summary>
    public string? CoverSource { get; init; }
    public string? CoverDestination { get; init; }

    /// <summary>The same cover already in the destination, off the record beside the audio in <see cref="AudioMoveFrom"/>.</summary>
    public string? CoverMoveFrom { get; init; }

    /// <summary>What the book's details file is to hold (see <see cref="DetailsFile"/>), when details are asked for, and where it goes.</summary>
    public byte[]? Details { get; init; }
    public string? DetailsDestination { get; init; }

    /// <summary>As <see cref="CoverMoveFrom"/>, for the details file.</summary>
    public string? DetailsMoveFrom { get; init; }

    /// <summary>
    /// The book's other files on record, moving with it to its new folder under its new name: a PDF no
    /// longer in the source, its audio in a format it has changed from, its cover and details. Empty unless
    /// the book moves, or has a cover or details to rename with it.
    /// </summary>
    public IReadOnlyList<(string From, string To)> OtherMoves { get; init; } = [];

    /// <summary>
    /// The book's folder holds other books' folders that this run moves out of it, as the folder of the
    /// series "Dune" does when books go straight under their author and one of them is called "Dune". The book
    /// is only sorted once they have gone, and left where it is when they have not.
    /// </summary>
    public bool WaitsForFolder { get; init; }

    /// <summary>
    /// The files another book moves out of the book's folder first, as when a series is numbered anew and book 2 becomes
    /// book 3. The book is only sorted once they have gone, and left where it is when they have not.
    /// </summary>
    public IReadOnlyList<string> WaitsForFiles { get; init; } = [];

    /// <summary>How many books have to move, one after the other, before this one can (see <see cref="WaitsForFiles"/>).</summary>
    public int Turn { get; init; }

    /// <summary>
    /// Why this book cannot be written (when <see cref="HasWork"/> is false), or an issue worth
    /// surfacing about one that can. Null when all is well.
    /// </summary>
    public string? Warning { get; init; }

    /// <summary>
    /// Whether <paramref name="path"/> is a cover or a details file. They come along with a book but say
    /// nothing about which book it is, or whose its folder is, and no trouble with one fails the book.
    /// </summary>
    internal static bool IsCourtesyFile(string path)
    {
        var extension = Path.GetExtension(path);
        return string.Equals(extension, DetailsFile.Extension, StringComparison.OrdinalIgnoreCase) ||
               CoverLocator.ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    public bool HasWork => TargetDirectory is not null && (AudioDestination is not null || PdfDestination is not null);
}
