using System.Text.RegularExpressions;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Derives the folder and file names for a book from its OpenAudible metadata.
/// Pure functions only: nothing here touches the filesystem and nothing mutates the
/// <see cref="OpenAudible"/> instance it is given, so the parsed library stays exactly as it was
/// read from the CSV even after a sort has run.
/// </summary>
public static class BookNaming
{
    private static readonly string[] ContributorDescriptors =
    [
        "foreword", "afterword", "editor", "contributor", "adaptation", "music",
        "translator", "translatoreditor", "introduction", "preface", "illustrator"
    ];

    private static readonly string[] KnownNonAuthorSegments =
        ["the great courses", "crystal lake publishing", "crystal lake audio"];

    /// <summary>
    /// A number, and what makes it a half one or a range. ".5" is one half, but the dot of "Vol.5" is only a dot. "1 - 3" and
    /// "1\u20133" are omnibus editions like "1-3", unless it is "1 - 2nd edition". "1,5" is how much of Europe writes 1.5, but
    /// "1,2" is as likely books 1 and 2, so a comma only counts before a lone 5, and "4,5" is left alone.
    /// </summary>
    private static readonly Regex SequenceValueRegex = new(
        @"(?<=^|[\s#])[.,](?<fraction>\d+)" +
        @"|(?!4,5)(?<first>\d+),(?<fraction>5)(?![\d.,])" +
        @"|(?<first>\d+(?:\.\d+)?)(?:-(?<last>\d+(?:\.\d+)?)|\s*[-\u2013\u2014]\s*(?<last>\d+(?:\.\d+)?)(?!\p{L}|\d|\.\d))?",
        RegexOptions.Compiled);

    private static readonly Regex EarlierSequenceValueRegex = new(@"\d+(?:\.\d+)?(?:-\d+(?:\.\d+)?)?", RegexOptions.Compiled);

    public const string UnknownAuthor = "Unknown";
    public const string UnknownTitle = "Unknown";

    /// <summary>Builds the naming plan for a book without modifying the book itself.</summary>
    public static BookSortPlan BuildPlan(OpenAudible book)
    {
        ArgumentNullException.ThrowIfNull(book);

        var seriesName = PathSanitizer.SanitizeSegment(book.SeriesName);

        return new BookSortPlan
        {
            Author = ResolveAuthor(book.Author),
            SeriesName = seriesName,
            // A sequence without a series has nowhere to live, so drop it rather than creating
            // a stray "Book 3" folder directly under the author.
            SeriesSequence = seriesName is null ? null : ResolveSeriesSequence(book.SeriesSequence),
            FileStem = ResolveFileStem(book)
        };
    }

