using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// The four folder layouts, and changing from one to another. <see cref="NoDataLossPropertyTests"/> covers
/// every combination at random; these name the cases worth being able to read.
/// </summary>
public class FolderLayoutTests
{
    [Theory]
    [InlineData(FolderLayout.BookNumber, "Dune", "1", "Frank Herbert/Dune/Book 1")]
    [InlineData(FolderLayout.BookNumber, "Dune", null, "Frank Herbert/Dune/Dune Messiah")]
    [InlineData(FolderLayout.BookNumber, null, null, "Frank Herbert/Dune Messiah")]
    [InlineData(FolderLayout.BookNumberTitle, "Dune", "1", "Frank Herbert/Dune/Book 1 - Dune Messiah")]
    [InlineData(FolderLayout.BookNumberTitle, "Dune", null, "Frank Herbert/Dune/Dune Messiah")]
    [InlineData(FolderLayout.BookNumberTitle, null, null, "Frank Herbert/Dune Messiah")]
    [InlineData(FolderLayout.SeriesTitle, "Dune", "1", "Frank Herbert/Dune/Dune Messiah")]
    [InlineData(FolderLayout.SeriesTitle, "Dune", null, "Frank Herbert/Dune/Dune Messiah")]
    [InlineData(FolderLayout.SeriesTitle, null, null, "Frank Herbert/Dune Messiah")]
    [InlineData(FolderLayout.AuthorTitle, "Dune", "1", "Frank Herbert/Dune Messiah")]
    [InlineData(FolderLayout.AuthorTitle, "Dune", null, "Frank Herbert/Dune Messiah")]
    [InlineData(FolderLayout.AuthorTitle, null, null, "Frank Herbert/Dune Messiah")]
    public async Task Every_layout_files_a_book_where_it_says(FolderLayout layout, string? series, string? number, string folder)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("messiah.m4b");
        var book = TempWorkspace.Book("Dune Messiah", "Frank Herbert", "messiah", seriesName: series, seriesSequence: number);

        await Sort(workspace, layout, book);

