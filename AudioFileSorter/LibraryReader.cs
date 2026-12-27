using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Reads an OpenAudible library export, as CSV or as JSON. Which of the two it is, is told by what the
/// file holds, never by its name: a JSON file starts with a bracket or a brace, which no CSV export does.
/// </summary>
public static class LibraryReader
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>One field of a book.</summary>
    /// <param name="Keys">
    /// What its key is called, without case, spaces or punctuation: the names OpenAudible uses first, then the CSV
    /// export's (see <see cref="AudiobookMap"/>) and others for the same thing. The first that holds something is taken.
    /// </param>
    /// <param name="ListSeparator">What the values of a list are set apart by, as the CSV export would have them in one cell.</param>
    private sealed record Field(string[] Keys, Action<OpenAudible, string> Set, string ListSeparator = ", ");

    private static readonly Field[] Fields =
    [
        new(["key"], (book, value) => book.Key = value),
        new(["title", "booktitle"], (book, value) => book.Title = value),
        new(["author", "authors"], (book, value) => book.Author = value),
        new(["narratedby", "narrator", "narrators"], (book, value) => book.NarratedBy = value),
        new(["purchasedate", "purchased", "datepurchased"], (book, value) => book.PurchaseDate = LenientValues.ParseDate(value)),
        new(["duration", "length", "runtime"], (book, value) => book.Duration = value),
        new(["releasedate", "released", "publicationdate"], (book, value) => book.ReleaseDate = LenientValues.ParseDate(value)),
        new(["ratingaverage", "averating", "averagerating", "rating"], (book, value) => book.AveRating = LenientValues.ParseNumber(value)),
        new(["genre", "genres"], (book, value) => book.Genre = value, ListSeparator: "; "),
        new(["seriesname", "series", "seriestitle"], (book, value) => book.SeriesName = value),
        new(["seriessequence", "seriesnumber", "sequence"], (book, value) => book.SeriesSequence = value),
        new(["productid"], (book, value) => book.ProductID = value),
        new(["asin"], (book, value) => book.ASIN = value),
        new(["bookurl", "link"], (book, value) => book.BookURL = value),
        new(["summary"], (book, value) => book.Summary = value),
        new(["description"], (book, value) => book.Description = value),
        new(["ratingcount", "numratings"], (book, value) => book.RatingCount = LenientValues.ParseWholeNumber(value)),
        new(["publisher"], (book, value) => book.Publisher = value),
        new(["titleshort", "shorttitle"], (book, value) => book.ShortTitle = value),
        new(["copyright"], (book, value) => book.Copyright = value),
        new(["authorurl", "authorlink"], (book, value) => book.AuthorURL = value),
        new(["filename"], (book, value) => book.Filename = value),
        new(["seriesurl", "serieslink"], (book, value) => book.SeriesURL = value),
        new(["abridged"], (book, value) => book.Abridged = value),
        new(["language"], (book, value) => book.Language = value),
        new(["pdfurl"], (book, value) => book.PDFURL = value),
        new(["imageurl", "coverurl"], (book, value) => book.ImageURL = value),
        new(["region"], (book, value) => book.Region = value),
        new(["filepaths", "files", "filepath"], (book, value) => book.FilePaths = value, ListSeparator: "|"),
        new(["ayce"], (book, value) => book.AYCE = LenientValues.ParseBoolean(value)),
        new(["readstatus"], (book, value) => book.ReadStatus = value),
        new(["userid", "user"], (book, value) => book.UserID = value),
        new(["audibleaax", "aax"], (book, value) => book.AudibleAAX = value),
        new(["image", "cover"], (book, value) => book.Image = value),
        new(["m4b"], (book, value) => book.M4B = value),
        new(["mp3"], (book, value) => book.MP3 = value),
        new(["pdf"], (book, value) => book.PDF = value)
    ];

    /// <summary>Keys that identify an object as a book, as the parser of the CSV export has headers that do.</summary>
    private static readonly string[] RecognisedKeys =
        ["title", "titleshort", "shorttitle", "author", "authors", "filename", "filepaths", "files", "asin"];

    /// <summary>
    /// Reads every book in the export, skipping what cannot be read and saying so in the warnings.
    /// </summary>
    /// <exception cref="ArgumentException">No path was supplied.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not an OpenAudible export. The message is worded for the person who chose it.</exception>
    /// <exception cref="IOException">The file cannot be read right now.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    public static async Task<CsvParseResult> ParseAsync(string? path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The library export was not found: {path}", path);
        }

        if (await IsSpreadsheetAsync(path, cancellationToken))
        {
            throw new InvalidDataException(
                "This is an Excel file, which the organizer cannot read. Export your library from OpenAudible again with " +
                "File > Export Book List, and save it as CSV or JSON.");
        }

        if (!await StartsLikeJsonAsync(path, cancellationToken))
        {
            return await new CsvParser().ParseAsync(path, cancellationToken);
        }

        var (encoding, warning) = await ExportEncoding.DetectAsync(path, cancellationToken);
        return ReadJson(await File.ReadAllTextAsync(path, encoding, cancellationToken), warning, cancellationToken);
    }

    /// <summary>
    /// Undoes what an export does to names meant for people: some of its titles are taken from a web page as they are, with "&amp;amp;" for "&amp;".
    /// File names are left alone, as they are what the files are called.
    /// </summary>
    internal static void Tidy(OpenAudible book)
    {
        var written = new OpenAudible { Title = book.Title, ShortTitle = book.ShortTitle, Author = book.Author, SeriesName = book.SeriesName, SeriesSequence = book.SeriesSequence };
        book.Title = Decoded(book.Title);
        book.ShortTitle = Decoded(book.ShortTitle);
        book.Author = Decoded(book.Author);
        book.NarratedBy = Decoded(book.NarratedBy);
        book.SeriesName = Decoded(book.SeriesName);
        book.Publisher = Decoded(book.Publisher);
        book.Genre = Decoded(book.Genre);
        if ((book.Title, book.ShortTitle, book.Author, book.SeriesName) != (written.Title, written.ShortTitle, written.Author, written.SeriesName))
        {
            book.AsWritten = written;
        }

        static string? Decoded(string? text) => text?.Contains('&') == true ? WebUtility.HtmlDecode(text) : text;
    }

    /// <summary>Whether the file is a spreadsheet, which OpenAudible can export the book list as too: xlsx is a zip archive.</summary>
    private static async Task<bool> IsSpreadsheetAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var start = new byte[4];
        var read = await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken);
        return read == start.Length && (start.AsSpan().SequenceEqual("PK\u0003\u0004"u8) || start.AsSpan().SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }));
    }

    private static async Task<bool> StartsLikeJsonAsync(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[256];
        while (await reader.ReadAsync(buffer, cancellationToken) is var read and > 0)
        {
            if (buffer.AsSpan(0, read).TrimStart() is { IsEmpty: false } text)
            {
                return text[0] is '[' or '{';
            }
        }

        return false;
    }

    private static CsvParseResult ReadJson(string json, string? encodingWarning, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(json, JsonOptions);
            return ReadBooks(FindBooks(document.RootElement), encodingWarning, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The JSON file is damaged or not complete. Export the book list from OpenAudible again.", ex);
        }
    }

    /// <summary>The list of books: the file itself, or the one list of books in it.</summary>
    private static JsonElement FindBooks(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root.GetArrayLength() == 0 || root.EnumerateArray().Any(LooksLikeABook) ? root : throw NotALibrary();
        }

        var lists = root.EnumerateObject().Select(property => property.Value).Where(value => value.ValueKind == JsonValueKind.Array).ToList();
        var bookLists = lists.Where(list => list.EnumerateArray().Any(LooksLikeABook)).ToList();
        return bookLists.Count == 1 ? bookLists[0]
            : lists.Count == 1 && lists[0].GetArrayLength() == 0 && !LooksLikeABook(root) ? lists[0]
            : throw NotALibrary();
    }

    private static bool LooksLikeABook(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any(property => RecognisedKeys.Contains(NormaliseKey(property)));

    private static InvalidDataException NotALibrary() => new(
        "This file does not look like an OpenAudible export: it holds no list of books with a title, author, " +
        "file name or ASIN. Export your library from OpenAudible with File > Export Book List and try again.");

    private static CsvParseResult ReadBooks(JsonElement list, string? encodingWarning, CancellationToken cancellationToken)
    {
        var books = new List<OpenAudible>();
        var warnings = new[] { encodingWarning }.OfType<string>().ToList();
        var position = 0;
        foreach (var element in list.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            position++;

            // One unreadable entry must not cost the user the other several hundred.
            var (book, problem) = ReadBook(element);
            if (book is not null)
            {
                books.Add(book);
            }
            else if (warnings.Count < CsvParser.MaxReportedWarnings)
            {
                warnings.Add($"Entry {position} could not be read and was skipped: {problem}");
            }
        }

        return new CsvParseResult { Books = books, SkippedRows = position - books.Count, Warnings = warnings };
    }

    private static (OpenAudible? Book, string? Problem) ReadBook(JsonElement element)
    {
        if (!LooksLikeABook(element))
        {
            return (null, "it is not a book.");
        }

        try
        {
            var values = element.EnumerateObject().ToLookup(NormaliseKey, property => property.Value);
            var book = new OpenAudible();
            foreach (var field in Fields)
            {
                var text = field.Keys.SelectMany(key => values[key]).Select(value => Text(value, field.ListSeparator)).FirstOrDefault(text => text is not null);
                if (text is not null)
                {
                    field.Set(book, text);
                }
            }

            Tidy(book);
            return (book, null);
        }
        catch (InvalidOperationException)
        {
            // Text with half of a surrogate pair ("\ud83d" alone), which no string can hold.
            return (null, "it holds text that is not valid.");
        }
    }

    /// <summary>
    /// A value as the CSV export would have it in its cell, or null when there is nothing in it. A "no" is
    /// nothing too: every field that can hold one, such as the one saying there is an M4B, is blank for it.
    /// </summary>
    private static string? Text(JsonElement value, string listSeparator)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim();
            case JsonValueKind.Number:
                // A tool that rewrites an export may make "1" a 1.0, which would be "Book 1.0".
                return value.TryGetDecimal(out var number) ? number.ToString("0.############################", CultureInfo.InvariantCulture) : value.GetRawText();
            case JsonValueKind.True:
                return "true";
            case JsonValueKind.Array:
                var texts = value.EnumerateArray()
                    .Where(item => item.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    .Select(item => Text(item, listSeparator))
                    .OfType<string>()
                    .ToList();
                return texts.Count == 0 ? null : string.Join(listSeparator, texts);
            default:
                return null;
        }
    }

    /// <summary>"series_name", "seriesName" and "Series Name" are one key. Empty for one that is not valid text.</summary>
    private static string NormaliseKey(JsonProperty property)
    {
        try
        {
            return new string(property.Name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        }
        catch (InvalidOperationException)
        {
            return string.Empty;
        }
    }
}
