using System.Text;
using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

public class LibraryReaderTests
{
    [Fact]
    public async Task A_JSON_export_is_read_with_the_keys_OpenAudible_writes()
    {
        var result = await Read(
            """
            [
              {
                "author": "Dennis E. Taylor", "title": "We Are Legion (We Are Bob): Bobiverse, Book 1", "title_short": "We Are Legion (We Are Bob)",
                "narrated_by": "Ray Porter", "release_date": "2016-09-20", "purchase_date": "2017-01-02", "publisher": "Audible Studios",
                "asin": "B01L082SCI", "summary": "Bob.", "language": "english", "series_name": "Bobiverse", "series_sequence": "1",
                "rating_average": 4.8, "rating_count": 12345, "filename": "We Are Legion", "duration": "9:56", "genre": "Science Fiction",
                "product_id": "BK_1", "image": "legion.jpg", "image_url": "https://example.com/i.jpg", "file_paths": "/books/We Are Legion.m4b",
                "m4b": true, "mp3": false, "pdf": null, "ayce": true
              }
            ]
            """);

        var book = Assert.Single(result.Books);
        Assert.Equal("We Are Legion (We Are Bob): Bobiverse, Book 1", book.Title);
        Assert.Equal("We Are Legion (We Are Bob)", book.ShortTitle);
        Assert.Equal("Dennis E. Taylor", book.Author);
        Assert.Equal("Ray Porter", book.NarratedBy);
        Assert.Equal(new DateTime(2016, 9, 20), book.ReleaseDate);
        Assert.Equal(new DateTime(2017, 1, 2), book.PurchaseDate);
        Assert.Equal("B01L082SCI", book.ASIN);
        Assert.Equal("Bob.", book.Summary);
        Assert.Equal(("Bobiverse", "1"), (book.SeriesName, book.SeriesSequence));
        Assert.Equal((4.8, 12345), (book.AveRating, book.RatingCount));
        Assert.Equal(("We Are Legion", "/books/We Are Legion.m4b"), (book.Filename, book.FilePaths));
        Assert.Equal(("9:56", "Science Fiction", "BK_1"), (book.Duration, book.Genre, book.ProductID));
        Assert.Equal(("legion.jpg", "https://example.com/i.jpg"), (book.Image, book.ImageURL));
        Assert.Equal(("true", null, null, true), (book.M4B, book.MP3, book.PDF, book.AYCE));
        Assert.Empty(result.Warnings);
    }