        Assert.Equal([$"{folder}/Dune Messiah.m4b"], workspace.DestinationFiles());
        Assert.Equal(folder, string.Join('/', BookNaming.FolderNames(BookNaming.BuildPlan(book), layout)));
    }

    [Theory]
    [InlineData(null, FolderLayout.BookNumber)]
    [InlineData(" ", FolderLayout.BookNumber)]
    [InlineData("bookNumber", FolderLayout.BookNumber)]
    [InlineData("BOOKNUMBERTITLE", FolderLayout.BookNumberTitle)]
    [InlineData(" seriesTitle ", FolderLayout.SeriesTitle)]
    [InlineData("authorTitle", FolderLayout.AuthorTitle)]
    public void A_layout_parses_its_wire_values(string? value, FolderLayout expected)
    {
        Assert.True(SortOptions.TryParseFolderLayout(value, out var layout));
        Assert.Equal(expected, layout);
    }

    [Theory]
    [InlineData("flat")]
    [InlineData("0")]
    public void An_unrecognised_layout_is_rejected(string value)
    {
        Assert.False(SortOptions.TryParseFolderLayout(value, out _));
    }

    [Fact]
    public void Every_layout_round_trips_through_its_wire_value()
    {
        Assert.All(Enum.GetValues<FolderLayout>(), layout =>
        {
            Assert.True(SortOptions.TryParseFolderLayout(SortOptions.ToWireValue(layout), out var parsed));
            Assert.Equal(layout, parsed);
        });
    }

    [Fact]
    public async Task A_number_and_a_long_title_together_still_fit_a_folder_name()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("long.m4b");
        var book = TempWorkspace.Book(new string('é', 150), filename: "long", seriesName: "Saga", seriesSequence: "1");

        await Sort(workspace, FolderLayout.BookNumberTitle, book);
        var again = await Sort(workspace, FolderLayout.BookNumberTitle, book);

        var folder = Path.GetFileName(workspace.DestinationDirectories().MaxBy(path => path.Length)!);
        Assert.StartsWith("Book 1 - é", folder);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(folder), 190, PathSanitizer.MaxSegmentBytes);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
    }

    [Fact]
    public async Task Books_whose_numbers_differ_only_by_a_dot_keep_their_own_folders()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a");
        workspace.WriteSourceFile("b.m4b", "b");
        var half = TempWorkspace.Book("Interlude", filename: "a", seriesName: "Saga", seriesSequence: "1.5");
        var fifteenth = TempWorkspace.Book("Interlude", filename: "b", seriesName: "Saga", seriesSequence: "15");

        await Sort(workspace, FolderLayout.BookNumberTitle, half);
        await Sort(workspace, FolderLayout.BookNumberTitle, fifteenth, half);

        Assert.Equal(
            ["An Author/Saga/Book 1.5 - Interlude/Interlude.m4b", "An Author/Saga/Book 15 - Interlude/Interlude.m4b"],
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task Changing_the_layout_moves_the_books_with_everything_they_have_and_changing_it_back_restores_them()
    {
        using var workspace = new TempWorkspace();
        var books = Dune(workspace);
        workspace.WriteSourceFile("dune.pdf", "maps");
        await Sort(workspace, FolderLayout.BookNumber, books);
        var original = workspace.DestinationFiles();

        var changed = await Sort(workspace, FolderLayout.SeriesTitle, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, changed.Counts);
        Assert.Empty(changed.Problems);
        Assert.Equal(
            [
                "Frank Herbert/Dune/Dune Messiah/Dune Messiah.m4b",
                "Frank Herbert/Dune/Dune/Dune.m4b",
                "Frank Herbert/Dune/Dune/Dune.pdf",
                "Frank Herbert/The Dosadi Experiment/The Dosadi Experiment.m4b"
            ],
            workspace.DestinationFiles());
        Assert.DoesNotContain("Frank Herbert/Dune/Book 1", workspace.DestinationDirectories());

        var back = await Sort(workspace, FolderLayout.BookNumber, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, back.Counts);
        Assert.Equal(original, workspace.DestinationFiles());
    }

    [Fact]
    public async Task The_first_book_of_a_series_takes_the_folder_of_the_series_named_like_it_once_the_others_have_left()
    {
        using var workspace = new TempWorkspace();
        var books = Dune(workspace);
        await Sort(workspace, FolderLayout.BookNumber, books);

        var summary = await Sort(workspace, FolderLayout.AuthorTitle, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
        Assert.Equal(
            [
                "Frank Herbert/Dune Messiah/Dune Messiah.m4b",
                "Frank Herbert/Dune/Dune.m4b",
                "Frank Herbert/The Dosadi Experiment/The Dosadi Experiment.m4b"
            ],
            workspace.DestinationFiles());
        Assert.DoesNotContain("Frank Herbert/Dune/Book 1", workspace.DestinationDirectories());
    }

    [Fact]
    public async Task A_book_never_lies_in_the_folder_of_a_series_that_still_holds_a_book()
    {
        using var workspace = new TempWorkspace();
        var books = Dune(workspace);
        await Sort(workspace, FolderLayout.BookNumber, books);

        // "Dune Messiah" has left the export, and may be the only copy there is: it stays where it is.
        var summary = await Sort(workspace, FolderLayout.AuthorTitle, books[0], books[2]);

        Assert.Equal(0, summary.Counts.Failed);
        Assert.Equal(
            [
                "Frank Herbert/Dune (2)/Dune.m4b",
                "Frank Herbert/Dune/Book 2/Dune Messiah.m4b",
                "Frank Herbert/The Dosadi Experiment/The Dosadi Experiment.m4b"
            ],
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_waiting_for_a_folder_that_is_not_emptied_stays_where_it_is()
    {
        using var workspace = new TempWorkspace();
        var books = Dune(workspace);
        await Sort(workspace, FolderLayout.BookNumber, books);

        // Something in the way of the other book's new folder, so it cannot leave the series' folder.
        File.WriteAllText(Path.Combine(workspace.Destination, "Frank Herbert", "Dune Messiah"), "a file, not a folder");
        var preview = await new FileSorter().PreviewAsync(
            workspace.Source, workspace.Destination, books, new SortOptions { Layout = FolderLayout.AuthorTitle });
        var summary = await Sort(workspace, FolderLayout.AuthorTitle, books);

        Assert.Equal(SortCounts.Empty with { Failed = 2, UpToDate = 1 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Contains("Frank Herbert/Dune/Book 1/Dune.m4b", workspace.DestinationFiles());
        Assert.Contains("Frank Herbert/Dune/Book 2/Dune Messiah.m4b", workspace.DestinationFiles());
        Assert.Contains(summary.Problems, problem => problem.Book.StartsWith("Dune —") && problem.Message.StartsWith("Left where it is for now"));

        File.Delete(Path.Combine(workspace.Destination, "Frank Herbert", "Dune Messiah"));
        var healed = await Sort(workspace, FolderLayout.AuthorTitle, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, healed.Counts);
        Assert.Contains("Frank Herbert/Dune/Dune.m4b", workspace.DestinationFiles());
    }

    public static TheoryData<FolderLayout, FolderLayout> EveryChange()
    {
        var changes = new TheoryData<FolderLayout, FolderLayout>();
        foreach (var from in Enum.GetValues<FolderLayout>())
        {
            foreach (var to in Enum.GetValues<FolderLayout>().Where(to => to != from))
            {
                changes.Add(from, to);
            }
        }

        return changes;
    }

    [Theory]
    [MemberData(nameof(EveryChange))]
    public async Task A_library_whose_record_is_gone_is_moved_to_another_layout_and_not_copied_again(FolderLayout from, FolderLayout to)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "one");
        workspace.WriteSourceFile("two.m4b", "two");
        OpenAudible[] books =
        [
            TempWorkspace.Book("Leviathan Wakes", filename: "one", seriesName: "The Expanse", seriesSequence: "1"),
            TempWorkspace.Book("The Vital Abyss", filename: "two", seriesName: "The Expanse")
        ];
        await Sort(workspace, from, books);
        File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));

        var summary = await Sort(workspace, to, books);

        Assert.Equal(0, summary.Counts.New);
        Assert.Empty(summary.Problems);
        Assert.Equal(
            books.Select(book => string.Join('/', [.. BookNaming.FolderNames(BookNaming.BuildPlan(book), to), $"{book.Title}.m4b"])).Order(StringComparer.Ordinal),
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_file_in_another_layouts_folder_that_is_not_the_books_download_is_left_there_and_named()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "the download");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "One.m4b"), "something else");

        var summary = await Sort(workspace, FolderLayout.AuthorTitle, TempWorkspace.Book("One", filename: "one", seriesName: "Saga", seriesSequence: "1"));

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal(["An Author/One/One.m4b", "An Author/Saga/Book 1/One.m4b"], workspace.DestinationFiles());
        Assert.Contains(Path.Combine("An Author", "Saga", "Book 1", "One.m4b"), Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task A_book_moved_by_a_sort_whose_record_was_never_saved_is_found_in_yet_another_layout()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "one");
        workspace.WriteSourceFile("one.pdf", "pdf");
        var book = TempWorkspace.Book("One", filename: "one", seriesName: "Saga", seriesSequence: "1");
        await Sort(workspace, FolderLayout.BookNumber, book);

        // The app was killed after the audio had moved and before the PDF had: the record still says "Book 1".
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Saga", "One"));
        File.Move(
            Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1", "One.m4b"),
            Path.Combine(workspace.Destination, "An Author", "Saga", "One", "One.m4b"));

        var summary = await Sort(workspace, FolderLayout.AuthorTitle, book);

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(["An Author/One/One.m4b", "An Author/One/One.pdf"], workspace.DestinationFiles());
        Assert.Equal(["An Author", "An Author/One"], workspace.DestinationDirectories());
    }

    private static OpenAudible[] Dune(TempWorkspace workspace)
    {
        workspace.WriteSourceFile("dune.m4b", "dune");
        workspace.WriteSourceFile("messiah.m4b", "messiah");
        workspace.WriteSourceFile("dosadi.m4b", "dosadi");
        return
        [
            TempWorkspace.Book("Dune", "Frank Herbert", "dune", seriesName: "Dune", seriesSequence: "1"),
            TempWorkspace.Book("Dune Messiah", "Frank Herbert", "messiah", seriesName: "Dune", seriesSequence: "2"),
            TempWorkspace.Book("The Dosadi Experiment", "Frank Herbert", "dosadi")
        ];
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace, FolderLayout layout, params OpenAudible[] books)
    {
        return new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, new SortOptions { Layout = layout });
    }
}
