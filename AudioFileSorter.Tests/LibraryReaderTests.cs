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
        Assert.Contains("File > Export", refused.Message);
    }

    [Fact]
    public async Task A_damaged_JSON_file_is_refused()
    {
        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => Read("""[{ "title": "x" """));

        Assert.StartsWith("The JSON file could not be read: ", refused.Message);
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

    private static async Task<CsvParseResult> Read(string content)
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Root, "library.json");
        await File.WriteAllTextAsync(path, content);
        return await LibraryReader.ParseAsync(path, CancellationToken.None);
    }
}
