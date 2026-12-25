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

    /// <summary>The person's stays in the one folder, so the organizer's own has to stay in the other: the book then goes back to that.</summary>
    [Fact]
    public async Task Changing_the_layout_back_and_forth_copies_no_pdf_again_beside_one_a_person_changed()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        workspace.WriteSourceFile("a-book.pdf", "pdf");
        var book = TempWorkspace.Book("Title", seriesName: "Saga", seriesSequence: "1", pdf: "a-book.pdf", asin: "one");
        await Sort(FolderLayout.BookNumber);
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Title.pdf", "pdf with notes");

        await Sort(FolderLayout.BookNumberTitle);
        for (var round = 0; round < 3; round++)
        {
            Assert.Equal(SortCounts.Empty with { Moved = 1 }, (await Sort(FolderLayout.BookNumber)).Counts);
            Assert.Equal(
                ["An Author/Saga/Book 1 - Title/Title.pdf", "An Author/Saga/Book 1/Title.m4b", "An Author/Saga/Book 1/Title.pdf"], workspace.DestinationFiles());

            Assert.Equal(SortCounts.Empty with { Moved = 1 }, (await Sort(FolderLayout.BookNumberTitle)).Counts);
            Assert.Equal(
                ["An Author/Saga/Book 1 - Title/Title.m4b", "An Author/Saga/Book 1 - Title/Title.pdf", "An Author/Saga/Book 1/Title.pdf"], workspace.DestinationFiles());
            Assert.Equal(["Title.m4b", "Title.pdf"], Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Value.Files.Order());
        }

        Assert.Equal("pdf with notes", File.ReadAllText(Path.Combine(workspace.Destination, "An Author/Saga/Book 1/Title.pdf")));

        Task<SortSummary> Sort(FolderLayout layout) =>
            new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [book], new SortOptions { Layout = layout });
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
    public async Task What_macOS_leaves_in_the_folders_of_a_series_keeps_no_book_out_of_it()
    {
        using var workspace = new TempWorkspace();
        var books = Dune(workspace);
        await Sort(workspace, FolderLayout.BookNumber, books);
        workspace.WriteDestinationFile(Path.Combine("Frank Herbert", "Dune", "Book 2", "._Dune Messiah.m4b"), "companion");

        var summary = await Sort(workspace, FolderLayout.AuthorTitle, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, summary.Counts);
        Assert.Contains("Frank Herbert/Dune/Dune.m4b", workspace.DestinationFiles());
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

    [Theory]
    [InlineData(FolderLayout.SeriesTitle, "An Author/Slime/")]
    [InlineData(FolderLayout.AuthorTitle, "An Author/")]
    public async Task A_half_volume_is_not_filed_as_a_second_copy_of_another(FolderLayout layout, string parent)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("15.m4b", "volume 15");
        workspace.WriteSourceFile("1.5.m4b", "volume 1.5");
        var books = new[]
        {
            TempWorkspace.Book("Vol. 15", filename: "15", seriesName: "Slime", seriesSequence: "15", asin: "15"),
            TempWorkspace.Book("Vol. 1.5", filename: "1.5", seriesName: "Slime", seriesSequence: "1.5", asin: "1-5")
        };

        // As an earlier version filed the second.
        var (was, wanted) = ($"{parent}Vol. 15 (2)", $"{parent}Vol. 1.5");
        workspace.WriteDestinationFile($"{was}/Vol. 1.5.m4b", "volume 1.5");
        var record = LibraryManifest.Load(workspace.Destination);
        record.Set("1-5", new ManifestEntry(Path.Combine(workspace.Destination, was), ["Vol. 1.5.m4b"], "Vol. 1.5"));
        record.Save();

        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 1 }, (await Sort(workspace, layout, books)).Counts);
        Assert.Equal([$"{wanted}/Vol. 1.5.m4b", $"{parent}Vol. 15/Vol. 15.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, (await Sort(workspace, layout, books)).Counts);
    }

    [Theory]
    [InlineData(FolderLayout.BookNumber, true, "An Author/Star Wars/Book 1/Star Wars.m4b", "An Author/Star Wars/Book 2/Star Wars.m4b")]
    [InlineData(FolderLayout.SeriesTitle, true, "An Author/Star Wars/Star Wars Thrawn/Star Wars Thrawn.m4b", "An Author/Star Wars/Star Wars Treason/Star Wars Treason.m4b")]
    [InlineData(FolderLayout.AuthorTitle, true, "An Author/Star Wars Thrawn/Star Wars Thrawn.m4b", "An Author/Star Wars Treason/Star Wars Treason.m4b")]
    [InlineData(FolderLayout.BookNumber, false, "An Author/Star Wars Thrawn/Star Wars Thrawn.m4b", "An Author/Star Wars Treason/Star Wars Treason.m4b")]
    public async Task Books_that_share_a_short_title_go_by_their_full_ones(FolderLayout layout, bool isSeries, string thrawnFile, string treasonFile)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("thrawn.m4b", "thrawn");
        workspace.WriteSourceFile("treason.m4b", "treason");
        OpenAudible Book(string name, string number) => TempWorkspace.Book(
            $"Star Wars: {name}", filename: name.ToLowerInvariant(), shortTitle: "Star Wars",
            seriesName: isSeries ? "Star Wars" : null, seriesSequence: isSeries ? number : null, asin: name);
        var (thrawn, treason) = (Book("Thrawn", "1"), Book("Treason", "2"));

        // Alone it keeps its short title; the second book bought, it is renamed once and never again.
        await Sort(workspace, layout, thrawn);
        var summary = await Sort(workspace, layout, thrawn, treason);
        Assert.Equal([thrawnFile, treasonFile], workspace.DestinationFiles());
        Assert.Equal(0, summary.ProblemCount);

        // Whichever comes first, and whether or not its download is still there.
        File.Delete(Path.Combine(workspace.Source, "treason.m4b"));
        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, (await Sort(workspace, layout, treason, thrawn)).Counts);
        Assert.Equal([thrawnFile, treasonFile], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Changing_the_layout_finds_books_named_by_their_other_title_without_the_record()
    {
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(1, 3).Select(number =>
        {
            workspace.WriteSourceFile($"{number}.m4b", $"book-{number}");
            return TempWorkspace.Book(
                $"Star Wars: Part {number}", filename: $"{number}", shortTitle: "Star Wars", seriesName: "Thrawn", seriesSequence: $"{number}", asin: $"{number}");
        }).ToArray();
        await Sort(workspace, FolderLayout.BookNumber, books);
        var original = workspace.DestinationFiles();

        foreach (var layout in new[] { FolderLayout.SeriesTitle, FolderLayout.AuthorTitle, FolderLayout.BookNumber })
        {
            File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));
            var summary = await Sort(workspace, layout, books);
            Assert.Equal(SortCounts.Empty with { Moved = 3 }, summary.Counts);
            Assert.Equal(0, summary.ProblemCount);
        }

        Assert.Equal(original, workspace.DestinationFiles());
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace, FolderLayout layout, params OpenAudible[] books)
    {
        return new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, new SortOptions { Layout = layout });
    }

    /// <summary>The series is gone, so its folder is empty once the book has left it: no "(2)" is needed on the way.</summary>
    [Theory]
    [InlineData(FolderLayout.BookNumber, false)]
    [InlineData(FolderLayout.BookNumber, true)]
    [InlineData(FolderLayout.BookNumberTitle, false)]
    [InlineData(FolderLayout.BookNumberTitle, true)]
    [InlineData(FolderLayout.SeriesTitle, false)]
    [InlineData(FolderLayout.SeriesTitle, true)]
    public async Task A_book_that_leaves_the_series_named_like_it_takes_its_folder_when_no_book_is_left_in_it(FolderLayout layout, bool withAnother)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("dune.m4b", "dune");
        workspace.WriteSourceFile("messiah.m4b", "messiah");
        var options = new SortOptions { Layout = layout };
        await Sort("Dune", "Dune");

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, Books(null, "Dune Chronicles"), options);
        var summary = await Sort(null, "Dune Chronicles");

        Assert.Equal(SortCounts.Empty with { Moved = withAnother ? 2 : 1 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Empty(summary.Problems);
        var numbered = layout switch { FolderLayout.BookNumber => "Book 2", FolderLayout.BookNumberTitle => "Book 2 - Messiah", _ => "Messiah" };
        string[] another = withAnother ? [$"An Author/Dune Chronicles/{numbered}/Messiah.m4b"] : [];
        Assert.Equal([.. another, "An Author/Dune/Dune.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = withAnother ? 2 : 1 }, (await Sort(null, "Dune Chronicles")).Counts);

        Task<SortSummary> Sort(string? series, string other) =>
            new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, Books(series, other), options);

        OpenAudible[] Books(string? series, string other)
        {
            var dune = TempWorkspace.Book("Dune", seriesName: series, seriesSequence: series is null ? null : "1", filename: "dune", asin: "one");
            return withAnother ? [dune, TempWorkspace.Book("Messiah", seriesName: other, seriesSequence: "2", filename: "messiah", asin: "two")] : [dune];
        }
    }

    [Fact]
    public async Task A_book_that_leaves_the_series_named_like_it_gets_a_number_while_another_book_or_file_is_left_in_it()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("dune.m4b", "dune");
        workspace.WriteSourceFile("messiah.m4b", "messiah");
        await Sort(true, true);

        await Sort(false, true);
        Assert.Equal(["An Author/Dune (2)/Dune.m4b", "An Author/Dune/Book 2/Messiah.m4b"], workspace.DestinationFiles());

        // Back again, and then with the other one gone from the export: its folder stays.
        await Sort(true, true);
        await Sort(false, false);
        Assert.Equal(["An Author/Dune (2)/Dune.m4b", "An Author/Dune/Book 2/Messiah.m4b"], workspace.DestinationFiles());

        Task Sort(bool inSeries, bool withAnother)
        {
            var dune = TempWorkspace.Book("Dune", seriesName: inSeries ? "Dune" : null, seriesSequence: inSeries ? "1" : null, filename: "dune", asin: "one");
            var messiah = TempWorkspace.Book("Messiah", seriesName: "Dune", seriesSequence: "2", filename: "messiah", asin: "two");
            return new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, withAnother ? [dune, messiah] : [dune], SortOptions.Default);
        }
    }
}
