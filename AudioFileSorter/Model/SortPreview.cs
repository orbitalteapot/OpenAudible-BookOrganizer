namespace AudioFileSorter.Model;

/// <summary>What a sort does with one book. Each is one bucket of <see cref="SortCounts"/>, which says what they mean.</summary>
public enum PreviewAction
{
    New,
    Updated,
    Moved,
    UpToDate,
    NotFound,
    Failed
}

/// <summary>What a sort would do with one book.</summary>
/// <param name="Title">The book as a person would name it: "We Are Legion (We Are Bob) — Dennis E. Taylor".</param>
/// <param name="From">
/// The folder the book's files would leave, relative to the destination with '/' separators. Always given
/// for a book that is <see cref="PreviewAction.Moved"/>, where it equals <paramref name="To"/> when only the
/// files get a new name, and for a new or updated book that also changes folder. Null for every other book.
/// </param>
/// <param name="To">
/// The book's folder, relative to the destination with '/' separators. Null when the book gets none: it is
/// not in the source folder, repeats a book listed before it, or no folder could be found for it.
/// </param>
/// <param name="Bytes">What would be copied for it, 0 when nothing is.</param>
/// <param name="Message">What is worth knowing about the book, in plain language, or null when all is well.</param>
public sealed record PreviewItem(string Title, PreviewAction Action, string? From, string? To, long Bytes, string? Message);

/// <summary>What a sort would do, found out without writing anything (see <see cref="FileSorter.PreviewAsync"/>).</summary>
/// <param name="BytesToCopy">What the sort would copy in all; moving books within the destination copies nothing.</param>
/// <param name="Items">One item per book in the export, in its order.</param>
/// <param name="Problems">The problems the sort would report, as in <see cref="SortSummary.Problems"/>.</param>
/// <param name="ProblemCount">All problems, which may be more than <paramref name="Problems"/> holds.</param>
public sealed record SortPreview(
    int TotalBooks,
    SortCounts Counts,
    long BytesToCopy,
    IReadOnlyList<PreviewItem> Items,
    IReadOnlyList<SortProblem> Problems,
    int ProblemCount)
{
    /// <summary>
    /// The room there is on the destination's disk, as its file system says, or null when it does not. A few say something that is not
    /// true, so it is worth a warning and no more.
    /// </summary>
    public long? FreeBytes { get; init; }
}
