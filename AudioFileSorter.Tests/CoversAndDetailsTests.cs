using System.Text;
using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// The cover and the details file a sort can put beside a book: optional, on record like the book's other
/// files, and never a reason for a book to fail or to be taken for another.
/// </summary>
public class CoversAndDetailsTests
{
    private static readonly SortOptions Both = new() { CopyCovers = true, WriteDetails = true };

    [Fact]
    public async Task Neither_is_written_unless_asked_for()
    {
        using var workspace = Library();

        await Sort(workspace, SortOptions.Default, Book());

        Assert.Equal(["An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Both_go_beside_the_audio_and_a_second_sort_leaves_them_alone()
    {
        using var workspace = Library();

        var first = await Sort(workspace, Both, Book());
        var second = await Sort(workspace, Both, Book());

        Assert.Equal(["An Author/A Book/A Book.jpg", "An Author/A Book/A Book.m4b", "An Author/A Book/A Book.opf"], workspace.DestinationFiles());
        Assert.Equal("cover", Read(workspace, "A Book.jpg"));
        Assert.Equal(Encoding.UTF8.GetString(DetailsFile.Build(Book())), Read(workspace, "A Book.opf"));
        Assert.Equal(SortCounts.Empty with { New = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
    }

    [Fact]
    public async Task Turning_them_on_for_a_sorted_library_counts_as_updated_and_off_again_leaves_them()
    {
        using var workspace = Library();
        await Sort(workspace, SortOptions.Default, Book());

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [Book()], Both);
        var on = await Sort(workspace, Both, Book());
        var off = await Sort(workspace, SortOptions.Default, Book());

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, on.Counts);
        Assert.Equal("cover".Length + DetailsFile.Build(Book()).Length, preview.BytesToCopy);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, off.Counts);
        Assert.Equal(3, workspace.DestinationFiles().Length);
    }

    [Fact]
    public async Task They_follow_the_source_and_the_export_when_those_change()
    {
        using var workspace = Library();
        await Sort(workspace, Both, Book());
        workspace.WriteSourceFile("a-book.jpg", "a better cover");

        var summary = await Sort(workspace, Both, Book(narrator: "Someone Else"));

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Equal("a better cover", Read(workspace, "A Book.jpg"));
        Assert.Contains("Someone Else", Read(workspace, "A Book.opf"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task They_move_with_their_book_and_get_its_new_name(bool stillWanted)
    {
        using var workspace = Library();
        await Sort(workspace, Both, Book());

        await Sort(workspace, stillWanted ? Both : SortOptions.Default, Book(title: "Renamed", series: "Saga", number: "1"));
        Assert.Equal(["An Author/Saga/Book 1/Renamed.jpg", "An Author/Saga/Book 1/Renamed.m4b", "An Author/Saga/Book 1/Renamed.opf"], workspace.DestinationFiles());

        // In the folder it keeps, too.
        var summary = await Sort(workspace, SortOptions.Default, Book(title: "Again", series: "Saga", number: "1"));
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(["An Author/Saga/Book 1/Again.jpg", "An Author/Saga/Book 1/Again.m4b", "An Author/Saga/Book 1/Again.opf"], workspace.DestinationFiles());
    }

    [Theory]
    [InlineData("A BOOK")]
    [InlineData("A Book!")]
    public async Task Turned_on_later_they_get_the_name_the_audio_kept_when_only_the_spelling_changed(string title)
    {
        using var workspace = Library();
        await Sort(workspace, SortOptions.Default, Book());

        await Sort(workspace, Both, Book(title: title));

        Assert.Equal(["An Author/A Book/A Book.jpg", "An Author/A Book/A Book.m4b", "An Author/A Book/A Book.opf"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, (await Sort(workspace, Both, Book(title: title))).Counts);
    }

    [Fact]
    public async Task One_a_person_put_there_or_changed_is_left_alone_without_a_word()
    {
        using var workspace = Library();
        await Sort(workspace, SortOptions.Default, Book());
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "A Book.jpg"), "my own scan");
        var details = workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "A Book.opf"), "my own notes");

        var foreign = await Sort(workspace, Both, Book());
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, foreign.Counts);
        Assert.Empty(foreign.Problems);

        File.Delete(details);
        await Sort(workspace, Both, Book());

        // One word for another as long, in the middle of a long text: as small a change as can be made.
        var edited = Read(workspace, "A Book.opf").Replace("An Author", "My Author");
        File.WriteAllText(details, edited);
        var changed = await Sort(workspace, Both, Book(narrator: "Someone Else"));

        Assert.Empty(changed.Problems);
        Assert.Equal(edited, Read(workspace, "A Book.opf"));
        Assert.Equal("my own scan", Read(workspace, "A Book.jpg"));
    }

    [Fact]
    public async Task An_edit_anywhere_in_a_long_details_file_makes_it_the_persons()
    {
        using var workspace = Library();
        var book = Book();
        book.Description = new string('a', 60_000);
        await Sort(workspace, Both, book);
        var path = Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.opf");
        var text = File.ReadAllText(path).ToCharArray();
        text[12_000] = 'b';
        File.WriteAllText(path, new string(text));

        await Sort(workspace, Both, book);

        Assert.Equal('b', File.ReadAllText(path)[12_000]);
    }

    [Fact]
    public async Task A_pdf_added_to_a_sorted_book_counts_as_updated_too()
    {
        using var workspace = Library();
        await Sort(workspace, SortOptions.Default, Book());
        workspace.WriteSourceFile("a-book.pdf", "pdf");
        var book = Book();
        book.PDF = "a-book.pdf";

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book], SortOptions.Default);
        var summary = await Sort(workspace, SortOptions.Default, book);

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal("pdf", Read(workspace, "A Book.pdf"));
    }

    [Fact]
    public async Task Trouble_with_one_is_a_warning_and_the_book_is_sorted()
    {
        using var workspace = Library();
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.jpg"));

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [Book()], Both);
        var summary = await Sort(workspace, Both, Book());

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        var problem = Assert.Single(summary.Problems);
        Assert.Equal(SortProblemKind.Warning, problem.Kind);
        Assert.StartsWith("The book is sorted, but its cover could not be written: ", problem.Message);
        Assert.Equal(["An Author/A Book/A Book.m4b", "An Author/A Book/A Book.opf"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task They_never_keep_a_book_in_a_folder_that_holds_another_recording()
    {
        using var workspace = Library();
        await Sort(workspace, Both, Book());

        // The person put another recording in the book's place, so only the cover and details are still on record.
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "A Book.m4b"), "another recording");
        var summary = await Sort(workspace, Both, Book());

        Assert.Equal(0, summary.Counts.Failed);
        Assert.Equal("another recording", Read(workspace, "A Book.m4b"));
        Assert.Equal(
            [
                "An Author/A Book (2)/A Book.jpg", "An Author/A Book (2)/A Book.m4b", "An Author/A Book (2)/A Book.opf",
                "An Author/A Book/A Book.m4b"
            ],
            workspace.DestinationFiles());
        Assert.Contains(summary.Problems, problem => problem.Message.Contains("alone: it holds a recording named like this book"));
    }

    [Fact]
    public async Task Off_the_record_they_come_along_with_the_audio_when_they_are_the_same()
    {
        using var workspace = Library();
        await Sort(workspace, Both, Book(series: "Saga", number: "1"));
        File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));

        var summary = await Sort(workspace, Both with { Layout = FolderLayout.AuthorTitle }, Book(series: "Saga", number: "1"));

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(["An Author", "An Author/A Book"], workspace.DestinationDirectories());
        Assert.Equal(3, workspace.DestinationFiles().Length);
    }

    private static TempWorkspace Library()
    {
        var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        workspace.WriteSourceFile("a-book.jpg", "cover");
        return workspace;
    }

    private static OpenAudible Book(string title = "A Book", string? narrator = "A Narrator", string? series = null, string? number = null)
    {
        var book = TempWorkspace.Book(title, seriesName: series, seriesSequence: number, asin: "B00TEST001");
        book.NarratedBy = narrator;
        return book;
    }

    private static string Read(TempWorkspace workspace, string name) => File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", name));

    private static Task<SortSummary> Sort(TempWorkspace workspace, SortOptions options, OpenAudible book) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [book], options);
}