    /// <summary>The header and the form of the values are those of an export of 2026.</summary>
    [Fact]
    public async Task A_CSV_export_is_read_as_OpenAudible_writes_it()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "books.csv");
        File.WriteAllText(path,
            """
            "Key","Title","Author","Narrated By","Purchase Date","Duration","Release Date","Ave. Rating","Genre","Series Name","Series Sequence","Product ID","ASIN","Book URL","Summary","Description","Rating Count","Publisher","Short Title","Copyright","Author URL","File name","Series URL","Abridged","Language","PDF URL","Image URL","Region","File Paths","Finished","AYCE","Read Status","User ID","Position (ms)","Image","M4B","PDF"
            "BK_1","A Study: Holmes &amp; Watson, Book 1","A. Doyle","R. Porter","2024-05-06","09:38:00","2023-01-02","4.340740740740741","Mystery:Crime","Holmes & Watson","0.5-3","BK_1","B001","","","","27","","A Study","","","A Study - Holmes & Watson, Book 1","","","english","","","US","","","","","","0","/data/art/A Study.jpg","/data/books/A. Doyle/A Study/A Study.m4b","/data/books/A. Doyle/A Study/A Study.pdf"
            """);
        workspace.WriteSourceFile("A. Doyle/A Study/A Study.m4b", "the audio");
        workspace.WriteSourceFile("A. Doyle/A Study/A Study.pdf", "the pdf");

        var result = await LibraryReader.ParseAsync(path, CancellationToken.None);
        var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, result.Books);

        Assert.Empty(result.Warnings);
        var book = Assert.Single(result.Books);
        Assert.Equal(("A Study: Holmes & Watson, Book 1", "Holmes & Watson", "A Study - Holmes & Watson, Book 1"), (book.Title, book.SeriesName, book.Filename));
        Assert.Equal(1, summary.Counts.New);
        Assert.Equal(["A Study.m4b", "A Study.pdf"], workspace.DestinationFiles().Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("Tom &amp; Jerry", "Tom & Jerry")]
    [InlineData("Ain&#39;t I &quot;Me&quot;", "Ain't I \"Me\"")]
    [InlineData("AT&T & R&D; more", "AT&T & R&D; more")]
    public async Task Names_that_were_taken_from_a_web_page_are_read_as_meant(string written, string meant)
    {
        var name = System.Text.Json.JsonSerializer.Serialize(written);
        var book = Assert.Single((await Read($$"""[{ "title": {{name}}, "title_short": {{name}}, "author": {{name}}, "series_name": {{name}}, "filename": {{name}} }]""")).Books);

        Assert.Equal((meant, meant, meant, meant, written), (book.Title, book.ShortTitle, book.Author, book.SeriesName, book.Filename));
    }

    [Fact]
    public async Task An_Excel_file_is_named_as_that()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "books.xlsx");
        File.WriteAllBytes(path, [.. "PK\u0003\u0004"u8, .. new byte[100]]);

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => LibraryReader.ParseAsync(path, CancellationToken.None));

        Assert.StartsWith("This is an Excel file", refused.Message);
    }

    [Theory]
    [InlineData("""{ "books": [{ "Series Name": "Saga", "SeriesSequence": 2, "Title": "Foo", "RATING-COUNT": "1,234" }] }""")]
    [InlineData("""{ "version": 3, "tags": ["a"], "library": [{ "series_name": "Saga", "series_sequence": "2", "title": "Foo", "ratingCount": 1234 }], }""")]
    [InlineData("""  [{ "series": "Saga", "series_sequence": 2, "title": null, "booktitle": "Foo", "rating_count": 1234.0 }]""")]
    public async Task Keys_and_values_are_read_whatever_their_form(string json)
    {
        var book = Assert.Single((await Read(json)).Books);

        Assert.Equal(("Saga", "2", "Foo", 1234), (book.SeriesName, book.SeriesSequence, book.Title, book.RatingCount));
    }

    [Fact]
    public async Task Lists_read_as_one_cell_would()
    {
        var book = Assert.Single((await Read(
            """[{ "title": "Foo", "authors": ["A", "B"], "genres": ["Mystery, Thriller", "Crime"], "files": ["/a/Foo.m4b", "/a/Foo.pdf"] }]""")).Books);

        Assert.Equal(("A, B", "Mystery, Thriller; Crime", "/a/Foo.m4b|/a/Foo.pdf"), (book.Author, book.Genre, book.FilePaths));
    }

    [Fact]
    public async Task A_book_that_only_says_where_its_audio_is_can_be_sorted()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Foo.m4b");
        var path = Path.Combine(workspace.Root, "library.json");
        File.WriteAllText(path, """[{ "title": "Foo", "author": "A", "m4b": "D:\\OpenAudible\\books\\Foo.m4b" }]""");

        var books = (await LibraryReader.ParseAsync(path, CancellationToken.None)).Books;
        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(["A/Foo/Foo.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task An_entry_that_cannot_be_read_costs_no_other_book()
    {
        var result = await Read("""[{ "title": "One" }, 7, null, { "color": "red" }, { "title": "half \ud83d" }, { "title": "Two" }]""");

        Assert.Equal(["One", "Two"], result.Books.Select(book => book.Title));
        Assert.Equal(4, result.SkippedRows);
        Assert.Equal(
            [
                "Entry 2 could not be read and was skipped: it is not a book.",
                "Entry 3 could not be read and was skipped: it is not a book.",
                "Entry 4 could not be read and was skipped: it is not a book.",
                "Entry 5 could not be read and was skipped: it holds text that is not valid."
            ],
            result.Warnings);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{ "books": [] }""")]
    public async Task An_empty_library_is_a_library(string json)
    {
        Assert.Empty((await Read(json)).Books);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""[1, 2]""")]
    [InlineData("""[{ "name": "x" }]""")]
    [InlineData("""{ "title": "One book", "files": [] }""")]
    [InlineData("""{ "a": [{ "title": "x" }], "b": [{ "title": "y" }] }""")]
    [InlineData("""{ "\ud83d": 1 }""")]
    public async Task A_file_that_is_no_library_is_refused_with_what_to_do(string json)
    {
        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => Read(json));

        Assert.StartsWith("This file does not look like an OpenAudible export", refused.Message);
        Assert.Contains("File > Export Book List", refused.Message);
    }

    [Fact]
    public async Task A_damaged_JSON_file_is_refused()
    {
        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => Read("""[{ "title": "x" """));

        Assert.Equal("The JSON file is damaged or not complete. Export the book list from OpenAudible again.", refused.Message);
        Assert.NotNull(refused.InnerException);
    }

    [Fact]
    public async Task What_the_file_holds_decides_not_its_name()
    {
        using var workspace = new TempWorkspace();
        var json = Path.Combine(workspace.Root, "export.csv");
        File.WriteAllText(json, "\n\t [{\"title\": \"Ä\"}]", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var csv = Path.Combine(workspace.Root, "export.json");
        File.WriteAllText(csv, "Title,Author\nFoo,Bar\n");

        Assert.Equal("Ä", Assert.Single((await LibraryReader.ParseAsync(json, CancellationToken.None)).Books).Title);
        Assert.Equal("Foo", Assert.Single((await LibraryReader.ParseAsync(csv, CancellationToken.None)).Books).Title);
    }

    [Fact]
    public async Task A_missing_file_and_a_cancellation_are_told_apart()
    {
        using var workspace = new TempWorkspace();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAsync<ArgumentException>(() => LibraryReader.ParseAsync(" ", CancellationToken.None));
        await Assert.ThrowsAsync<FileNotFoundException>(() => LibraryReader.ParseAsync(Path.Combine(workspace.Root, "no.json"), CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LibraryReader.ParseAsync(workspace.WriteCsv("Foo,Bar,x"), canceled.Token));
    }

    [Fact]
    public async Task A_time_with_a_zone_keeps_its_own_date()
    {
        var book = Assert.Single((await Read("""[{ "title": "x", "release_date": "2020-05-01T00:00:00+09:00", "purchase_date": "2020-05-01T00:00:00Z" }]""")).Books);

        Assert.Equal(new DateTime(2020, 5, 1), book.PurchaseDate);
        Assert.Equal(DateTimeKind.Unspecified, book.PurchaseDate!.Value.Kind);
        Assert.Equal(new DateTime(2020, 5, 1), book.ReleaseDate);
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("1.50", "1.5")]
    [InlineData("10", "10")]
    [InlineData("1e1", "10")]
    [InlineData("1e99", "1e99")]
    [InlineData("\"1.0\"", "1.0")]
    public async Task A_number_is_read_without_the_zeros_a_tool_adds(string value, string expected)
    {
        var book = Assert.Single((await Read($$"""[{ "title": "x", "series_name": "Saga", "series_sequence": {{value}} }]""")).Books);

        Assert.Equal(expected, book.SeriesSequence);
    }

    [Fact]
    public async Task A_file_name_that_has_its_extension_already_is_found()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Foo.m4b", "foo");
        workspace.WriteSourceFile("Bar.m4b.m4b", "bar");
        workspace.WriteSourceFile("Bar.m4b", "another book");
        workspace.WriteSourceFile("Foo.pdf", "foo-pdf");
        workspace.WriteSourceFile("Bar.pdf", "another book's pdf");
        var books = (await Read("""[{ "title": "Foo", "author": "A", "asin": "1", "filename": "Foo.m4b" }, { "title": "Bar", "author": "A", "asin": "2", "filename": "Bar.m4b" }]""")).Books;

        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(["A/Bar/Bar.m4b", "A/Foo/Foo.m4b", "A/Foo/Foo.pdf"], workspace.DestinationFiles());

        // A file really called so still comes first.
        Assert.Equal("bar", File.ReadAllText(Path.Combine(workspace.Destination, "A", "Bar", "Bar.m4b")));
    }

    /// <summary>JSON when <paramref name="isJson"/>, or the same export as CSV: both are decoded alike.</summary>
    private static async Task<CsvParseResult> ReadEncoded(bool isJson, Encoding encoding, string title, string author, byte[]? extra = null)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "library.export");
        var text = isJson
            ? $$"""[{ "title": "{{title}}", "author": "{{author}}", "publisher": "MARK" }]"""
            : $"Title,Author,Publisher\n{title},{author},MARK\n";
        var bytes = text.Split("MARK").Select(encoding.GetBytes).ToArray();
        await File.WriteAllBytesAsync(path, [.. encoding.GetPreamble(), .. bytes[0], .. extra ?? [], .. bytes[1]]);
        return await LibraryReader.ParseAsync(path, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_export_saved_as_Windows_text_keeps_its_accents_and_says_so(bool isJson)
    {
        // The apostrophe is no letter in Latin-1, and with the letter before it looks like one of UTF-8's.
        var windows = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

        var result = await ReadEncoded(isJson, windows, "Der Proze\u00df\u2019s", "J\u00fcrgen M\u00fcller");

        var book = Assert.Single(result.Books);
        Assert.Equal(("Der Proze\u00df\u2019s", "J\u00fcrgen M\u00fcller"), (book.Title, book.Author));
        Assert.Contains("UTF-8", Assert.Single(result.Warnings));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_damaged_letter_does_not_cost_the_others_their_accents(bool isJson)
    {
        var result = await ReadEncoded(isJson, new UTF8Encoding(false), "Zo\u00eb \U0001F600", "J\u00fcrgen", extra: [0xFC]);

        var book = Assert.Single(result.Books);
        Assert.Equal(("Zo\u00eb \U0001F600", "J\u00fcrgen", "\uFFFD"), (book.Title, book.Author, book.Publisher));
        Assert.Contains("damaged", Assert.Single(result.Warnings));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unicode_in_any_form_is_read_without_a_warning(bool isJson)
    {
        // Long enough that a letter is cut in two by any buffer it is read through.
        var title = "x" + string.Concat(Enumerable.Repeat("\u00eb\U0001F600", 60_000));
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true) })
        {
            var result = await ReadEncoded(isJson, encoding, title, "J\u00fcrgen");

            Assert.Equal(title, Assert.Single(result.Books).Title);
            Assert.Empty(result.Warnings);
        }
    }

    private static async Task<CsvParseResult> Read(string content)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "library.json");
        await File.WriteAllTextAsync(path, content);
        return await LibraryReader.ParseAsync(path, CancellationToken.None);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Tales &amp; Songs")]
    public async Task Books_that_an_earlier_version_filed_under_the_entities_are_known_again(string? series)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("wp.m4b", "the audio");
        var export = Path.Combine(workspace.Root, "books.csv");
        File.WriteAllText(export, $"Title,Author,ASIN,File name,Series Name,Series Sequence\nWar &amp; Peace,Tom &amp; Jerry,A1,wp,{series},{(series is null ? "" : "1")}\n");
        var folder = series is null ? "Tom &amp; Jerry/War &amp; Peace" : $"Tom &amp; Jerry/{series}/Book 1";
        workspace.WriteDestinationFile($"{folder}/War &amp; Peace.m4b", "the audio");

        var books = (await LibraryReader.ParseAsync(export, CancellationToken.None)).Books;
        var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal([series is null ? "Tom & Jerry/War & Peace/War & Peace.m4b" : "Tom & Jerry/Tales & Songs/Book 1/War & Peace.m4b"], workspace.DestinationFiles());
    }
}