    /// <summary>
    /// The folders a book is filed in below the destination, outermost first, in <paramref name="layout"/>:
    /// its author's, its series' when the layout has series folders and the book is in one, and its own.
    /// The names before a sort looks at the disk: it keeps to a folder already there that means the same,
    /// and tells same-named books apart with " (2)", or by their full titles where only the short ones are the same.
    /// </summary>
    public static IReadOnlyList<string> FolderNames(BookSortPlan plan, FolderLayout layout)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.SeriesName is null || layout == FolderLayout.AuthorTitle)
        {
            return [plan.Author, plan.FileStem];
        }

        var bookFolder = (plan.SeriesSequence, layout) switch
        {
            ({ } number, FolderLayout.BookNumber) => NumberFolder(number),
            ({ } number, FolderLayout.BookNumberTitle) => NumberedTitle(number, plan.FileStem),
            _ => plan.FileStem
        };
        return [plan.Author, plan.SeriesName, bookFolder];
    }

    /// <summary>"Book 1": the folder of a numbered book in <see cref="FolderLayout.BookNumber"/>.</summary>
    internal static string NumberFolder(string number) => $"Book {number}";

    /// <summary>
    /// "Book 1 - Title": the folder of a numbered book in <see cref="FolderLayout.BookNumberTitle"/>. The number
    /// can push a long title over what a folder name may hold, so it is cut to size as every other name is.
    /// </summary>
    internal static string NumberedTitle(string number, string title)
    {
        var name = NumberedTitlePrefix(number) + title;
        return PathSanitizer.SanitizeSegment(name) ?? name;
    }

    /// <summary>What <see cref="NumberedTitle"/> puts before the title.</summary>
    internal static string NumberedTitlePrefix(string number) => $"{NumberFolder(number)} - ";

    /// <summary>
    /// Cleans an author cell, which in OpenAudible exports frequently carries contributors
    /// ("Jane Doe, John Roe - translator") and publisher noise alongside the real author.
    /// </summary>
    public static string ResolveAuthor(string? rawAuthor)
    {
        var sanitized = PathSanitizer.SanitizeSegment(rawAuthor);
        if (sanitized is null)
        {
            return UnknownAuthor;
        }

        var authorSegments = SplitAuthors(sanitized);
        if (authorSegments.Count == 0)
        {
            return UnknownAuthor;
        }

        // Joining segments can push the value back over the segment budget.
        return PathSanitizer.SanitizeSegment(string.Join(", ", authorSegments)) ?? UnknownAuthor;
    }

    /// <summary>The authors an author cell names, without its contributors and publisher noise. Empty when it names none.</summary>
    internal static List<string> SplitAuthors(string authors)
    {
        var authorSegments = new List<string>();
        foreach (var rawSegment in authors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var segment = rawSegment.Trim();
            var namePart = segment;
            string? descriptorPart = null;

            var separatorIndex = segment.IndexOf(" - ", StringComparison.Ordinal);
            if (separatorIndex >= 0)
            {
                namePart = segment[..separatorIndex].Trim();
                descriptorPart = segment[(separatorIndex + 3)..].Trim();
            }

            if (!string.IsNullOrWhiteSpace(descriptorPart) && IsContributorDescriptor(descriptorPart))
            {
                if (authorSegments.Count > 0)
                {
                    break;
                }

                continue;
            }

            if (authorSegments.Count > 0 && IsKnownNonAuthorSegment(namePart))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(namePart))
            {
                authorSegments.Add(namePart);
            }
        }

        return authorSegments.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Extracts the numeric part of a series sequence ("Book 3", "3.5", "2-3"), from the text as the export has it: made safe
    /// for a folder name first, ".5" would have lost its dot and be book 5.
    /// </summary>
    public static string? ResolveSeriesSequence(string? rawSequence)
    {
        var match = SequenceValueRegex.Match(rawSequence?.Trim() ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }

        var (first, fraction, last) = (match.Groups["first"].Value, match.Groups["fraction"], match.Groups["last"]);
        var number = fraction.Success ? $"{(first.Length == 0 ? "0" : first)}.{fraction.Value}"
            : last.Success ? $"{first}-{last.Value}"
            : first;
        return PathSanitizer.SanitizeSegment(number);
    }

    /// <summary>
    /// What version 3.1.4 and before made of a series sequence (see <see cref="ResolveSeriesSequence"/>): ".5" was book 5 to them, "1 - 3" and
    /// "1,5" were book 1. For finding the books they filed, never for naming a folder.
    /// </summary>
    internal static string? EarlierSeriesSequence(string? rawSequence)
    {
        var match = EarlierSequenceValueRegex.Match(PathSanitizer.SanitizeSegment(rawSequence) ?? string.Empty);
        return match.Success ? match.Value : null;
    }

    /// <summary>
    /// Picks the base name for the copied file. Falling through Short Title, Title and the
    /// source file name matters: when an export has no "Short Title" column every book would
    /// otherwise be written as "Unknown", and each one would overwrite the last.
    /// </summary>
    public static string ResolveFileStem(OpenAudible book)
    {
        ArgumentNullException.ThrowIfNull(book);

        var fileNameStem = string.IsNullOrWhiteSpace(book.Filename)
            ? null
            : Path.GetFileNameWithoutExtension(book.Filename.Trim());

        return PathSanitizer.SanitizeSegmentOrFallback(
            UnknownTitle,
            book.ShortTitle,
            book.Title,
            fileNameStem,
            book.ASIN);
    }

    private static bool IsContributorDescriptor(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        return ContributorDescriptors.Any(normalized.Contains);
    }

    private static bool IsKnownNonAuthorSegment(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        return Array.IndexOf(KnownNonAuthorSegments, normalized) >= 0;
    }
}
