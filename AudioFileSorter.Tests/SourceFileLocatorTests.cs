using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>Where a book's files are found, from what an export says of where they were when it was written.</summary>
public class SourceFileLocatorTests
{
    [Theory]
    [InlineData("/data/OpenAudible/books/Kevin Hearne/Hounded/Hounded.m4b")]
    [InlineData(@"C:\Users\me\OpenAudible\books\Kevin Hearne\Hounded\Hounded.m4b")]
    [InlineData("Kevin Hearne/Hounded/Hounded.m4b")]
    public void A_book_in_a_folder_of_its_own_is_found_wherever_the_library_is_now(string recorded)
    {
        using var workspace = new TempWorkspace();
        var audio = workspace.WriteSourceFile("Kevin Hearne/Hounded/Hounded.m4b");
        var pdf = workspace.WriteSourceFile("Kevin Hearne/Hounded/Hounded.pdf");
        workspace.WriteSourceFile("Hounded/Hounded.m4b", "another book");
        workspace.WriteSourceFile("Hounded.m4b", "another book");

        foreach (var filename in new[] { "Hounded", null })
        {
            var book = TempWorkspace.Book(filename: filename, m4b: recorded, pdf: Path.ChangeExtension(recorded, ".pdf"));
            Assert.Equal(audio, SourceFileLocator.FindAudioFile(book, workspace.Source));
            Assert.Equal(pdf, SourceFileLocator.FindPdfFile(book, workspace.Source));
            Assert.Equal(pdf, SourceFileLocator.FindPdfFile(TempWorkspace.Book(filename: filename, m4b: recorded), workspace.Source));
        }

        Assert.Equal(audio, SourceFileLocator.FindAudioFile(TempWorkspace.Book(filename: "Hounded", m4b: null, mp3: recorded), workspace.Source));
    }

    [Fact]
    public void The_folder_that_holds_the_books_folder_will_do_too()
    {
        using var workspace = new TempWorkspace();
        var flat = workspace.WriteSourceFile("books/Flat.m4b");
        var deep = workspace.WriteSourceFile("books/An Author/Deep/Deep.m4b");

        Assert.Equal(flat, SourceFileLocator.FindAudioFile(TempWorkspace.Book(filename: "Flat", m4b: "/data/books/Flat.m4b"), workspace.Source));
        Assert.Equal(deep, SourceFileLocator.FindAudioFile(TempWorkspace.Book(filename: "Deep", m4b: "/data/books/An Author/Deep/Deep.m4b"), workspace.Source));
    }

    [Fact]
    public void The_chosen_folder_comes_before_where_the_book_once_was()
    {
        using var workspace = new TempWorkspace();
        var before = Path.Combine(workspace.Root, "before", "Foo.m4b");
        Directory.CreateDirectory(Path.GetDirectoryName(before)!);
        File.WriteAllText(before, "audio");
        var book = TempWorkspace.Book(filename: "Foo", m4b: before);

        Assert.Equal(before, SourceFileLocator.FindAudioFile(book, workspace.Source));
        Assert.Equal(workspace.WriteSourceFile("Foo.m4b"), SourceFileLocator.FindAudioFile(book, workspace.Source));
    }

    [Theory]
    [InlineData("/data/../../secret/Foo.m4b")]
    [InlineData("/")]
    [InlineData("Foo.m4b")]
    [InlineData("yes")]
    public void A_path_that_leads_nowhere_is_no_match(string recorded)
    {
        using var workspace = new TempWorkspace();

        Assert.Null(SourceFileLocator.FindAudioFile(TempWorkspace.Book(filename: "Foo", m4b: recorded, filePaths: recorded), workspace.Source));
        Assert.All(
            SourceFileLocator.FoldersFor(TempWorkspace.Book(filename: "Foo", m4b: recorded), workspace.Source).Where(folder => folder.StartsWith(workspace.Source, StringComparison.Ordinal)),
            folder => Assert.DoesNotContain("..", folder));
    }

    [Fact]
    public async Task Two_books_with_the_same_title_in_folders_of_their_own_are_not_mixed_up()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Ann/Emma/Emma.m4b", "by Ann");
        workspace.WriteSourceFile("Bob/Emma/Emma.m4b", "by Bob");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Emma", author: "Ann", filename: "Emma", asin: "1", m4b: "/data/books/Ann/Emma/Emma.m4b"),
            TempWorkspace.Book(title: "Emma", author: "Bob", filename: "Emma", asin: "2", m4b: "/data/books/Bob/Emma/Emma.m4b")
        ];

        for (var sort = 0; sort < 2; sort++)
        {
            var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

            Assert.Equal((sort == 0 ? 2 : 0, sort == 0 ? 0 : 2), (summary.Counts.New, summary.Counts.UpToDate));
            Assert.Equal("by Ann", File.ReadAllText(Path.Combine(workspace.Destination, "Ann", "Emma", "Emma.m4b")));
            Assert.Equal("by Bob", File.ReadAllText(Path.Combine(workspace.Destination, "Bob", "Emma", "Emma.m4b")));
        }
    }
}
