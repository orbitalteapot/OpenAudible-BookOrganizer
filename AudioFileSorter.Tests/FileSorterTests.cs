using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

public class FileSorterTests
{
    [Fact]
    public async Task Sort_copies_a_book_into_the_author_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio-bytes");

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(["An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("audio-bytes", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.m4b")));
    }

    [Fact]
    public async Task Sort_copies_a_series_book_into_the_documented_folder_structure()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("sorcerers-stone.m4b");

        await Sort(workspace, TempWorkspace.Book(
            author: "J.K. Rowling",
            title: "Harry Potter and the Sorcerer's Stone",
            filename: "sorcerers-stone",
            seriesName: "Wizarding World",
            seriesSequence: "1"));

        Assert.Equal(
            ["J.K. Rowling/Wizarding World/Book 1/Harry Potter and the Sorcerer's Stone.m4b"],
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_copies_the_companion_pdf_next_to_the_audio_file()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        workspace.WriteSourceFile("a-book.pdf", "pdf-bytes");

        await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(["An Author/A Book/A Book.m4b", "An Author/A Book/A Book.pdf"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_leaves_the_parsed_library_untouched()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var book = TempWorkspace.Book(author: "Jane Doe, John Roe - editor", title: "A Book: Subtitle", shortTitle: "A Book");

        await Sort(workspace, book);

        Assert.Equal("Jane Doe, John Roe - editor", book.Author);
        Assert.Equal("A Book: Subtitle", book.Title);
    }

    [Fact]
    public async Task Sort_is_idempotent_and_copies_nothing_on_a_second_run()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", new string('x', 20_000));

        var first = await Sort(workspace, TempWorkspace.Book());
        var second = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { New = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
        Assert.Single(workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_second_sort_changes_nothing_and_the_manifest_records_every_book()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        workspace.WriteSourceFile("standalone.pdf", "pdf");
        workspace.WriteSourceFile("numbered.m4b", "numbered");
        workspace.WriteSourceFile("unnumbered.m4b", "unnumbered");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Standalone", filename: "standalone", pdf: "standalone.pdf", asin: "B01"),
            TempWorkspace.Book(title: "Numbered", filename: "numbered", seriesName: "Saga", seriesSequence: "1", asin: "B02"),
            TempWorkspace.Book(title: "Unnumbered", filename: "unnumbered", seriesName: "Saga")
        ];

        await Sort(workspace, books);
        var files = workspace.DestinationFiles();
        var second = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { UpToDate = 3 }, second.Counts);
        Assert.Empty(second.Problems);
        Assert.Equal(files, workspace.DestinationFiles());

        var manifest = LibraryManifest.Load(workspace.Destination);
        Assert.Equal(["b01", "b02", "file:unnumbered.m4b"], manifest.Books.Keys.Order(StringComparer.Ordinal));
        var standalone = manifest.Get("b01")!;
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Standalone"), standalone.Folder);
        Assert.Equal(["Standalone.m4b", "Standalone.pdf"], standalone.Files);
        Assert.Equal("Standalone — An Author", standalone.Title);
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1"), manifest.Get("b02")!.Folder);
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Saga", "Unnumbered"), manifest.Get("file:unnumbered.m4b")!.Folder);
    }

    [Fact]
    public async Task Sort_replaces_its_own_copy_when_the_download_changed()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "old-audio!");
        await Sort(workspace, TempWorkspace.Book());
        workspace.WriteSourceFile("a-book.m4b", "new-audio");

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Equal("new-audio", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.m4b")));
    }

    [Fact]
    public async Task Sort_never_overwrites_a_different_file_that_is_not_on_record_as_the_books()
    {
        // Even in the book's own folder: a PDF someone put there before the export listed one is not
        // provably the book's, so the book's new PDF does not go over it.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book());
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "A Book.pdf"), "someone-elses-notes");
        workspace.WriteSourceFile("a-book.pdf", "the-books-pdf");

        var summary = await Sort(workspace, TempWorkspace.Book(pdf: "a-book.pdf"));

        Assert.Equal("someone-elses-notes", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.pdf")));
        Assert.Contains("delete it and sort again", Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task Sort_takes_over_an_identical_file_that_is_not_on_record_yet()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "A Book.m4b"), "audio");

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        Assert.NotNull(LibraryManifest.Load(workspace.Destination).Get("file:a-book.m4b"));
    }

    [Fact]
    public async Task Sort_does_not_create_folders_for_books_with_no_files()
    {
        using var workspace = new TempWorkspace();

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Empty(workspace.DestinationDirectories());
        Assert.Equal(SortCounts.Empty with { NotFound = 1 }, summary.Counts);
        Assert.Equal(1, summary.ProblemCount);
    }

    [Fact]
    public async Task Sort_names_the_book_and_the_problem_in_plain_language()
    {
        using var workspace = new TempWorkspace();

        var summary = await Sort(workspace, TempWorkspace.Book(title: "We Are Legion (We Are Bob)", author: "Dennis E. Taylor"));

        Assert.Equal(
            new SortProblem(
                SortProblemKind.NotFound,
                "We Are Legion (We Are Bob) — Dennis E. Taylor",
                "No audio file for this book in the source folder"),
            Assert.Single(summary.Problems));
    }

    [Fact]
    public async Task Sort_counts_a_book_with_no_source_file_as_missing_not_as_up_to_date()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("present.m4b");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Present Book", filename: "present"),
            TempWorkspace.Book(title: "Absent Book", filename: "absent"));

        // The distinction is the whole point: reporting a book that was never downloaded as
        // "already up to date" tells someone their library is organised when it is not.
        Assert.Equal(SortCounts.Empty with { New = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_separates_missing_books_from_books_that_are_genuinely_up_to_date()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("present.m4b");

        var books = new[]
        {
            TempWorkspace.Book(title: "Present Book", filename: "present"),
            TempWorkspace.Book(title: "Absent Book", filename: "absent")
        };

        await Sort(workspace, books);
        var second = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, second.Counts);
    }

    [Fact]
    public async Task Progress_reports_missing_books_while_the_run_is_going()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("present.m4b");

        var reports = new List<SortProgressInfo>();
        var progress = new Progress<SortProgressInfo>(report => { lock (reports) { reports.Add(report); } });

        await Sort(
            workspace,
            progress,
            TempWorkspace.Book(title: "Present Book", filename: "present"),
            TempWorkspace.Book(title: "Absent Book", filename: "absent"));

        await WaitForAsync(() => { lock (reports) { return reports.Any(r => r.CurrentBook == 2); } });

        SortProgressInfo final;
        lock (reports)
        {
            final = reports.Single(r => r.CurrentBook == 2);
        }

        Assert.Equal(1, final.Counts.NotFound);
        Assert.Equal(0, final.Counts.UpToDate);
    }

    [Fact]
    public async Task Sort_keeps_the_only_copy_of_a_missing_book_that_shares_a_title_with_another()
    {
        // As main left two books called "Collected Works"; the first has since gone from the source.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("second.m4b", "second-book");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works.m4b"), "first-book");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works (2).m4b"), "second-book");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Collected Works", filename: "first"),
            TempWorkspace.Book(title: "Collected Works", filename: "second"));

        Assert.Equal(
            ["An Author/Collected Works.m4b", "An Author/Collected Works/Collected Works.m4b"],
            workspace.DestinationFiles());
        Assert.Equal("first-book", ReadDestination(workspace, "An Author", "Collected Works.m4b"));
        Assert.Equal("second-book", ReadDestination(workspace, "An Author", "Collected Works", "Collected Works.m4b"));
        Assert.Equal(SortCounts.Empty with { Moved = 1, NotFound = 1 }, summary.Counts);
        Assert.Single(summary.Problems, problem => problem.Kind == SortProblemKind.Warning);
    }

    [Fact]
    public async Task Sort_moves_a_loose_book_whose_same_titled_twin_was_never_downloaded()
    {
        // main gave the plain name to the only "Collected Works" it had a file for.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("second.m4b", "second-book");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works.m4b"), "second-book");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Collected Works", filename: "first"),
            TempWorkspace.Book(title: "Collected Works", filename: "second"));

        Assert.Equal(["An Author/Collected Works/Collected Works.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Moved = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_reports_a_book_whose_audio_is_missing_even_when_its_pdf_is_there()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.pdf", "pdf");

        var summary = await Sort(workspace, TempWorkspace.Book(pdf: "a-book.pdf"));

        // Copying the PDF alone would call the book sorted and give library tools a folder with nothing to play.
        Assert.Empty(workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { NotFound = 1 }, summary.Counts);
        Assert.Equal(SortProblemKind.NotFound, Assert.Single(summary.Problems).Kind);
    }

    [Fact]
    public async Task Sort_moves_a_book_that_joined_a_series_and_removes_the_folder_it_left()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        workspace.WriteSourceFile("a-book.pdf", "pdf");
        await Sort(workspace, TempWorkspace.Book(pdf: "a-book.pdf"));

        var summary = await Sort(workspace, TempWorkspace.Book(pdf: "a-book.pdf", seriesName: "The Series", seriesSequence: "1"));

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(["An Author/The Series/Book 1/A Book.m4b", "An Author/The Series/Book 1/A Book.pdf"], workspace.DestinationFiles());
        Assert.False(Directory.Exists(Path.Combine(workspace.Destination, "An Author", "A Book")));
    }

    [Fact]
    public async Task Sort_moves_a_series_book_that_gained_a_number()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book(seriesName: "The Series"));

        var summary = await Sort(workspace, TempWorkspace.Book(seriesName: "The Series", seriesSequence: "2"));

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(["An Author/The Series/Book 2/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_moves_and_renames_a_book_whose_title_changed()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book(title: "Old Name", asin: "B01"));

        var summary = await Sort(workspace, TempWorkspace.Book(title: "New Name", asin: "B01"));
        var again = await Sort(workspace, TempWorkspace.Book(title: "New Name", asin: "B01"));

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
        Assert.Equal(["An Author/New Name/New Name.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_re_release_with_a_new_title_replaces_the_one_copy_and_counts_as_updated()
    {
        // As the guide "How it works" says: the copy on record moves, is renamed, then replaced.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "first-edition");
        await Sort(workspace, TempWorkspace.Book(title: "The Martian", asin: "B004"));
        workspace.WriteSourceFile("a-book.m4b", "classroom-edition!");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "The Martian (Classroom Edition)", asin: "B004"));

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Equal(["An Author/The Martian (Classroom Edition)/The Martian (Classroom Edition).m4b"], workspace.DestinationFiles());
        Assert.Equal("classroom-edition!", ReadDestination(workspace, "An Author", "The Martian (Classroom Edition)", "The Martian (Classroom Edition).m4b"));
        Assert.False(Directory.Exists(Path.Combine(workspace.Destination, "An Author", "The Martian")));
    }

    [Fact]
    public async Task Sort_keeps_a_book_where_it_is_when_its_author_is_spelled_differently()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book(author: "J.K. Rowling"));

        var summary = await Sort(workspace, TempWorkspace.Book(author: "JK Rowling"));

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        Assert.Equal(["J.K. Rowling/A Book/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_moves_out_of_its_recorded_folder_once_book_folders_are_in_it()
    {
        // As a sort cancelled after filing a series "Saga" inside the standalone "Saga"'s folder, before that book moved
        // out, leaves it, when the series has left the export since. Staying would leave its audio loose beside a book folder.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("saga.m4b", "saga");
        var saga = TempWorkspace.Book(title: "Saga", filename: "saga", asin: "S1");
        await Sort(workspace, saga);
        var foo = workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Foo", "Foo.m4b"), "foo");
        var manifest = LibraryManifest.Load(workspace.Destination);
        Assert.True(manifest.Set("foo", new ManifestEntry(Path.GetDirectoryName(foo)!, ["Foo.m4b"], "Foo")));
        manifest.Save();

        var summary = await Sort(workspace, saga);

        Assert.Equal(["An Author/Saga (2)/Saga.m4b", "An Author/Saga/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
    }

    [Theory]
    [InlineData("Extras/interview.mp3")]
    [InlineData("Extras/Extras.mp3")]
    public async Task A_book_stays_in_its_folder_when_a_person_puts_a_folder_of_audio_in_it(string added)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("alpha.m4b", "alpha");
        workspace.WriteSourceFile("alpha.pdf", "pdf");
        var alpha = TempWorkspace.Book(title: "Alpha", filename: "alpha", asin: "A1");
        await Sort(workspace, alpha);
        workspace.WriteDestinationFile($"An Author/Alpha/{added}", "interview");

        var summary = await Sort(workspace, alpha);
        workspace.WriteSourceFile("alpha.m4b", "alpha, downloaded again");
        var updated = await Sort(workspace, alpha);

        Assert.Equal(["An Author/Alpha/Alpha.m4b", "An Author/Alpha/Alpha.pdf", $"An Author/Alpha/{added}"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, updated.Counts);
        Assert.Empty(summary.Problems.Concat(updated.Problems));
    }

    [Theory]
    [InlineData(null, "Extras/interview.mp3")]
    [InlineData("damaged", "Extras/interview.mp3")]
    [InlineData(null, "CD1/t1.mp3")]
    public async Task A_book_stays_with_a_persons_folder_of_audio_without_a_record_too(string? record, string added)
    {
        // As version 3.1.2 left it, or once the record was deleted or damaged.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Alpha", "Alpha.m4b"), "alpha");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "Foo.m4b"), "one");
        foreach (var folder in new[] { "Alpha", "Saga/Book 1" })
        {
            workspace.WriteDestinationFile($"An Author/{folder}/{added}", "own audio");
        }

        if (record is not null)
        {
            workspace.WriteDestinationFile(LibraryManifest.FileName, record);
        }

        var before = workspace.DestinationFiles().Where(file => !file.StartsWith('.'));
        workspace.WriteSourceFile("alpha.m4b", "alpha");
        var books = new[] { TempWorkspace.Book(title: "Alpha", filename: "alpha", asin: "A1"), SagaBook(workspace, "one", "1") };

        for (var sort = 0; sort < 2; sort++)
        {
            Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, (await Sort(workspace, books)).Counts);
            Assert.Equal(before, workspace.DestinationFiles().Where(file => !file.StartsWith('.')));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_folder_with_another_copy_and_a_persons_audio_is_told_of_once(bool isOnRecord)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("alpha.m4b", "alpha");
        workspace.WriteSourceFile("alpha.pdf", "pdf");
        var alpha = TempWorkspace.Book(title: "Alpha", filename: "alpha", pdf: "alpha.pdf", asin: "A1");
        if (isOnRecord)
        {
            await Sort(workspace, alpha);
        }

        workspace.WriteDestinationFile(Path.Combine("An Author", "Alpha", "Alpha.m4b"), "an older or a changed copy");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Alpha", "Extras", "interview.mp3"), "interview");

        var summary = await Sort(workspace, alpha);
        var second = await Sort(workspace, alpha);

        Assert.Equal(
            ["An Author/Alpha (2)/Alpha.m4b", "An Author/Alpha (2)/Alpha.pdf", "An Author/Alpha/Alpha.m4b", "An Author/Alpha/Extras/interview.mp3"],
            workspace.DestinationFiles());
        Assert.Equal(
            $"Left \"{Path.Combine("An Author", "Alpha")}\" alone: it holds a recording named like this book that differs from the download, " +
            "so the book was given a folder of its own. If the recording is an old copy of this book, delete it.",
            Assert.Single(summary.Problems).Message);
        Assert.Equal(summary.Problems, second.Problems);
    }

    [Theory]
    [InlineData("The Witcher")]
    [InlineData("Witcher Saga")]
    public async Task A_series_named_like_a_book_does_not_take_its_folder_for_a_persons_audio_in_it(string series)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("witcher.m4b", "witcher");
        var witcher = TempWorkspace.Book(title: "Witcher", filename: "witcher", asin: "W1");
        await Sort(workspace, witcher);
        workspace.WriteDestinationFile(Path.Combine("An Author", "Witcher", "Extras", "interview.mp3"), "interview");
        workspace.WriteSourceFile("blood.m4b", "blood");
        var blood = TempWorkspace.Book(title: "Blood", filename: "blood", asin: "W2", seriesName: series, seriesSequence: "1");

        var summary = await Sort(workspace, witcher, blood);

        // Nor when the series is called otherwise later, and has a folder already.
        blood.SeriesName = series == "The Witcher" ? "Witcher Saga" : "The Witcher";
        var renamed = await Sort(workspace, witcher, blood);

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, renamed.Counts);
        Assert.Equal(
            new[] { $"An Author/{series}/Book 1/Blood.m4b", "An Author/Witcher/Extras/interview.mp3", "An Author/Witcher/Witcher.m4b" }.Order(StringComparer.Ordinal),
            workspace.DestinationFiles());
    }

    // ----- Files beside the book's own that are named like them ----------------------------------

    [Theory]
    [InlineData("._Dune.m4b", "._Dune.pdf")] // As macOS writes them on a disk of exFAT.
    [InlineData("DUNE.m4b", "DUNE.pdf")]
    [InlineData("(Dune).m4b", "(Dune).pdf")]
    public async Task A_file_beside_the_books_own_under_a_name_that_means_the_same_is_never_taken_for_it(string audio, string pdf)
    {
        using var workspace = new TempWorkspace();
        if (audio == "DUNE.m4b" && PathSanitizer.PathComparison == StringComparison.OrdinalIgnoreCase)
        {
            return;
        }

        workspace.WriteSourceFile("dune.m4b", "dune");
        workspace.WriteSourceFile("dune.pdf", "pdf");
        var dune = TempWorkspace.Book(title: "Dune", filename: "dune", asin: "D1");
        await Sort(workspace, dune);
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune", audio), "own audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune", pdf), "own pdf");

        var unchanged = await Sort(workspace, dune);
        workspace.WriteSourceFile("dune.m4b", "dune, downloaded again");
        workspace.WriteSourceFile("dune.pdf", "pdf, downloaded again");
        var updated = await Sort(workspace, dune);

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, unchanged.Counts);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, updated.Counts);
        Assert.Empty(unchanged.Problems.Concat(updated.Problems));
        Assert.Equal("dune, downloaded again", ReadDestination(workspace, "An Author", "Dune", "Dune.m4b"));
        Assert.Equal("pdf, downloaded again", ReadDestination(workspace, "An Author", "Dune", "Dune.pdf"));
        Assert.Equal("own audio", ReadDestination(workspace, "An Author", "Dune", audio));
        Assert.Equal("own pdf", ReadDestination(workspace, "An Author", "Dune", pdf));
    }

    [Fact]
    public async Task What_macOS_leaves_in_a_folder_is_no_book()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("dune.m4b", "dune");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune", "._Old.m4b"), "companion");
        workspace.WriteDestinationFile(Path.Combine("An Author", "._Dune.m4b"), "companion");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Dune", filename: "dune"));

        Assert.Equal("dune", ReadDestination(workspace, "An Author", "Dune", "Dune.m4b"));
        Assert.Empty(summary.Problems);
    }

    // ----- Books that get the number or name of another ------------------------------------------

    [Fact]
    public async Task A_prequel_put_before_a_series_leaves_every_book_in_the_folder_of_its_number()
    {
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(1, 4).Select(number => SagaBook(workspace, $"b{number}", $"{number}")).ToList();
        await Sort(workspace, [.. books]);
        books = books.Select((book, index) => SagaBook(workspace, book.Filename!, $"{index + 2}")).Append(SagaBook(workspace, "prequel", "1")).ToList();

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books);
        var summary = await Sort(workspace, [.. books]);
        var again = await Sort(workspace, [.. books]);

        // One title for all, so a book is moved to the very name another has just left.
        Assert.Equal(Enumerable.Range(1, 5).Select(number => $"An Author/Saga/Book {number}/Foo.m4b"), workspace.DestinationFiles());
        Assert.Equal(
            ["prequel", "b1", "b2", "b3", "b4"],
            Enumerable.Range(1, 5).Select(number => ReadDestination(workspace, "An Author", "Saga", $"Book {number}", "Foo.m4b")));
        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 4 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal(
            ["An Author/Saga/Book 2", "An Author/Saga/Book 3", "An Author/Saga/Book 4", "An Author/Saga/Book 5", "An Author/Saga/Book 1"],
            preview.Items.Select(item => item.To));
        Assert.Empty(summary.Problems.Concat(preview.Problems));
        Assert.Equal(SortCounts.Empty with { UpToDate = 5 }, again.Counts);
        Assert.Equal(5, LibraryManifest.Load(workspace.Destination).Books.Count);
    }

    [Fact]
    public async Task Books_that_swap_numbers_are_in_the_folders_of_their_numbers_after_the_next_sort()
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"), SagaBook(workspace, "two", "2"));
        var swapped = new[] { SagaBook(workspace, "one", "2"), SagaBook(workspace, "two", "1") };

        var first = await Sort(workspace, swapped);
        var second = await Sort(workspace, swapped);
        var third = await Sort(workspace, swapped);

        Assert.Equal(SortCounts.Empty with { Moved = 2 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { Moved = 1, UpToDate = 1 }, second.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, third.Counts);
        Assert.Empty(first.Problems.Concat(second.Problems));
        Assert.Equal(["An Author/Saga/Book 1/Foo.m4b", "An Author/Saga/Book 2/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("two", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.m4b"));
    }

    [Theory]
    [InlineData(".DS_Store")]
    [InlineData("Thumbs.db")]
    [InlineData("Desktop.ini")]
    [InlineData("@eaDir/Foo.m4b/SYNOINDEX_MEDIA_INFO")]
    [InlineData("@eaDir/Foo.m4b@SynoEAStream")]
    [InlineData(".@__thumb/Foo.m4b")]
    [InlineData(".AppleDouble/Foo.m4b")]
    public async Task What_a_system_keeps_in_the_folders_does_not_keep_books_from_those_of_their_numbers(string kept)
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"), SagaBook(workspace, "two", "2"), SagaBook(workspace, "other", "2"));
        var folders = new[] { "Book 1", "Book 2", "Book 2 (2)" };
        foreach (var folder in folders)
        {
            workspace.WriteDestinationFile($"An Author/Saga/{folder}/{kept}", folder);
        }

        // Each moves up by a prequel, but for the last, which leaves its "(2)".
        var prequel = await Sort(
            workspace, SagaBook(workspace, "one", "2"), SagaBook(workspace, "two", "3"), SagaBook(workspace, "other", "4"), SagaBook(workspace, "prequel", "1"));
        Assert.Equal(["prequel", "one", "two", "other"], InFolders("Book 1", "Book 2", "Book 3", "Book 4"));

        var swapped = new[] { SagaBook(workspace, "one", "1"), SagaBook(workspace, "two", "3"), SagaBook(workspace, "other", "4"), SagaBook(workspace, "prequel", "2") };
        var swap = await Sort(workspace, swapped);
        await Sort(workspace, swapped);
        Assert.Equal(["one", "prequel", "two", "other"], InFolders("Book 1", "Book 2", "Book 3", "Book 4"));

        Assert.Empty(prequel.Problems.Concat(swap.Problems));
        Assert.All(folders, folder => Assert.Equal(folder, ReadDestination(workspace, ["An Author", "Saga", folder, .. kept.Split('/')])));

        IEnumerable<string> InFolders(params string[] names) => names.Select(name => ReadDestination(workspace, "An Author", "Saga", name, "Foo.m4b"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_of_the_books_that_share_a_number_gets_the_folder_without_a_2_after_a_prequel(bool isListedInReverse)
    {
        using var workspace = new TempWorkspace();
        await SortAsListed(("one", "1"), ("two", "2"), ("also two", "2"), ("three", "3"));
        (string, string)[] books = [("prequel", "1"), ("one", "2"), ("two", "3"), ("also two", "3"), ("three", "4")];

        var summary = await SortAsListed(books);
        var again = await SortAsListed(books);

        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 4 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 5 }, again.Counts);
        Assert.Empty(summary.Problems);
        Assert.Equal(new[] { "Book 1", "Book 2", "Book 3", "Book 3 (2)", "Book 4" }.Order(), FoldersOf(workspace));

        // The one that had the plain folder of the old number has that of the new one.
        Assert.Equal(isListedInReverse ? "also two" : "two", ReadDestination(workspace, "An Author", "Saga", "Book 3", "Foo.m4b"));

        Task<SortSummary> SortAsListed(params (string Name, string Number)[] listed)
        {
            var rows = listed.Select(book => SagaBook(workspace, book.Name, book.Number));
            return Sort(workspace, [.. isListedInReverse ? rows.Reverse() : rows]);
        }
    }

    [Fact]
    public async Task Of_books_that_share_a_name_one_gets_the_folder_that_the_first_leaves()
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"), SagaBook(workspace, "two", "1"), SagaBook(workspace, "three", "1"));
        var books = new[] { SagaBook(workspace, "one", "7"), SagaBook(workspace, "three", "1"), SagaBook(workspace, "two", "1") };

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books);
        var summary = await Sort(workspace, books);
        var again = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 3 }, again.Counts);
        Assert.Equal(["Book 1", "Book 1 (3)", "Book 7"], FoldersOf(workspace));
        Assert.Equal("two", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.m4b"));
    }

    [Theory]
    [InlineData("Book 1 (2)/notes.txt", "three")]
    [InlineData(null, "new")]
    public async Task The_folder_without_a_2_goes_to_a_book_that_can_have_it_or_needs_one_anyway(string? added, string expected)
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"), SagaBook(workspace, "two", "1"), SagaBook(workspace, "three", "1"));
        var books = new List<OpenAudible> { SagaBook(workspace, "one", "7"), SagaBook(workspace, "two", "1"), SagaBook(workspace, "three", "1") };
        if (added is null)
        {
            books.Add(SagaBook(workspace, "new", "1"));
        }
        else
        {
            workspace.WriteDestinationFile($"An Author/Saga/{added}", "own");
        }

        await Sort(workspace, [.. books]);

        Assert.Equal(expected, ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.m4b"));
        Assert.Equal("two", ReadDestination(workspace, "An Author", "Saga", "Book 1 (2)", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { UpToDate = books.Count }, (await Sort(workspace, [.. books])).Counts);
    }

    [Fact]
    public async Task A_new_book_does_not_take_the_folder_a_book_of_its_number_moves_to()
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "two", "2"), SagaBook(workspace, "three", "3"));

        await Sort(workspace, SagaBook(workspace, "new", "3"), SagaBook(workspace, "two", "3"), SagaBook(workspace, "three", "4"));

        Assert.Equal(["Book 3", "Book 3 (2)", "Book 4"], FoldersOf(workspace));
        Assert.Equal("two", ReadDestination(workspace, "An Author", "Saga", "Book 3", "Foo.m4b"));
    }

    [Fact]
    public async Task A_book_that_shared_its_number_gets_the_folder_the_other_leaves()
    {
        // As version 3 filed ".5" and "5": both under book 5.
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "half", "5"), SagaBook(workspace, "five", "5"));
        Assert.Equal("five", ReadDestination(workspace, "An Author", "Saga", "Book 5 (2)", "Foo.m4b"));

        var summary = await Sort(workspace, SagaBook(workspace, "half", ".5"), SagaBook(workspace, "five", "5"));

        Assert.Equal(SortCounts.Empty with { Moved = 2 }, summary.Counts);
        Assert.Equal(["An Author/Saga/Book 0.5/Foo.m4b", "An Author/Saga/Book 5/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("five", ReadDestination(workspace, "An Author", "Saga", "Book 5", "Foo.m4b"));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData(".ignore")]
    public async Task A_folder_with_something_of_the_persons_own_is_not_given_to_another_book(string own)
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"));
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", own), "about one");

        var summary = await Sort(workspace, SagaBook(workspace, "one", "2"), SagaBook(workspace, "prequel", "1"));

        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 1 }, summary.Counts);
        Assert.Equal(
            ["An Author/Saga/Book 1 (2)/Foo.m4b", $"An Author/Saga/Book 1/{own}", "An Author/Saga/Book 2/Foo.m4b"],
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_is_not_put_in_a_folder_the_other_book_could_not_leave()
    {
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"));
        var books = new[] { SagaBook(workspace, "one", "2"), SagaBook(workspace, "prequel", "1") };

        // Changed once the sort has begun, so it is the person's now and stays where it is.
        var edited = Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1", "Foo.m4b");
        var isEdited = false;
        var summary = await Sort(workspace, new InlineProgress(_ =>
        {
            if (!isEdited)
            {
                File.WriteAllText(edited, "edited");
                isEdited = true;
            }
        }), books);

        Assert.Equal("edited", File.ReadAllText(edited));
        Assert.Equal("one", ReadDestination(workspace, "An Author", "Saga", "Book 2", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, Failed = 1 }, summary.Counts);
        Assert.StartsWith("Not sorted yet: its folder", Assert.Single(summary.Problems, problem => problem.Kind == SortProblemKind.Failed).Message);

        var next = await Sort(workspace, books);

        Assert.Equal(0, next.Counts.Failed);
        Assert.Equal("edited", File.ReadAllText(edited));
        Assert.Equal("prequel", ReadDestination(workspace, "An Author", "Saga", "Book 1 (2)", "Foo.m4b"));
    }

    [Fact]
    public async Task A_book_stays_out_of_the_folder_of_one_that_moves_to_where_its_pdf_is_in_the_way()
    {
        // The PDF will stay behind, so the folder is not going to be free: the book gets one of its own rather than none.
        using var workspace = new TempWorkspace();
        var one = SagaBook(workspace, "one", "1");
        workspace.WriteSourceFile("one.pdf", "pdf");
        await Sort(workspace, one);
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Foo.pdf"), "own pdf");

        var summary = await Sort(workspace, SagaBook(workspace, "one", "2"), SagaBook(workspace, "prequel", "1"));

        Assert.Equal(0, summary.Counts.Failed);
        Assert.Equal("prequel", ReadDestination(workspace, "An Author", "Saga", "Book 1 (2)", "Foo.m4b"));
        Assert.Equal("own pdf", ReadDestination(workspace, "An Author", "Saga", "Book 2", "Foo.pdf"));
    }

    [Theory]
    [InlineData("Foo")]
    [InlineData("Foo!")]
    public async Task A_book_that_gets_the_folder_of_another_takes_neither_its_file_name_nor_its_file_for_its_own(string title)
    {
        // The old copy of the new book lies where version 3.1.2 put a book without a number.
        using var workspace = new TempWorkspace();
        await Sort(workspace, SagaBook(workspace, "one", "1"));
        workspace.WriteSourceFile("prequel.m4b", "prequel");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", $"{title}.m4b"), "prequel");

        var summary = await Sort(
            workspace,
            SagaBook(workspace, "one", "2"),
            TempWorkspace.Book(title, filename: "prequel", seriesName: "Saga", seriesSequence: "1", asin: "prequel"));

        Assert.Equal(SortCounts.Empty with { Moved = 2 }, summary.Counts);
        Assert.Equal([$"An Author/Saga/Book 1/{title}.m4b", "An Author/Saga/Book 2/Foo.m4b"], workspace.DestinationFiles());
        Assert.Empty(summary.Problems);
    }

    [Fact]
    public async Task Books_that_share_a_name_never_swap_folders()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("first.m4b", "first");
        workspace.WriteSourceFile("second.m4b", "second");
        var books = new[] { TempWorkspace.Book("Foo", filename: "first", asin: "A"), TempWorkspace.Book("Foo", filename: "second", asin: "B") };
        await Sort(workspace, books);
        Directory.Delete(Path.Combine(workspace.Destination, "An Author", "Foo"), recursive: true);

        // The first is copied again beside the second, which does not take its place.
        var summary = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Equal("first", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("second", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
    }

    /// <summary>A book called "Foo" in the series "Saga", whose download holds its own file name.</summary>
    private static IEnumerable<string> FoldersOf(TempWorkspace workspace) =>
        Directory.GetDirectories(Path.Combine(workspace.Destination, "An Author", "Saga")).Select(folder => Path.GetFileName(folder)).Order();

    private static OpenAudible SagaBook(TempWorkspace workspace, string filename, string number)
    {
        workspace.WriteSourceFile($"{filename}.m4b", filename);
        return TempWorkspace.Book("Foo", filename: filename, seriesName: "Saga", seriesSequence: number, asin: filename);
    }

    [Fact]
    public async Task Sort_keeps_a_vacated_folder_that_still_holds_something()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book());
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book", "cover.jpg"), "image");

        await Sort(workspace, TempWorkspace.Book(seriesName: "The Series", seriesSequence: "1"));

        Assert.Equal(["An Author/A Book/cover.jpg", "An Author/The Series/Book 1/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_moves_a_loose_book_from_an_older_version_into_its_own_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        workspace.WriteSourceFile("a-book.pdf", "pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book.m4b"), "audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book.pdf"), "pdf");
        workspace.WriteSourceFile("series-book.m4b", "series");
        workspace.WriteDestinationFile(Path.Combine("An Author", "The Series", "Book 1", "Series Book.m4b"), "series");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(),
            TempWorkspace.Book(title: "Series Book", filename: "series-book", seriesName: "The Series", seriesSequence: "1"));

        Assert.Equal(
            ["An Author/A Book/A Book.m4b", "An Author/A Book/A Book.pdf", "An Author/The Series/Book 1/Series Book.m4b"],
            workspace.DestinationFiles());
        // The loose book was moved; the series book was already in place.
        Assert.Equal(SortCounts.Empty with { Moved = 1, UpToDate = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_upgrades_an_old_library_so_nothing_is_left_loose_beside_a_series()
    {
        // The layout main wrote for a standalone book named like its author's series, plus a book
        // this version filed standalone before it gained a series named after itself.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        workspace.WriteSourceFile("legion.m4b", "legion");
        workspace.WriteSourceFile("foo.m4b", "foo");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Bobiverse.m4b"), "standalone");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Bobiverse", "Book 1", "We Are Legion.m4b"), "legion");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Foo.m4b"), "foo");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Bobiverse", filename: "standalone"),
            TempWorkspace.Book(title: "We Are Legion", filename: "legion", seriesName: "Bobiverse", seriesSequence: "1"),
            TempWorkspace.Book(title: "Foo", filename: "foo", seriesName: "Foo", seriesSequence: "1"));

        Assert.Equal(
            [
                "An Author/Bobiverse (2)/Bobiverse.m4b",
                "An Author/Bobiverse/Book 1/We Are Legion.m4b",
                "An Author/Foo/Book 1/Foo.m4b"
            ],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Moved = 2, UpToDate = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_leaves_a_loose_file_that_differs_from_the_download_and_copies_the_book_fresh()
    {
        // It may well be this book's older download, but it may as easily be another book of the
        // same title that has left the export. Only content proves whose it is.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "new-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "A Book.m4b"), "old-audio!");

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(["An Author/A Book.m4b", "An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
        Assert.Equal("old-audio!", ReadDestination(workspace, "An Author", "A Book.m4b"));
        Assert.Equal("new-audio", ReadDestination(workspace, "An Author", "A Book", "A Book.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Contains(summary.Problems, problem => problem.Message.Contains("A Book.m4b"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Upgrade_never_takes_a_loose_pdf_for_the_book_by_its_name_alone(bool otherBookListed)
    {
        // Main numbered each type of file on its own. A same-titled book that had only its PDF when main
        // ran left "Foo.pdf" beside the first book's "Foo.m4b", and no "Foo (2)" of any kind: named like
        // the first book's PDF, it is the other book's only copy. Nothing but its name ties it to the audio.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo.m4b"), "a-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo.pdf"), "b-pdf-only-copy");
        var first = TempWorkspace.Book(title: "Foo", filename: "a");
        OpenAudible[] export = otherBookListed ? [first, TempWorkspace.Book(title: "Foo", filename: "b")] : [first];

        var summary = await Sort(workspace, export);

        Assert.Equal(["An Author/Foo.pdf", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal(["Foo.m4b"], LibraryManifest.Load(workspace.Destination).Get("file:a.m4b")!.Files);
        Assert.Contains(summary.Problems, problem => problem.Message.Contains(Path.Combine("An Author", "Foo.pdf")));

        // The first book's own PDF arrives: it is copied into the book's folder, and the other one stays.
        workspace.WriteSourceFile("a.pdf", "a-pdf");
        export[0] = TempWorkspace.Book(title: "Foo", filename: "a", pdf: "Yes");
        await Sort(workspace, export);

        Assert.Equal(["An Author/Foo.pdf", "An Author/Foo/Foo.m4b", "An Author/Foo/Foo.pdf"], workspace.DestinationFiles());
        Assert.Equal("b-pdf-only-copy", ReadDestination(workspace, "An Author", "Foo.pdf"));
        Assert.Equal("a-pdf", ReadDestination(workspace, "An Author", "Foo", "Foo.pdf"));
    }

    [Fact]
    public async Task Upgrade_tidies_up_the_layout_an_older_version_left()
    {
        // What main wrote: standalone books loose in the author folder, series books without a
        // number loose in the series folder, numbered ones in "Book N", and same-named files told
        // apart by " (2)" in list order, which has changed since. "(3)" is a book no longer listed.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        workspace.WriteSourceFile("standalone.pdf", "standalone-pdf");
        workspace.WriteSourceFile("novella.m4b", "novella");
        workspace.WriteSourceFile("one.m4b", "one");
        workspace.WriteSourceFile("works-a.m4b", "works-a");
        workspace.WriteSourceFile("works-b.m4b", "works-b");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Standalone.m4b"), "standalone");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Standalone.pdf"), "standalone-pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Novella.m4b"), "novella");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "One.m4b"), "one");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works.m4b"), "works-b");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works (2).m4b"), "works-a");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works (3).m4b"), "works-gone");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Standalone", filename: "standalone", pdf: "standalone.pdf"),
            TempWorkspace.Book(title: "Novella", filename: "novella", seriesName: "Saga"),
            TempWorkspace.Book(title: "One", filename: "one", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Collected Works", filename: "works-a"),
            TempWorkspace.Book(title: "Collected Works", filename: "works-b")
        ];

        var summary = await Sort(workspace, books);

        Assert.Equal(
            [
                "An Author/Collected Works (2)/Collected Works.m4b",
                "An Author/Collected Works (3).m4b",
                "An Author/Collected Works/Collected Works.m4b",
                "An Author/Saga/Book 1/One.m4b",
                "An Author/Saga/Novella/Novella.m4b",
                "An Author/Standalone/Standalone.m4b",
                "An Author/Standalone/Standalone.pdf"
            ],
            workspace.DestinationFiles());
        Assert.Equal("works-a", ReadDestination(workspace, "An Author", "Collected Works", "Collected Works.m4b"));
        Assert.Equal("works-b", ReadDestination(workspace, "An Author", "Collected Works (2)", "Collected Works.m4b"));
        Assert.Equal(SortCounts.Empty with { Moved = 4, UpToDate = 1 }, summary.Counts);
        var warning = Assert.Single(summary.Problems);
        Assert.Equal(SortProblemKind.Warning, warning.Kind);
        Assert.Equal(
            $"Left \"{Path.Combine("An Author", "Collected Works (3).m4b")}\" where it was: it matches none of the books in the export. " +
            "If it is an old copy, delete it.",
            warning.Message);

        var again = await Sort(workspace, books);
        Assert.Equal(SortCounts.Empty with { UpToDate = 5 }, again.Counts);
        Assert.Equal(7, workspace.DestinationFiles().Length);
    }

    [Fact]
    public async Task Sort_leaves_a_loose_book_alone_that_only_the_full_check_finds_changed()
    {
        // An old download of the book, or the person's own edit of it: nothing on record tells which, and the
        // quick check, which takes the two for one, must not be what gets the only copy replaced.
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a-book.m4b", edited);
        var loose = workspace.WriteDestinationFile(Path.Combine("An Author", "A Book.m4b"), original);

        var summary = await new FileSorter().SortAudioFiles(
            workspace.Source,
            workspace.Destination,
            [TempWorkspace.Book()],
            SortOptions.Default with { ComparisonMode = FileComparisonMode.Full });

        Assert.Equal(["An Author/A Book.m4b", "An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
        Assert.Equal(original, File.ReadAllText(loose));
        Assert.Equal(edited, File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.m4b")));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Contains(loose, Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task Sort_updates_a_moved_book_of_its_own_that_only_the_full_check_finds_changed()
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a-book.m4b", original);
        await Sort(workspace, TempWorkspace.Book(title: "Old Title", asin: "B1"));
        workspace.WriteSourceFile("a-book.m4b", edited);

        var summary = await new FileSorter().SortAudioFiles(
            workspace.Source,
            workspace.Destination,
            [TempWorkspace.Book(asin: "B1")],
            SortOptions.Default with { ComparisonMode = FileComparisonMode.Full });

        Assert.Equal(["An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
        Assert.Equal(edited, File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.m4b")));
        // Moved and then replaced: counted once, as the stronger of the two.
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_never_overwrites_the_loose_file_of_a_same_titled_book_that_has_left_the_export()
    {
        // As main left two books called "Collected Works"; the first is no longer in the export.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("second.m4b", "second-book");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works.m4b"), "first-book");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Collected Works (2).m4b"), "second-book");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Collected Works", filename: "second"));

        Assert.Equal(
            ["An Author/Collected Works.m4b", "An Author/Collected Works/Collected Works.m4b"],
            workspace.DestinationFiles());
        Assert.Equal("first-book", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "Collected Works.m4b")));
        // Its own "(2)" was moved; the plain name the export now gives it is still loose, and said so.
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Equal(SortProblemKind.Warning, Assert.Single(summary.Problems).Kind);
    }

    [Fact]
    public async Task Sort_never_overwrites_a_missing_standalone_books_loose_file_with_a_series_book_of_the_same_title()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("dune-series.m4b", "series-edition");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune.m4b"), "standalone-edition");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Dune", filename: "dune-standalone"),
            TempWorkspace.Book(title: "Dune", filename: "dune-series", seriesName: "Dune Chronicles", seriesSequence: "1"));

        Assert.Equal(
            ["An Author/Dune Chronicles/Book 1/Dune.m4b", "An Author/Dune.m4b"],
            workspace.DestinationFiles());
        Assert.Equal("standalone-edition", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "Dune.m4b")));
        Assert.Equal(SortCounts.Empty with { New = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_keeps_the_downloaded_edition_when_an_undownloaded_one_has_the_same_series_number()
    {
        // main put the only downloaded edition in "Book 1"; the other edition is listed first.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("hp1-dale.m4b", "dale-edition");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Harry Potter", "Book 1", "A Book.m4b"), "dale-edition");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(filename: "hp1-fry", seriesName: "Harry Potter", seriesSequence: "1"),
            TempWorkspace.Book(filename: "hp1-dale", seriesName: "Harry Potter", seriesSequence: "1"));

        Assert.Equal(["An Author/Harry Potter/Book 1/A Book.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_never_replaces_a_missing_books_only_copy_with_a_same_titled_book_listed_before_it()
    {
        using var workspace = new TempWorkspace();
        var first = TempWorkspace.Book(title: "Foo", filename: "a");
        workspace.WriteSourceFile("a.m4b", "a-edition");
        await Sort(workspace, first);
        // Deleted from OpenAudible's folder, so the organised copy is the only one; then a different
        // edition is bought, and listed first.
        File.Delete(Path.Combine(workspace.Source, "a.m4b"));
        workspace.WriteSourceFile("b.m4b", "b-edition");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "b"), first);

        Assert.Equal(["An Author/Foo (2)/Foo.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("a-edition", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task A_new_book_never_takes_the_folder_of_a_same_titled_book_that_has_left_the_export()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-edition");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "a", asin: "A"));
        workspace.WriteSourceFile("b.m4b", "b-edition");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "b", asin: "B"));

        Assert.Equal(["An Author/Foo (2)/Foo.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("a-edition", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sort_keeps_same_titled_books_in_their_own_folders_when_the_export_order_changes(bool firstLeftTheSource)
    {
        using var workspace = new TempWorkspace();
        var first = TempWorkspace.Book(title: "Foo", filename: "a");
        var second = TempWorkspace.Book(title: "Foo", filename: "b");
        workspace.WriteSourceFile("a.m4b", "a-edition");
        workspace.WriteSourceFile("b.m4b", "b-edition");
        await Sort(workspace, first, second);
        if (firstLeftTheSource)
        {
            File.Delete(Path.Combine(workspace.Source, "a.m4b"));
        }

        var summary = await Sort(workspace, second, first);

        Assert.Equal(["An Author/Foo (2)/Foo.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("a-edition", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("b-edition", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
        Assert.Equal(
            firstLeftTheSource ? SortCounts.Empty with { UpToDate = 1, NotFound = 1 } : SortCounts.Empty with { UpToDate = 2 },
            summary.Counts);
    }

    [Fact]
    public async Task Sort_keeps_books_with_the_same_series_number_in_their_own_folders_when_the_export_order_changes()
    {
        using var workspace = new TempWorkspace();
        var first = TempWorkspace.Book(title: "Xbook", filename: "x", seriesName: "Saga", seriesSequence: "2");
        var second = TempWorkspace.Book(title: "Ybook", filename: "y", seriesName: "Saga", seriesSequence: "2");
        workspace.WriteSourceFile("x.m4b", "x-edition");
        workspace.WriteSourceFile("y.m4b", "y-edition");
        await Sort(workspace, first, second);

        var summary = await Sort(workspace, second, first);

        // Swapping them would leave one "Book 2 (2)" holding both books, which a library tool reads as one.
        Assert.Equal(
            ["An Author/Saga/Book 2 (2)/Ybook.m4b", "An Author/Saga/Book 2/Xbook.m4b"],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_never_replaces_the_only_copy_of_a_missing_book_whose_series_number_another_book_now_has()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("x.m4b", "x-edition");
        workspace.WriteSourceFile("y.m4b", "y-edition");
        await Sort(
            workspace,
            TempWorkspace.Book(title: "Same", filename: "x", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Same", filename: "y", seriesName: "Saga", seriesSequence: "3"));
        File.Delete(Path.Combine(workspace.Source, "y.m4b"));

        // The series is renumbered: X is now 3, and Y, gone from the source, is 4.
        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Same", filename: "x", seriesName: "Saga", seriesSequence: "3"),
            TempWorkspace.Book(title: "Same", filename: "y", seriesName: "Saga", seriesSequence: "4"));

        Assert.Equal(["An Author/Saga/Book 3 (2)/Same.m4b", "An Author/Saga/Book 3/Same.m4b"], workspace.DestinationFiles());
        Assert.Equal("y-edition", ReadDestination(workspace, "An Author", "Saga", "Book 3", "Same.m4b"));
        Assert.Equal("x-edition", ReadDestination(workspace, "An Author", "Saga", "Book 3 (2)", "Same.m4b"));
        Assert.Equal(SortCounts.Empty with { Moved = 1, NotFound = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Upgrade_never_writes_a_book_over_the_missing_same_titled_book_it_shared_a_book_folder_with()
    {
        // main's layout: both narrations in "Book 2", the second as "Alpha (2)". The first is not in
        // the source, and the export now lists the second first.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("n2.m4b", "narration-2");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Alpha.m4b"), "narration-1");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Alpha (2).m4b"), "narration-2");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "n2", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Alpha", filename: "n1", seriesName: "Saga", seriesSequence: "2"));

        Assert.Equal(["An Author/Saga/Book 2 (2)/Alpha.m4b", "An Author/Saga/Book 2/Alpha.m4b"], workspace.DestinationFiles());
        Assert.Equal("narration-1", ReadDestination(workspace, "An Author", "Saga", "Book 2", "Alpha.m4b"));
        Assert.Equal("narration-2", ReadDestination(workspace, "An Author", "Saga", "Book 2 (2)", "Alpha.m4b"));
        Assert.Equal(SortCounts.Empty with { Moved = 1, NotFound = 1 }, summary.Counts);
        Assert.Contains(Path.Combine("An Author", "Saga", "Book 2", "Alpha.m4b"), Assert.Single(summary.Problems, p => p.Kind == SortProblemKind.Warning).Message);

        var second = await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "n2", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Alpha", filename: "n1", seriesName: "Saga", seriesSequence: "2"));
        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, second.Counts);
    }

    [Fact]
    public async Task Upgrade_never_writes_a_book_over_an_updated_same_titled_book_it_shared_a_book_folder_with()
    {
        // The first narration was downloaded again, so it cannot tell "Book 2" is its and goes elsewhere;
        // the second must not take the plain name it leaves behind, and hold "Book 2" twice.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("n1.m4b", "narration-1-redownloaded");
        workspace.WriteSourceFile("n2.m4b", "narration-2");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Alpha.m4b"), "narration-1");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Alpha (2).m4b"), "narration-2");

        await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "n1", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Alpha", filename: "n2", seriesName: "Saga", seriesSequence: "2"));

        Assert.Equal("narration-1", ReadDestination(workspace, "An Author", "Saga", "Book 2", "Alpha.m4b"));
        Assert.Equal(
            ["narration-1", "narration-1-redownloaded", "narration-2"],
            workspace.DestinationFiles().Select(file => File.ReadAllText(Path.Combine(workspace.Destination, file))).Order());

        var second = await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "n1", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Alpha", filename: "n2", seriesName: "Saga", seriesSequence: "2"));
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, second.Counts);
    }

    [Fact]
    public async Task Sort_moves_a_standalone_book_out_of_the_folder_a_new_series_named_like_it_takes()
    {
        using var workspace = new TempWorkspace();
        var standalone = TempWorkspace.Book(title: "Bobiverse", filename: "standalone");
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        workspace.WriteSourceFile("legion.m4b", "legion");
        await Sort(workspace, standalone);

        var summary = await Sort(
            workspace,
            standalone,
            TempWorkspace.Book(title: "We Are Legion", filename: "legion", seriesName: "Bobiverse", seriesSequence: "1"));

        // Left in "Bobiverse", its audio would lie loose beside "Book 1", which hides the series from
        // library tools, and it would have been copied a second time into "Bobiverse (2)".
        Assert.Equal(
            ["An Author/Bobiverse (2)/Bobiverse.m4b", "An Author/Bobiverse/Book 1/We Are Legion.m4b"],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_never_files_a_book_loose_in_the_folder_of_a_series_that_has_left_the_export()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("first.m4b", "first");
        workspace.WriteSourceFile("second.m4b", "second");
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        await Sort(
            workspace,
            TempWorkspace.Book(title: "First", filename: "first", seriesName: "Witcher", seriesSequence: "1"),
            TempWorkspace.Book(title: "Second", filename: "second", seriesName: "Witcher", seriesSequence: "2"));

        // The series is gone from the export, and a book titled like it is new.
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Witcher", filename: "standalone"));
        var again = await Sort(workspace, TempWorkspace.Book(title: "Witcher", filename: "standalone"));

        // Loose beside "Book 1" and "Book 2", Audiobookshelf would read the whole series as this book.
        Assert.Equal(
            ["An Author/Witcher (2)/Witcher.m4b", "An Author/Witcher/Book 1/First.m4b", "An Author/Witcher/Book 2/Second.m4b"],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
    }

    [Fact]
    public async Task Sort_moves_a_book_out_of_a_series_folder_it_was_filed_loose_in()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("standalone.m4b", "standalone");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Witcher", "Book 1", "First.m4b"), "first");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Witcher", "Witcher.m4b"), "standalone");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Witcher", filename: "standalone"));

        Assert.Equal(
            ["An Author/Witcher (2)/Witcher.m4b", "An Author/Witcher/Book 1/First.m4b"],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_never_files_a_series_in_the_folder_of_a_book_that_has_left_the_export()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("blood-of-elves.m4b", "elves");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Witcher", "Witcher.m4b"), "standalone");

        await Sort(
            workspace,
            TempWorkspace.Book(title: "Blood of Elves", filename: "blood-of-elves", seriesName: "The Witcher", seriesSequence: "1"));

        Assert.Equal(
            ["An Author/The Witcher/Book 1/Blood of Elves.m4b", "An Author/Witcher/Witcher.m4b"],
            workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_copies_two_books_whose_files_differ_only_in_case_on_a_case_sensitive_disk()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("It.m4b", "king");
        workspace.WriteSourceFile("IT.m4b", "other");
        if (File.ReadAllText(Path.Combine(workspace.Source, "It.m4b")) != "king")
        {
            // A case-insensitive disk (Windows, macOS) cannot hold both files.
            return;
        }

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "It", author: "Stephen King", filename: "It"),
            TempWorkspace.Book(title: "IT: Sisters", author: "Someone Else", filename: "IT"));

        Assert.Equal(SortCounts.Empty with { New = 2 }, summary.Counts);
        Assert.Equal("king", ReadDestination(workspace, "Stephen King", "It", "It.m4b"));
        Assert.Equal("other", ReadDestination(workspace, "Someone Else", "IT Sisters", "IT Sisters.m4b"));
    }

    [Fact]
    public async Task Sort_never_replaces_a_good_copy_with_an_empty_source_file()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "complete-audio");
        await Sort(workspace, TempWorkspace.Book());
        // What OpenAudible leaves while it downloads or converts the book again, or when that failed.
        workspace.WriteSourceFile("a-book.m4b", "");

        var summary = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal("complete-audio", ReadDestination(workspace, "An Author", "A Book", "A Book.m4b"));
        Assert.Equal(SortCounts.Empty with { NotFound = 1 }, summary.Counts);
        Assert.StartsWith("The book's file in the source folder is empty", Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task Sort_keeps_going_when_one_book_cannot_be_written()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("good.m4b");
        workspace.WriteSourceFile("blocked.m4b");

        // A folder sitting where the file should go makes the copy fail for that book only.
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Blocked Book", "Blocked Book.m4b"));

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Good Book", filename: "good"),
            TempWorkspace.Book(title: "Blocked Book", filename: "blocked"));

        Assert.Equal(2, summary.TotalBooks);
        Assert.Equal(SortCounts.Empty with { New = 1, Failed = 1 }, summary.Counts);
        Assert.Contains("An Author/Good Book/Good Book.m4b", workspace.DestinationFiles());

        var problem = Assert.Single(summary.Problems);
        Assert.Equal(SortProblemKind.Failed, problem.Kind);
        Assert.Equal("Blocked Book — An Author", problem.Book);
        Assert.StartsWith("Could not copy the file: ", problem.Message);
    }

    [Fact]
    public async Task Sort_leaves_no_partial_file_behind_when_a_copy_fails()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("blocked.m4b");
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Blocked Book", "Blocked Book.m4b"));

        await Sort(workspace, TempWorkspace.Book(title: "Blocked Book", filename: "blocked"));

        Assert.DoesNotContain(workspace.DestinationFiles(), file => file.Contains(".oabo-partial"));
    }

    [Fact]
    public async Task Sort_writes_no_partial_file_when_cancelled()
    {
        using var workspace = new TempWorkspace();
        for (var i = 0; i < 200; i++)
        {
            workspace.WriteSourceFile($"book-{i}.m4b", new string('x', 200_000));
        }

        var books = Enumerable.Range(0, 200)
            .Select(i => TempWorkspace.Book(title: $"Book {i}", filename: $"book-{i}"))
            .ToList();

        // Cancel as soon as the first book is done. A timer raced the copies, and on a fast disk
        // the whole library could finish first.
        using var cancellation = new CancellationTokenSource();
        var sortTask = new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, books,
            progress: new CancelOnFirstReport(cancellation), cancellationToken: cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await sortTask);

        Assert.DoesNotContain(workspace.DestinationFiles(), file => file.Contains(".oabo-partial"));

        // Everything that did land must be complete, not truncated.
        foreach (var file in Directory.GetFiles(workspace.Destination, "*.m4b", SearchOption.AllDirectories))
        {
            Assert.Equal(200_000, new FileInfo(file).Length);
        }
    }

    [Fact]
    public async Task Sort_reports_completion_for_an_empty_library()
    {
        using var workspace = new TempWorkspace();
        var reports = new List<SortProgressInfo>();

        var summary = await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, [], progress: new Progress<SortProgressInfo>(reports.Add));

        Assert.Equal(0, summary.TotalBooks);
        await WaitForAsync(() => reports.Any(r => r.Percentage == 100));
        Assert.All(reports, report => Assert.False(double.IsNaN(report.Percentage)));
    }

    [Fact]
    public async Task Sort_rejects_a_missing_source_folder_instead_of_silently_doing_nothing()
    {
        using var workspace = new TempWorkspace();

        var error = await Assert.ThrowsAsync<SortPathException>(() => new FileSorter().SortAudioFiles(
            Path.Combine(workspace.Root, "does-not-exist"), workspace.Destination, [TempWorkspace.Book()]));

        Assert.Equal(SortPathField.Source, error.Problem.Field);
        Assert.Equal(SortPathProblemCode.NotFound, error.Problem.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Sort_rejects_a_missing_path(string? path)
    {
        using var workspace = new TempWorkspace();

        var missingSource = await Assert.ThrowsAsync<SortPathException>(() => new FileSorter().SortAudioFiles(
            path!, workspace.Destination, [TempWorkspace.Book()]));
        Assert.Equal(new { Field = SortPathField.Source, Code = SortPathProblemCode.NotSet },
            new { missingSource.Problem.Field, missingSource.Problem.Code });

        var missingDestination = await Assert.ThrowsAsync<SortPathException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, path!, [TempWorkspace.Book()]));
        Assert.Equal(new { Field = SortPathField.Destination, Code = SortPathProblemCode.NotSet },
            new { missingDestination.Problem.Field, missingDestination.Problem.Code });
    }

    [Fact]
    public async Task Sort_creates_a_missing_destination_folder_only_when_asked_to()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var destination = Path.Combine(workspace.Root, "new-destination");

        await new FileSorter().SortAudioFiles(
            workspace.Source, destination, [TempWorkspace.Book()], new SortOptions { CreateDestination = true });

        Assert.True(File.Exists(Path.Combine(destination, "An Author", "A Book", "A Book.m4b")));
    }

    [Fact]
    public async Task Sort_refuses_a_missing_destination_folder_by_default()
    {
        // Usually an unplugged drive: creating the folder would fill the internal disk instead.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var destination = Path.Combine(workspace.Root, "unplugged-drive");

        var error = await Assert.ThrowsAsync<SortPathException>(() =>
            new FileSorter().SortAudioFiles(workspace.Source, destination, [TempWorkspace.Book()]));

        Assert.Equal(SortPathProblemCode.DestinationMissing, error.Problem.Code);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public async Task Sort_never_writes_outside_the_destination_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var escapeTarget = Path.Combine(workspace.Root, "escaped.m4b");

        await Sort(workspace, TempWorkspace.Book(author: "..", title: "..\\..\\escaped", seriesName: ".."));

        Assert.False(File.Exists(escapeTarget));
        Assert.All(
            Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories),
            file => Assert.True(
                file.StartsWith(workspace.Source, StringComparison.Ordinal) ||
                file.StartsWith(workspace.Destination, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Sort_reports_progress_that_ends_at_one_hundred_percent()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var reports = new List<SortProgressInfo>();

        await Sort(workspace, new Progress<SortProgressInfo>(report =>
        {
            lock (reports)
            {
                reports.Add(report);
            }
        }), TempWorkspace.Book());

        await WaitForAsync(() =>
        {
            lock (reports)
            {
                return reports.Any(r => r.Percentage == 100);
            }
        });

        lock (reports)
        {
            Assert.All(reports, report => Assert.InRange(report.Percentage, 0, 100));
        }
    }

    [Fact]
    public async Task Every_progress_report_is_a_consistent_snapshot()
    {
        // Books finish concurrently; a report pairing one worker's count with another's total
        // would show numbers that do not add up.
        using var workspace = new TempWorkspace();
        var books = new List<OpenAudible>();
        for (var i = 0; i < 60; i++)
        {
            if (i % 3 != 0)
            {
                workspace.WriteSourceFile($"book-{i}.m4b", $"content-{i}");
            }

            books.Add(TempWorkspace.Book(title: $"Book {i}", filename: $"book-{i}"));
        }

        var reports = new List<SortProgressInfo>();
        await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, books,
            new SortOptions { MaxParallelism = 8 }, new InlineProgress(reports.Add));

        Assert.All(reports, report => Assert.Equal(report.CurrentBook, report.Counts.Total));
        Assert.All(reports, report => Assert.Equal(report.Counts.NotFound, report.ProblemCount));
        Assert.Equal(Enumerable.Range(0, 61), reports.Select(report => report.CurrentBook));
    }

    [Fact]
    public async Task Sort_copies_a_book_listed_twice_once_and_does_not_call_the_repeat_missing()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");

        var summary = await Sort(workspace, TempWorkspace.Book(), TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
    }

    [Fact]
    public async Task Sort_calls_a_book_listed_twice_missing_twice_when_it_is_in_neither_listing()
    {
        // Counted as up to date, one repeat kept the page from saying that no book at all was found, and to check the source folder.
        using var workspace = new TempWorkspace();

        var summary = await Sort(workspace, TempWorkspace.Book(), TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { NotFound = 2 }, summary.Counts);
    }

    [Fact]
    public async Task Sort_files_a_book_listed_twice_under_two_titles_once_and_keeps_it_that_way()
    {
        // The same book from two accounts or regions, one listing's title spelled differently.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        OpenAudible[] books = [TempWorkspace.Book(title: "Alpha"), TempWorkspace.Book(title: "Beta")];

        var first = await Sort(workspace, books);
        var second = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, second.Counts);
        Assert.Equal(["An Author/Alpha/Alpha.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task Sort_handles_a_large_library_across_many_authors_without_duplicating_folders()
    {
        using var workspace = new TempWorkspace();
        var books = new List<OpenAudible>();

        for (var i = 0; i < 120; i++)
        {
            workspace.WriteSourceFile($"book-{i}.m4b", $"content-{i}");
            books.Add(TempWorkspace.Book(
                // Alternating spellings of the same three authors.
                author: (i % 3) switch
                {
                    0 => i % 2 == 0 ? "J.K. Rowling" : "JK Rowling",
                    1 => i % 2 == 0 ? "Brandon Sanderson" : "Brandon  Sanderson",
                    _ => "Terry Pratchett"
                },
                title: $"Book {i}",
                filename: $"book-{i}"));
        }

        var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(SortCounts.Empty with { New = 120 }, summary.Counts);
        Assert.Equal(3, Directory.GetDirectories(workspace.Destination).Length);
        Assert.Equal(120, workspace.DestinationFiles().Length);
    }

    [Fact]
    public async Task Sort_copies_rows_with_the_same_asin_once()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("first.m4b", "audio");
        workspace.WriteSourceFile("second.m4b", "audio");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Alpha", filename: "first", asin: "B01"),
            TempWorkspace.Book(title: "Beta", filename: "second", asin: "B01")
        ];

        var first = await Sort(workspace, books);
        var second = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, second.Counts);
        Assert.Equal(["An Author/Alpha/Alpha.m4b"], workspace.DestinationFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_deleted_manifest_is_rebuilt_from_the_books_in_their_folders(bool orderChanged)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-edition");
        workspace.WriteSourceFile("b.m4b", "b-edition");
        workspace.WriteSourceFile("x.m4b", "x-edition");
        workspace.WriteSourceFile("y.m4b", "y-edition");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Foo", filename: "a"),
            TempWorkspace.Book(title: "Foo", filename: "b"),
            TempWorkspace.Book(title: "Xbook", filename: "x", seriesName: "Saga", seriesSequence: "2"),
            TempWorkspace.Book(title: "Ybook", filename: "y", seriesName: "Saga", seriesSequence: "2")
        ];
        await Sort(workspace, books);
        var files = workspace.DestinationFiles();
        var recorded = LibraryManifest.Load(workspace.Destination).Books.ToDictionary(pair => pair.Key, pair => pair.Value.Folder);
        File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));

        var summary = await Sort(workspace, orderChanged ? books.Reverse().ToArray() : books);

        Assert.Equal(SortCounts.Empty with { UpToDate = 4 }, summary.Counts);
        Assert.Equal(files, workspace.DestinationFiles());
        Assert.Equal(recorded, LibraryManifest.Load(workspace.Destination).Books.ToDictionary(pair => pair.Key, pair => pair.Value.Folder));
    }

    [Fact]
    public async Task A_deleted_manifest_never_costs_a_book_that_has_left_the_export_its_copy()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-edition");
        workspace.WriteSourceFile("b.m4b", "b-edition");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "a"), TempWorkspace.Book(title: "Foo", filename: "b"));
        File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));

        // The first has been returned, so only the second is listed; "Foo" holds the first one's copy.
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "b"));

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        Assert.Equal(["An Author/Foo (2)/Foo.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal("a-edition", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
    }

    [Theory]
    [InlineData("OpenAudible Book Organizer sorts into this folder. Automatic sorts look for this file.\n")]
    [InlineData("{ \"format\": \"openaudible-organizer-manifest\", ")]
    [InlineData("{ \"format\": \"openaudible-organizer-manifest\", \"version\": 2, \"books\": {} }")]
    public async Task A_manifest_that_cannot_be_read_is_rebuilt_and_said_so(string content)
    {
        // The first is the plain marker this app left before it kept a manifest; the last a newer version's.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book());
        File.WriteAllText(Path.Combine(workspace.Destination, LibraryManifest.FileName), content);

        var summary = await Sort(workspace, TempWorkspace.Book());
        var again = await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        var problem = Assert.Single(summary.Problems);
        Assert.Equal(new { Kind = SortProblemKind.Warning, Book = "Destination folder" }, new { problem.Kind, problem.Book });
        Assert.Contains("rebuilt", problem.Message);

        // Kept rather than written over: it may be a newer version's record, or one a person wants back.
        var kept = Assert.Single(workspace.DestinationFiles(), file => file.StartsWith(LibraryManifest.FileName + ".unreadable-"));
        Assert.Contains(kept, problem.Message);
        Assert.Equal(content, File.ReadAllText(Path.Combine(workspace.Destination, kept)));
        Assert.Equal([kept, "An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
        Assert.Empty(again.Problems);
        Assert.NotNull(LibraryManifest.Load(workspace.Destination).Get("file:a-book.m4b"));
    }

    [Fact]
    public async Task A_cancelled_sort_still_records_the_books_it_finished()
    {
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(0, 200)
            .Select(i =>
            {
                workspace.WriteSourceFile($"book-{i}.m4b", new string('x', 200_000));
                return TempWorkspace.Book(title: $"Book {i}", filename: $"book-{i}");
            })
            .ToList();

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, books,
            progress: new CancelOnFirstReport(cancellation), cancellationToken: cancellation.Token));

        var recorded = LibraryManifest.Load(workspace.Destination).Books.Values
            .SelectMany(entry => entry.Files.Select(name => Path.GetRelativePath(workspace.Destination, Path.Combine(entry.Folder, name))))
            .Select(path => path.Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal);
        Assert.NotEmpty(workspace.DestinationFiles());
        Assert.Equal(workspace.DestinationFiles(), recorded);
    }

    [Fact]
    public async Task A_manifest_that_cannot_be_brought_up_to_date_stops_the_sort_before_any_file_is_touched()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        BlockManifestSaves(workspace);

        var error = await Assert.ThrowsAsync<IOException>(() => Sort(workspace, TempWorkspace.Book()));

        Assert.StartsWith("Could not update its record of which book is in which folder", error.Message);
        Assert.Contains("nothing was sorted", error.Message);
        Assert.Empty(workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_manifest_that_cannot_be_saved_once_books_are_sorted_is_reported_without_failing_the_sort()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");

        // Blocked once planning is done: the record was brought up to date, and books are about to be copied.
        var summary = await Sort(workspace, new InlineProgress(_ => BlockManifestSaves(workspace)), TempWorkspace.Book());

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        var problem = Assert.Single(summary.Problems);
        Assert.Equal(SortProblemKind.Warning, problem.Kind);
        Assert.StartsWith("Could not save its record of which book is in which folder", problem.Message);
    }

    [Fact]
    public async Task A_stale_record_never_lets_a_book_overwrite_another_books_only_copy_under_a_name_it_records()
    {
        // Book 4 moves into a series and book 1 of the same title takes its old folder, both in sorts
        // whose record never reached the disk (the app killed, a power cut, a backup of the record put
        // back): the record still says "Foo/Foo.m4b" is book 4's, but it holds book 1's only copy now.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("src-4.m4b", "book-4-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4"));
        var stale = File.ReadAllBytes(ManifestPath(workspace));

        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4", seriesName: "Saga"));
        File.WriteAllBytes(ManifestPath(workspace), stale);
        workspace.WriteSourceFile("src-1.m4b", "book-1-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-1"));
        File.WriteAllBytes(ManifestPath(workspace), stale);
        Assert.Equal("book-1-audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));

        // Book 4 leaves the series; book 1 is still listed, but no longer in the source.
        File.Delete(Path.Combine(workspace.Source, "src-1.m4b"));
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4"), TempWorkspace.Book(title: "Foo", filename: "src-1"));

        Assert.Equal(0, summary.Counts.Updated);
        Assert.Equal("book-1-audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("book-4-audio", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
    }

    [Fact]
    public async Task A_stale_record_never_moves_another_books_file_into_a_books_new_folder()
    {
        // Book 4 is retitled out of "Alpha", and a new book 1 "Alpha" is written there, both in sorts
        // whose record never reached the disk. Book 4 is then retitled again, and moves.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("src-4.m4b", "book-4-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Alpha", filename: "src-4"));
        var stale = File.ReadAllBytes(ManifestPath(workspace));

        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4"));
        File.WriteAllBytes(ManifestPath(workspace), stale);
        workspace.WriteSourceFile("src-1.m4b", "book-1-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Alpha", filename: "src-1"));
        File.WriteAllBytes(ManifestPath(workspace), stale);

        File.Delete(Path.Combine(workspace.Source, "src-1.m4b"));
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Bar", filename: "src-4"));

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("book-1-audio", ReadDestination(workspace, "An Author", "Alpha", "Alpha.m4b"));
        Assert.Equal("book-4-audio", ReadDestination(workspace, "An Author", "Bar", "Bar.m4b"));
        Assert.Equal(
            [Path.Combine(workspace.Destination, "An Author", "Bar")],
            LibraryManifest.Load(workspace.Destination).Books.Values.Select(entry => entry.Folder));
    }

    [Fact]
    public async Task A_stale_record_never_takes_a_persons_file_under_a_name_it_records_for_the_book()
    {
        // One sort whose record never reached the disk is enough when a file of the person's own turns up
        // under a name the record still gives: it must not move with the book and be written over there.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("x.m4b", "x-audio");
        workspace.WriteSourceFile("x.pdf", "x-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Alpha", filename: "x", asin: "X", pdf: "Yes"));
        var stale = File.ReadAllBytes(ManifestPath(workspace));

        await Sort(workspace, TempWorkspace.Book(title: "Beta", filename: "x", asin: "X", pdf: "Yes"));
        File.WriteAllBytes(ManifestPath(workspace), stale);
        workspace.WriteDestinationFile(Path.Combine("An Author", "Alpha", "Alpha.pdf"), "the-persons-own-notes");

        await Sort(workspace, TempWorkspace.Book(title: "Gamma", filename: "x", asin: "X", pdf: "Yes"));

        Assert.Equal("the-persons-own-notes", ReadDestination(workspace, "An Author", "Alpha", "Alpha.pdf"));
        Assert.Equal("x-pdf", ReadDestination(workspace, "An Author", "Gamma", "Gamma.pdf"));
    }

    [Fact]
    public async Task A_sort_whose_record_could_not_be_saved_stops_the_next_one_from_sorting_under_a_stale_record()
    {
        // The saves fail for real: a sort that could not save its record is reported, and the next one,
        // which would move and write books under that out-of-date record, sorts nothing until it can.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("src-4.m4b", "book-4-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4"));

        // Once it has planned: it does not move a file under a record that it cannot mark as unfinished.
        var moved = await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, [TempWorkspace.Book(title: "Foo", filename: "src-4", seriesName: "Saga")], progress: new OnReport(() => BlockManifestSaves(workspace)));
        Assert.Contains(moved.Problems, problem => problem.Message.StartsWith("Could not save its record", StringComparison.Ordinal));
        var files = workspace.DestinationFiles();

        workspace.WriteSourceFile("src-1.m4b", "book-1-audio");
        var error = await Assert.ThrowsAsync<IOException>(() => Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-1")));
        Assert.Contains("nothing was sorted", error.Message);
        Assert.Equal(files, workspace.DestinationFiles());

        Directory.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName + ".tmp"));
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-1"));
        File.Delete(Path.Combine(workspace.Source, "src-1.m4b"));
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "src-4"), TempWorkspace.Book(title: "Foo", filename: "src-1"));

        Assert.Equal("book-1-audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("book-4-audio", ReadDestination(workspace, "An Author", "Saga", "Foo", "Foo.m4b"));
    }

    private sealed class OnReport(Action act) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => act();
    }

    private static string ManifestPath(TempWorkspace workspace) => Path.Combine(workspace.Destination, LibraryManifest.FileName);

    /// <summary>Makes every save of the manifest fail, as a full disk would: a folder is where its temporary file goes.</summary>
    private static void BlockManifestSaves(TempWorkspace workspace) =>
        Directory.CreateDirectory(Path.Combine(workspace.Destination, LibraryManifest.FileName + ".tmp"));

    [Fact]
    public async Task A_manifest_that_cannot_be_read_right_now_stops_the_sort_and_is_left_as_it_is()
    {
        // "Foo" is the only copy of a book that has left the export. Had the locked manifest been
        // taken for an empty one and saved over, "Foo" would have been given to the new edition.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "first-edition");
        workspace.WriteSourceFile("other.m4b", "other");
        var other = TempWorkspace.Book(title: "Other", filename: "other", asin: "O");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X"), other);
        File.Delete(Path.Combine(workspace.Source, "foo.m4b"));
        var manifestPath = Path.Combine(workspace.Destination, LibraryManifest.FileName);
        var recorded = File.ReadAllText(manifestPath);

        using (new FileStream(manifestPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = await Assert.ThrowsAsync<IOException>(() => Sort(workspace, other));
            Assert.StartsWith("Could not read its record of which book is in which folder", error.Message);
        }

        Assert.Equal(recorded, File.ReadAllText(manifestPath));
        workspace.WriteSourceFile("foo2.m4b", "second-edition");
        await Sort(workspace, other, TempWorkspace.Book(title: "Foo", filename: "foo2", asin: "Y"));
        Assert.Equal("first-edition", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("second-edition", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
    }

    [Fact]
    public async Task A_book_keeps_its_pdf_on_record_after_the_pdf_leaves_the_source()
    {
        using var workspace = new TempWorkspace();
        var first = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", pdf: "Yes");
        workspace.WriteSourceFile("foo.m4b", "x-audio");
        workspace.WriteSourceFile("foo.pdf", "x-pdf");
        await Sort(workspace, first);
        File.Delete(Path.Combine(workspace.Source, "foo.pdf"));
        await Sort(workspace, first);

        // A same-titled edition with a PDF of its own must not take the first one's PDF for its old copy.
        workspace.WriteSourceFile("foo2.m4b", "y-audio");
        workspace.WriteSourceFile("foo2.pdf", "y-pdf");
        await Sort(workspace, first, TempWorkspace.Book(title: "Foo", filename: "foo2", asin: "Y", pdf: "Yes"));

        Assert.Equal(["Foo.m4b", "Foo.pdf"], LibraryManifest.Load(workspace.Destination).Get("x")!.Files);
        Assert.Equal("x-pdf", ReadDestination(workspace, "An Author", "Foo", "Foo.pdf"));
        Assert.Equal("y-pdf", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.pdf"));
    }

    [Fact]
    public async Task A_new_book_never_takes_a_file_out_of_the_folder_of_a_book_on_record()
    {
        using var workspace = new TempWorkspace();
        var first = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X");
        workspace.WriteSourceFile("foo.m4b", "x-audio");
        await Sort(workspace, first);
        // Put there by hand, so not on record: still not a file another book may take.
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Foo.pdf"), "x-pdf");
        workspace.WriteSourceFile("foo2.m4b", "y-audio");
        workspace.WriteSourceFile("foo2.pdf", "y-pdf");

        await Sort(workspace, first, TempWorkspace.Book(title: "Foo", filename: "foo2", asin: "Y", pdf: "Yes"));

        Assert.Equal("x-pdf", ReadDestination(workspace, "An Author", "Foo", "Foo.pdf"));
        Assert.Equal("y-pdf", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.pdf"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_series_never_settles_in_the_folder_of_a_book_on_record_that_is_not_sorted(bool stillListed)
    {
        // Gone from the export, or listed but its file emptied while OpenAudible downloads it again:
        // either way the book is not moved in this run, so the series must not be filed around it.
        using var workspace = new TempWorkspace();
        var standalone = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X");
        var series = TempWorkspace.Book(title: "Bar", filename: "bar", asin: "S1", seriesName: "Foo", seriesSequence: "1");
        workspace.WriteSourceFile("foo.m4b", "standalone");
        workspace.WriteSourceFile("bar.m4b", "series");
        await Sort(workspace, standalone);
        File.WriteAllText(Path.Combine(workspace.Source, "foo.m4b"), "");

        OpenAudible[] books = stillListed ? [standalone, series] : [series];
        var summary = await Sort(workspace, books);
        var again = await Sort(workspace, books);

        Assert.Equal(["An Author/Foo (2)/Book 1/Bar.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { New = 1, NotFound = stillListed ? 1 : 0 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = stillListed ? 1 : 0 }, again.Counts);

        // Once the book can be sorted, it moves out of the series' way, and the series takes its name.
        workspace.WriteSourceFile("foo.m4b", "standalone");
        await Sort(workspace, standalone, series);
        Assert.Equal(["An Author/Foo (3)/Foo.m4b", "An Author/Foo/Book 1/Bar.m4b"], workspace.DestinationFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rows_of_one_book_are_one_book_when_only_one_has_its_file(bool missingRowFirst)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("first.m4b", "audio");
        var present = TempWorkspace.Book(title: "Alpha", filename: "first", asin: "B1");
        var missing = TempWorkspace.Book(title: "Alpha", filename: "elsewhere", asin: "b1");

        var summary = await Sort(workspace, missingRowFirst ? [missing, present] : [present, missing]);

        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
        Assert.Equal(["An Author/Alpha/Alpha.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_on_record_that_moves_gets_its_new_folder_before_a_new_book_listed_first()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("r.m4b", "r-audio");
        workspace.WriteSourceFile("n.m4b", "n-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Old", filename: "r", asin: "R"));

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Foo", filename: "n", asin: "N"),
            TempWorkspace.Book(title: "Foo", filename: "r", asin: "R"));

        Assert.Equal("r-audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal("n-audio", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 1 }, summary.Counts);
    }

    [Fact]
    public async Task A_loose_file_an_earlier_sort_left_is_never_taken_by_a_later_book_of_the_same_name()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("b.m4b", "b-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune.m4b"), "a-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune (2).m4b"), "b-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Dune (3).m4b"), "returned-only-copy");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Dune", filename: "a", asin: "A"),
            TempWorkspace.Book(title: "Dune", filename: "b", asin: "B")
        ];
        var upgrade = await Sort(workspace, books);
        Assert.Contains("Dune (3).m4b", Assert.Single(upgrade.Problems).Message);

        workspace.WriteSourceFile("c.m4b", "c-audio");
        var summary = await Sort(workspace, [.. books, TempWorkspace.Book(title: "Dune", filename: "c", asin: "C")]);

        Assert.Equal("returned-only-copy", ReadDestination(workspace, "An Author", "Dune (3).m4b"));
        Assert.Equal("c-audio", ReadDestination(workspace, "An Author", "Dune (3)", "Dune.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 2 }, summary.Counts);
    }

    [Fact]
    public async Task A_loose_file_an_earlier_sort_left_stays_left_once_its_same_titled_neighbour_has_moved_away()
    {
        // Main's layout: "Foo.m4b" is R's, "Foo (2).m4b" the only copy of a book that has left the export.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("r.m4b", "r-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo.m4b"), "r-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo (2).m4b"), "d-only-copy");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "r", asin: "R"));
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "r", asin: "R", seriesName: "Saga", seriesSequence: "1"));

        workspace.WriteSourceFile("n.m4b", "n-audio");
        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Foo", filename: "r", asin: "R", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Foo", filename: "n", asin: "N"));

        Assert.Equal("d-only-copy", ReadDestination(workspace, "An Author", "Foo (2).m4b"));
        Assert.Equal("n-audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Contains(summary.Problems, problem => problem.Message.Contains("Foo (2).m4b"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_that_moves_takes_the_files_on_record_it_no_longer_writes_along(bool formatChanged)
    {
        // Its PDF gone from the source, or its audio downloaded in another format since.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.mp3", "x-audio");
        workspace.WriteSourceFile("foo.pdf", "x-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", m4b: null, mp3: "Yes", pdf: "Yes"));
        if (formatChanged)
        {
            File.Move(Path.Combine(workspace.Source, "foo.mp3"), Path.Combine(workspace.Source, "foo.m4b"));
        }
        else
        {
            File.Delete(Path.Combine(workspace.Source, "foo.pdf"));
        }

        var moved = TempWorkspace.Book(
            title: "Foo", filename: "foo", asin: "X", m4b: formatChanged ? "Yes" : null, mp3: formatChanged ? null : "Yes",
            pdf: formatChanged ? "Yes" : null, seriesName: "Saga", seriesSequence: "1");
        var summary = await Sort(workspace, moved);

        string[] files = formatChanged
            ? ["An Author/Saga/Book 1/Foo.m4b", "An Author/Saga/Book 1/Foo.mp3", "An Author/Saga/Book 1/Foo.pdf"]
            : ["An Author/Saga/Book 1/Foo.mp3", "An Author/Saga/Book 1/Foo.pdf"];
        Assert.Equal(files, workspace.DestinationFiles());
        Assert.Equal(files.Select(file => file.Split('/')[^1]), LibraryManifest.Load(workspace.Destination).Get("x")!.Files.Order(StringComparer.Ordinal));
        Assert.Equal(formatChanged ? 1 : 0, summary.Problems.Count);

        // So a later book of the title finds nothing of the first in the folder it is given.
        workspace.WriteSourceFile("foo2.mp3", "y-audio");
        workspace.WriteSourceFile("foo2.pdf", "y-pdf");
        await Sort(workspace, moved, TempWorkspace.Book(title: "Foo", filename: "foo2", asin: "Y", m4b: null, mp3: "Yes", pdf: "Yes"));
        Assert.Equal("x-pdf", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.pdf"));
        Assert.Equal("y-pdf", ReadDestination(workspace, "An Author", "Foo", "Foo.pdf"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_older_format_is_kept_and_named_once_by_the_sort_that_puts_the_new_one_beside_it(bool wasKilled)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.mp3", "mp3");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", m4b: null, mp3: "Yes"));
        File.Delete(Path.Combine(workspace.Source, "foo.mp3"));
        workspace.WriteSourceFile("foo.m4b", "m4b");
        var book = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X");
        var recordPath = Path.Combine(workspace.Destination, LibraryManifest.FileName);
        var record = File.ReadAllBytes(recordPath);
        if (wasKilled)
        {
            // The new format is in place, and the person never got to read about it.
            await Sort(workspace, book);
            File.WriteAllBytes(recordPath, record);
        }

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book]);
        var summary = await Sort(workspace, book);

        var problem = Assert.Single(summary.Problems);
        Assert.Equal(SortProblemKind.Warning, problem.Kind);
        Assert.Contains($"\"{Path.Combine("An Author", "Foo", "Foo.mp3")}\", stays beside the new \"Foo.m4b\"", problem.Message);
        Assert.Equal(summary.Problems, preview.Problems);
        Assert.Equal(["An Author/Foo/Foo.m4b", "An Author/Foo/Foo.mp3"], workspace.DestinationFiles());
        Assert.Equal(["Foo.m4b", "Foo.mp3"], LibraryManifest.Load(workspace.Destination).Get("x")!.Files.Order());

        // Not again, also when the book gets a new download or moves.
        workspace.WriteSourceFile("foo.m4b", "m4b again");
        Assert.Empty((await Sort(workspace, book)).Problems);
        Assert.Empty((await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", seriesName: "Saga"))).Problems);
        Assert.Equal(["An Author/Saga/Foo/Foo.m4b", "An Author/Saga/Foo/Foo.mp3"], workspace.DestinationFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_older_format_is_named_also_when_the_sort_does_not_get_past_the_pdf(bool isCanceled)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.mp3", "mp3");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", m4b: null, mp3: "Yes"));
        File.Delete(Path.Combine(workspace.Source, "foo.mp3"));
        workspace.WriteSourceFile("foo.m4b", "m4b");
        workspace.WriteSourceFile("foo.pdf", "pdf");
        var book = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X");

        using var cancellation = new CancellationTokenSource();
        var problems = new List<SortProblem>();
        var sorter = new FileSorter
        {
            NewFiles = manifest => new HookedFiles(manifest)
            {
                OnCopy = destination =>
                {
                    if (!destination.EndsWith(".pdf", StringComparison.Ordinal))
                    {
                        return;
                    }

                    cancellation.Cancel();
                    if (!isCanceled)
                    {
                        throw new IOException("No space left on device.");
                    }
                }
            }
        };
        var stopped = await Record.ExceptionAsync(() => sorter.SortAudioFiles(
            workspace.Source, workspace.Destination, [book],
            progress: new InlineProgress(report => problems = [.. report.Problems]), cancellationToken: isCanceled ? cancellation.Token : CancellationToken.None));

        Assert.Equal(isCanceled, stopped is OperationCanceledException);
        var problem = Assert.Single(problems);
        Assert.Contains($"\"{Path.Combine("An Author", "Foo", "Foo.mp3")}\", stays beside the new \"Foo.m4b\"", problem.Message);
        Assert.Equal(!isCanceled, problem.Message.StartsWith("Could not copy the file: No space left on device. The book's older copy", StringComparison.Ordinal));
        Assert.Empty((await Sort(workspace, book)).Problems);
        Assert.Equal(["An Author/Foo/Foo.m4b", "An Author/Foo/Foo.mp3", "An Author/Foo/Foo.pdf"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_that_cannot_be_copied_leaves_no_empty_folders()
    {
        using var workspace = new TempWorkspace();
        var source = workspace.WriteSourceFile("a.m4b", "a-audio");
        var book = TempWorkspace.Book(title: "Title", filename: "a", asin: "A1", seriesName: "S", seriesSequence: "1");
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Mine"));

        using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(SortCounts.Empty with { Failed = 1 }, (await Sort(workspace, book)).Counts);
            Assert.Equal(["An Author", "An Author/Mine"], workspace.DestinationDirectories());

            // One that was there before the sort is not its to remove.
            Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "S"));
            await Sort(workspace, book);
            Assert.Equal(["An Author", "An Author/Mine", "An Author/S"], workspace.DestinationDirectories());
        }

        await Sort(workspace, book);
        Assert.Equal(["An Author/S/Book 1/Title.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_folder_made_for_a_book_that_failed_does_not_keep_an_emptied_one_from_being_removed()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        await Sort(workspace, TempWorkspace.Book(title: "A", filename: "a", asin: "A1", seriesName: "S"));

        // The one book of the series leaves it, and a new one that cannot be read would join.
        using (new FileStream(workspace.WriteSourceFile("b.m4b", "b-audio"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Sort(
                workspace,
                TempWorkspace.Book(title: "A", filename: "a", asin: "A1"),
                TempWorkspace.Book(title: "B", filename: "b", asin: "B1", seriesName: "S"));
        }

        Assert.Equal(["An Author", "An Author/A"], workspace.DestinationDirectories());
    }

    [Fact]
    public async Task A_file_a_moving_book_cannot_take_along_stays_on_record_and_is_named()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "x-audio");
        workspace.WriteSourceFile("foo.pdf", "x-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", pdf: "Yes"));
        File.Delete(Path.Combine(workspace.Source, "foo.pdf"));
        // Its new folder already has a PDF of the name, which is never replaced.
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "Foo.pdf"), "by-hand");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", seriesName: "Saga", seriesSequence: "1"));

        Assert.Equal(["An Author/Foo/Foo.pdf", "An Author/Saga/Book 1/Foo.m4b", "An Author/Saga/Book 1/Foo.pdf"], workspace.DestinationFiles());
        Assert.Contains(Path.Combine("An Author", "Foo", "Foo.pdf"), Assert.Single(summary.Problems).Message);
        var left = Assert.Single(LibraryManifest.Load(workspace.Destination).Books, pair => pair.Key != "x");
        Assert.Equal((Path.Combine(workspace.Destination, "An Author", "Foo"), "Foo.pdf"), (left.Value.Folder, Assert.Single(left.Value.Files)));

        // Its old folder is still given to no other book.
        workspace.WriteSourceFile("foo2.m4b", "y-audio");
        workspace.WriteSourceFile("foo2.pdf", "y-pdf");
        await Sort(
            workspace,
            TempWorkspace.Book(title: "Foo", filename: "foo", asin: "X", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Foo", filename: "foo2", asin: "Y", pdf: "Yes"));
        Assert.Equal("x-pdf", ReadDestination(workspace, "An Author", "Foo", "Foo.pdf"));
        Assert.Equal("y-pdf", ReadDestination(workspace, "An Author", "Foo (2)", "Foo.pdf"));
    }

    [Fact]
    public async Task A_book_in_a_folder_spelled_with_a_colon_is_recorded_where_the_system_allows_it()
    {
        // Legal on Linux and macOS, and reused rather than duplicated beside a folder of the plain spelling.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Foo: Bar"));
        workspace.WriteSourceFile("a.m4b", "a-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo Bar", filename: "a", asin: "A"));
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Foo: Bar"), LibraryManifest.Load(workspace.Destination).Get("a")!.Folder);

        // Once the book has left the export, a different one of the title never takes its folder.
        workspace.WriteSourceFile("b.m4b", "b-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo Bar", filename: "b", asin: "B"));

        Assert.Equal("a-audio", ReadDestination(workspace, "An Author", "Foo: Bar", "Foo Bar.m4b"));
        Assert.Equal("b-audio", ReadDestination(workspace, "An Author", "Foo: Bar (2)", "Foo Bar.m4b"));
    }

    [Fact]
    public async Task Upgrade_names_a_loose_file_no_book_in_the_export_could_have_left()
    {
        // A returned book's, one whose title changed since, and one in a format the book is no longer downloaded in.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("kept.m4b", "kept");
        workspace.WriteSourceFile("renamed.m4b", "renamed");
        workspace.WriteSourceFile("first.m4b", "first");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Returned Plus Title.m4b"), "returned");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Old Title.m4b"), "renamed");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Kept.mp3"), "kept-mp3");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Kept.m4b"), "kept");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "First.m4b"), "first");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Kept", filename: "kept"),
            TempWorkspace.Book(title: "New Title", filename: "renamed"),
            TempWorkspace.Book(title: "First", filename: "first", seriesName: "Saga", seriesSequence: "1")
        ];

        var summary = await Sort(workspace, books);
        var again = await Sort(workspace, books);

        string[] loose = ["Kept.mp3", "Old Title.m4b", "Returned Plus Title.m4b"];
        string[] expected = loose
            .Select(name => $"Left \"{Path.Combine("An Author", name)}\" where it was: it matches none of the books in the export. If it is an old copy, delete it.")
            .ToArray();
        Assert.Equal(expected, summary.Problems.Select(problem => problem.Message));
        Assert.All(summary.Problems, problem => Assert.Equal(new { Kind = SortProblemKind.Warning, Book = "Destination folder" }, new { problem.Kind, problem.Book }));
        Assert.Equal(expected, again.Problems.Select(problem => problem.Message));
        Assert.Equal("kept", ReadDestination(workspace, "An Author", "Kept", "Kept.m4b"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_listed_twice_keeps_its_folder_whichever_of_its_ids_comes_first(bool asinFilledIn)
    {
        // Two listings of one file with different ids; or one that had no ASIN, and so was known by its file.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "audio");
        var first = TempWorkspace.Book(title: "Foo", filename: "foo", asin: asinFilledIn ? null : "X");
        var second = TempWorkspace.Book(title: "Foo", filename: "foo", asin: "Y");
        await Sort(workspace, asinFilledIn ? [first] : [first, second]);

        var summary = await Sort(workspace, asinFilledIn ? [second] : [second, first]);
        var again = await Sort(workspace, asinFilledIn ? [second] : [second, first]);

        Assert.Equal(["An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { UpToDate = asinFilledIn ? 1 : 2 }, summary.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = asinFilledIn ? 1 : 2 }, again.Counts);
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Foo"), Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Value.Folder);
    }

    [Theory]
    [InlineData("Foo", "An Author/Foo/Foo.m4b", 1, 0)]
    [InlineData("Foo: The Novel", "An Author/Foo The Novel/Foo The Novel.m4b", 0, 1)]
    public async Task A_book_that_got_its_asin_later_is_updated_by_its_next_download(string title, string expected, int upToDate, int moved)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: null));
        var book = TempWorkspace.Book(title: title, filename: "foo", asin: "UK");

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book]);
        var summary = await Sort(workspace, book);
        var record = File.ReadAllText(Path.Combine(workspace.Destination, LibraryManifest.FileName));
        var again = await Sort(workspace, book);
        Assert.Equal(record, File.ReadAllText(Path.Combine(workspace.Destination, LibraryManifest.FileName)));
        workspace.WriteSourceFile("foo.m4b", "audio, downloaded again");
        var updated = await Sort(workspace, book);

        Assert.Equal(SortCounts.Empty with { UpToDate = upToDate, Moved = moved }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, updated.Counts);
        Assert.Empty(updated.Problems);
        Assert.Equal([expected], workspace.DestinationFiles());
        Assert.Equal("uk", Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Key);
    }

    [Theory]
    [InlineData("UK", "Foo", "An Author/Foo/Foo.m4b", 1, 0)]
    [InlineData("UK", "Foo: The Novel", "An Author/Foo The Novel/Foo The Novel.m4b", 0, 1)]
    [InlineData(null, "Foo", "An Author/Foo/Foo.m4b", 1, 0)]
    public async Task A_book_whose_asin_changes_is_not_copied_again(string? asin, string title, string expected, int upToDate, int moved)
    {
        // Another account's listing is the only one left, or the export gives another ASIN, or none.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", asin: "US"));
        var book = TempWorkspace.Book(title: title, filename: "foo", asin: asin);

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book]);
        var summary = await Sort(workspace, book);
        workspace.WriteSourceFile("foo.m4b", "audio, downloaded again");
        var updated = await Sort(workspace, book);

        Assert.Equal(SortCounts.Empty with { UpToDate = upToDate, Moved = moved }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Empty(summary.Problems);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, updated.Counts);
        Assert.Equal([expected], workspace.DestinationFiles());
        Assert.Equal(asin is null ? "file:foo.m4b" : "uk", Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Key);
    }

    [Fact]
    public async Task A_book_back_under_another_file_name_than_the_one_another_book_took_is_not_copied_again()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("shared.m4b", "dune");
        await Sort(workspace, TempWorkspace.Book(title: "Dune", filename: "shared"));
        workspace.WriteSourceFile("shared.m4b", "foo");
        var foo = TempWorkspace.Book(title: "Foo", filename: "shared");
        await Sort(workspace, foo);
        workspace.WriteSourceFile("dune.m4b", "dune");

        var summary = await Sort(workspace, foo, TempWorkspace.Book(title: "Dune", filename: "dune"));

        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, summary.Counts);
        Assert.Equal(["An Author/Dune/Dune.m4b", "An Author/Foo/Foo.m4b"], workspace.DestinationFiles());
        Assert.Equal(["file:dune.m4b", "file:shared.m4b"], LibraryManifest.Load(workspace.Destination).Books.Keys.Order());
    }

    [Theory]
    [InlineData("another recording", false)]
    [InlineData("audio", true)]
    public async Task A_book_never_takes_the_record_of_one_with_other_audio_or_that_is_still_listed(string download, bool isListed)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("first.m4b", "audio");
        var first = TempWorkspace.Book(title: "Foo", filename: "first", asin: "A");
        await Sort(workspace, first);
        File.Delete(Path.Combine(workspace.Source, "first.m4b"));
        workspace.WriteSourceFile("second.m4b", download);
        var second = TempWorkspace.Book(title: "Foo", filename: "second", asin: "B");

        var summary = await Sort(workspace, isListed ? [second, first] : [second]);

        Assert.Equal(1, summary.Counts.New);
        Assert.Equal("audio", ReadDestination(workspace, "An Author", "Foo", "Foo.m4b"));
        Assert.Equal(download, ReadDestination(workspace, "An Author", "Foo (2)", "Foo.m4b"));
        Assert.Equal(["a", "b"], LibraryManifest.Load(workspace.Destination).Books.Keys.Order());
    }

    [Fact]
    public async Task A_sort_that_changes_nothing_leaves_the_manifest_as_it_is()
    {
        // Backup and sync tools, folder watchers and a sleeping disk see no change from a sort with nothing to do.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        await Sort(workspace, TempWorkspace.Book());
        var path = Path.Combine(workspace.Destination, LibraryManifest.FileName);
        var written = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, written);

        await Sort(workspace, TempWorkspace.Book());

        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task A_book_whose_update_fails_stays_whole_in_its_old_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("a.pdf", "a-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Title", filename: "a", pdf: "a.pdf", asin: "A1"));

        // It joins a series, and both its files were re-released; a folder where the PDF's partial copy goes fails that copy.
        workspace.WriteSourceFile("a.m4b", "a-audio-re-released");
        workspace.WriteSourceFile("a.pdf", "a-pdf-re-released");
        var obstacle = Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Title", "Title.pdf.oabo-partial"));
        var moved = TempWorkspace.Book(title: "Title", filename: "a", pdf: "a.pdf", asin: "A1", seriesName: "S");
        var failed = await Sort(workspace, moved);
        obstacle.Delete();
        Assert.Equal(SortCounts.Empty with { Failed = 1 }, failed.Counts);
        Assert.Single(failed.Problems);
        Assert.Equal(["An Author/Title/Title.m4b", "An Author/Title/Title.pdf"], workspace.DestinationFiles());

        // All of it is on record there, the audio with what it holds since.
        var entry = LibraryManifest.Load(workspace.Destination).Get("a1");
        Assert.Equal(["Title.m4b", "Title.pdf"], entry?.Files.Order());

        var summary = await Sort(workspace, moved);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
        Assert.Equal(["An Author/S/Title/Title.m4b", "An Author/S/Title/Title.pdf"], workspace.DestinationFiles());
        Assert.Equal("a-audio-re-released", ReadDestination(workspace, "An Author", "S", "Title", "Title.m4b"));
        Assert.Equal("a-pdf-re-released", ReadDestination(workspace, "An Author", "S", "Title", "Title.pdf"));
    }

    [Fact]
    public async Task A_book_whose_audio_cannot_be_moved_keeps_its_other_files_with_it()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("a.pdf", "a-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Old", filename: "a", pdf: "a.pdf", asin: "A1"));
        var recorded = workspace.DestinationFiles();

        // A folder is in the way of the audio only.
        var obstacle = Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "New", "New.m4b"));
        var renamed = TempWorkspace.Book(title: "New", filename: "a", pdf: "a.pdf", asin: "A1");
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [renamed]);
        var failed = await Sort(workspace, renamed);
        obstacle.Delete();

        Assert.Equal(SortCounts.Empty with { Failed = 1 }, failed.Counts);
        Assert.Equal(failed.Counts, preview.Counts);
        Assert.Single(failed.Problems);
        Assert.Equal(recorded, workspace.DestinationFiles());
        Assert.Equal(["Old.m4b", "Old.pdf"], LibraryManifest.Load(workspace.Destination).Get("a1")?.Files.Order());

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, (await Sort(workspace, renamed)).Counts);
        Assert.Equal(["An Author/New/New.m4b", "An Author/New/New.pdf"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_new_book_whose_pdf_cannot_be_copied_is_recorded_with_the_audio_it_has()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b", "audio");
        workspace.WriteSourceFile("a-book.pdf", "pdf");
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "A Book", "A Book.pdf.oabo-partial"));

        var summary = await Sort(workspace, TempWorkspace.Book(pdf: "a-book.pdf", asin: "A1"));

        Assert.Equal(SortCounts.Empty with { Failed = 1 }, summary.Counts);
        var entry = LibraryManifest.Load(workspace.Destination).Get("a1");
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "A Book"), entry?.Folder);
        Assert.Equal(["A Book.m4b"], entry?.Files);
    }

    [Fact]
    public async Task A_book_whose_sort_is_cancelled_after_it_moved_is_recorded_where_its_files_are()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("s.m4b", "small");
        var small = TempWorkspace.Book(title: "Small", filename: "s", asin: "S1");
        await Sort(workspace, TempWorkspace.Book(title: "Title", filename: "a", asin: "A1"), small);

        // It joins a series and its download changed, big enough that the other book finishes, and
        // cancels the run, while it is still being copied.
        workspace.WriteSourceFile("a.m4b", new string('z', 40_000_000));
        workspace.WriteSourceFile("s.m4b", "small-changed");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination,
            [TempWorkspace.Book(title: "Title", filename: "a", asin: "A1", seriesName: "S"), small],
            new SortOptions { MaxParallelism = 2 }, new CancelOnFirstReport(cancellation), cancellation.Token));

        // Wherever the cancel caught it, the record says where its audio is.
        var entry = LibraryManifest.Load(workspace.Destination).Get("a1");
        Assert.NotNull(entry);
        Assert.True(File.Exists(Path.Combine(entry.Folder, "Title.m4b")));
    }

    [Fact]
    public async Task Upgrade_leaves_loose_pdfs_it_cannot_prove_are_the_books_and_names_them()
    {
        // With no PDF in the source to compare with, a PDF named like the book beside its audio may as
        // well be a same-titled book's (see Upgrade_never_takes_a_loose_pdf_for_the_book_by_its_name_alone).
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Title.m4b"), "t");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Title.pdf"), "t-pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Other.m4b"), "o");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Other.pdf"), "o-pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Returned.m4b"), "r");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Returned.pdf"), "r-pdf");
        workspace.WriteSourceFile("t.m4b", "t");
        workspace.WriteSourceFile("o.m4b", "o");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Title", filename: "t", asin: "T1"),
            TempWorkspace.Book(title: "Other", filename: "o", asin: "O1", seriesName: "Saga")
        ];

        var summary = await Sort(workspace, books);
        var again = await Sort(workspace, books);

        Assert.Equal(
            [
                "An Author/Returned.m4b", "An Author/Returned.pdf", "An Author/Saga/Other.pdf", "An Author/Saga/Other/Other.m4b",
                "An Author/Title.pdf", "An Author/Title/Title.m4b"
            ],
            workspace.DestinationFiles());
        Assert.Equal(["Title.m4b"], LibraryManifest.Load(workspace.Destination).Get("t1")?.Files);
        Assert.Equal(
            [
                .. new[] { "Returned.m4b", "Returned.pdf" }.Select(name =>
                    $"Left \"{Path.Combine("An Author", name)}\" where it was: it matches none of the books in the export. If it is an old copy, delete it."),
                Unproven(Path.Combine("An Author", "Saga", "Other.pdf"), "Other", Path.Combine("An Author", "Saga", "Other")),
                Unproven(Path.Combine("An Author", "Title.pdf"), "Title", Path.Combine("An Author", "Title"))
            ],
            summary.Problems.Select(problem => problem.Message));
        Assert.Equal(summary.Problems.Select(problem => problem.Message), again.Problems.Select(problem => problem.Message));

        static string Unproven(string path, string title, string folder) =>
            $"Left \"{path}\" where it was: it is named like \"{title} — An Author\", but the source folder has no PDF of that book " +
            $"to compare it with, so it may as well be another book's. If it is this book's, move it into \"{folder}\" yourself.";
    }

    [Fact]
    public async Task Warnings_about_loose_files_never_crowd_out_why_a_book_failed()
    {
        using var workspace = new TempWorkspace();
        for (var i = 0; i < SortSummary.MaxReportedProblems + 20; i++)
        {
            workspace.WriteDestinationFile(Path.Combine("An Author", $"Loose {i:D3}.m4b"), "loose");
        }

        workspace.WriteSourceFile("good.m4b");
        workspace.WriteSourceFile("blocked.m4b");
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Blocked Book", "Blocked Book.m4b"));

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Good Book", filename: "good"),
            TempWorkspace.Book(title: "Blocked Book", filename: "blocked"));

        Assert.Equal(SortSummary.MaxReportedProblems + 21, summary.ProblemCount);
        Assert.Contains(summary.Problems, problem => problem is { Kind: SortProblemKind.Failed, Book: "Blocked Book — An Author" });
    }

    [Fact]
    public async Task When_there_are_too_many_problems_to_keep_the_books_that_failed_stay_and_those_not_found_go_first()
    {
        // The books fail and are warned about after the list is full of books that were never downloaded.
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(0, SortSummary.MaxReportedProblems).Select(i => TempWorkspace.Book(title: $"Missing {i:D3}", filename: $"m{i}")).ToList();
        foreach (var i in Enumerable.Range(0, 5))
        {
            workspace.WriteSourceFile($"f{i}.m4b");
            Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", $"Failing {i}", $"Failing {i}.m4b"));
            workspace.WriteDestinationFile($"An Author/Loose {i}.m4b", "loose");
            books.Add(TempWorkspace.Book(title: $"Failing {i}", filename: $"f{i}"));
        }

        var summary = await Sort(workspace, new SortOptions { MaxParallelism = 1 }, [.. books]);

        Assert.Equal((SortSummary.MaxReportedProblems, SortSummary.MaxReportedProblems + 10), (summary.Problems.Count, summary.ProblemCount));
        Assert.Equal(
            [.. Enumerable.Range(0, 490).Select(i => $"Missing {i:D3} — An Author"), .. Enumerable.Range(0, 5).Select(i => $"Failing {i} — An Author"), .. Enumerable.Repeat("Destination folder", 5)],
            summary.Problems.Select(problem => problem.Book));

        var few = await Sort(workspace, new SortOptions { MaxParallelism = 1, MaxProblems = 7 }, [.. books]);
        Assert.Equal((5, 2), (few.Problems.Count(problem => problem.Kind == SortProblemKind.Failed), few.Problems.Count(problem => problem.Kind == SortProblemKind.Warning)));
    }

    [Fact]
    public async Task A_loose_file_of_a_book_missing_from_the_source_is_never_called_nobodys()
    {
        // While OpenAudible downloads it again, the loose copy main left may be the book's only one.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("kept.m4b", "kept");
        workspace.WriteSourceFile("gone.m4b", string.Empty);
        workspace.WriteDestinationFile(Path.Combine("An Author", "Gone.m4b"), "gone-only-copy");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Kept", filename: "kept"),
            TempWorkspace.Book(title: "Gone", filename: "gone"));

        Assert.Equal(SortCounts.Empty with { New = 1, NotFound = 1 }, summary.Counts);
        Assert.Equal("gone-only-copy", ReadDestination(workspace, "An Author", "Gone.m4b"));
        var warning = Assert.Single(summary.Problems, problem => problem.Kind == SortProblemKind.Warning);
        Assert.Equal(
            $"Left \"{Path.Combine("An Author", "Gone.m4b")}\" where it was: it is named like \"Gone — An Author\", which is not in the " +
            "source folder, so it may be that book's only copy.",
            warning.Message);
    }

    [Fact]
    public async Task A_book_on_record_that_moves_never_takes_an_unrecorded_folder_of_its_name_holding_another_books_audio()
    {
        // Main left Z's only copy in "S/Book 1"; Z has since left the export. X, on record, joins S as #1.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha.m4b"), "z-only-copy");
        workspace.WriteSourceFile("x.m4b", "x-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Alpha", filename: "x", asin: "X1"));

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Alpha", filename: "x", asin: "X1", seriesName: "S", seriesSequence: "1"));

        Assert.Equal(["An Author/S/Book 1 (2)/Alpha.m4b", "An Author/S/Book 1/Alpha.m4b"], workspace.DestinationFiles());
        Assert.Equal("z-only-copy", ReadDestination(workspace, "An Author", "S", "Book 1", "Alpha.m4b"));
        Assert.Equal("x-audio", ReadDestination(workspace, "An Author", "S", "Book 1 (2)", "Alpha.m4b"));
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_book_never_overwrites_an_unrecorded_copy_in_an_old_book_folder_of_its_name(bool departedWasListed)
    {
        // Main left a departed edition's only copy in "Saga/Book 1". A finished sort ran without touching it
        // (the edition listed but missing from the source, or not listed at all); then a new edition arrives.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "Title.m4b"), "old-edition-only-copy");
        workspace.WriteSourceFile("o.m4b", "other");
        var other = TempWorkspace.Book(title: "Other", filename: "o", asin: "O1", seriesName: "Saga", seriesSequence: "2");
        OpenAudible[] firstExport = departedWasListed
            ? [other, TempWorkspace.Book(title: "Title", filename: "z", asin: "Z1", seriesName: "Saga", seriesSequence: "1")]
            : [other];
        await Sort(workspace, firstExport);

        workspace.WriteSourceFile("y.m4b", "new-edition");
        var summary = await Sort(workspace, other, TempWorkspace.Book(title: "Title", filename: "y", asin: "Y1", seriesName: "Saga", seriesSequence: "1"));

        // It cannot tell a departed book's only copy from this book's older download, so it leaves the
        // folder alone, gives the new edition its own, and says so.
        Assert.Equal("old-edition-only-copy", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Title.m4b"));
        Assert.Equal("new-edition", ReadDestination(workspace, "An Author", "Saga", "Book 1 (2)", "Title.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Contains($"Left \"{Path.Combine("An Author", "Saga", "Book 1")}\" alone", Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task Upgrade_never_gives_a_book_another_books_file_from_the_book_folder_a_same_titled_book_keeps()
    {
        // Main's "Book 1" holds A's copy and the only copy of C, an edition that has left the export.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha.m4b"), "a-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha (2).m4b"), "c-only-copy");
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("b.m4b", "b-audio");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "a", asin: "A1", seriesName: "S", seriesSequence: "1"),
            TempWorkspace.Book(title: "Alpha", filename: "b", asin: "B1", seriesName: "S", seriesSequence: "1"));

        Assert.Equal("a-audio", ReadDestination(workspace, "An Author", "S", "Book 1", "Alpha.m4b"));
        Assert.Equal("c-only-copy", ReadDestination(workspace, "An Author", "S", "Book 1", "Alpha (2).m4b"));
        Assert.Equal("b-audio", ReadDestination(workspace, "An Author", "S", "Book 1 (2)", "Alpha.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, summary.Counts);
        Assert.Contains(Path.Combine("An Author", "S", "Book 1", "Alpha (2).m4b"), Assert.Single(summary.Problems).Message);
    }

    [Fact]
    public async Task Upgrade_never_gives_a_book_the_pdf_of_the_same_titled_book_that_keeps_the_book_folder()
    {
        // A's PDF is no longer in the source; B's is.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha.m4b"), "a-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha.pdf"), "a-pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "S", "Book 1", "Alpha (2).m4b"), "b-audio");
        workspace.WriteSourceFile("a.m4b", "a-audio");
        workspace.WriteSourceFile("b.m4b", "b-audio");
        workspace.WriteSourceFile("b.pdf", "b-pdf");

        var summary = await Sort(
            workspace,
            TempWorkspace.Book(title: "Alpha", filename: "a", asin: "A1", seriesName: "S", seriesSequence: "1"),
            TempWorkspace.Book(title: "Alpha", filename: "b", asin: "B1", seriesName: "S", seriesSequence: "1"));

        Assert.Equal("a-pdf", ReadDestination(workspace, "An Author", "S", "Book 1", "Alpha.pdf"));
        Assert.Equal("b-audio", ReadDestination(workspace, "An Author", "S", "Book 1 (2)", "Alpha.m4b"));
        Assert.Equal("b-pdf", ReadDestination(workspace, "An Author", "S", "Book 1 (2)", "Alpha.pdf"));
        Assert.Equal(
            ["An Author/S/Book 1 (2)/Alpha.m4b", "An Author/S/Book 1 (2)/Alpha.pdf", "An Author/S/Book 1/Alpha.m4b", "An Author/S/Book 1/Alpha.pdf"],
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Updated = 1, UpToDate = 1 }, summary.Counts);
    }

    [Fact]
    public async Task A_folder_holding_a_different_recording_of_the_books_name_is_left_alone_on_every_sort()
    {
        // Main left the only copy of an unnumbered "Foo" of the series "Foo", which has left the export, in
        // "Ann Author/Foo". A different, standalone "Foo" arrives: the name alone does not make it its.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("Ann Author", "Foo", "Foo.m4b"), "book-0-only-copy");
        workspace.WriteSourceFile("src-1.m4b", "book-1-download");
        var book = TempWorkspace.Book(title: "Foo", author: "Ann Author", filename: "src-1");

        var first = await Sort(workspace, book);
        var second = await Sort(workspace, book);

        Assert.Equal(SortCounts.Empty with { New = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
        Assert.Equal("book-0-only-copy", ReadDestination(workspace, "Ann Author", "Foo", "Foo.m4b"));
        Assert.Equal("book-1-download", ReadDestination(workspace, "Ann Author", "Foo (2)", "Foo.m4b"));
        Assert.Equal(Path.Combine(workspace.Destination, "Ann Author", "Foo (2)"), Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Value.Folder);
    }

    [Fact]
    public async Task A_book_given_a_folder_of_its_own_beside_an_unrecorded_copy_never_takes_that_copy_along()
    {
        // A standalone "Book 1" was sorted and has since left the export; the record of it is gone. A
        // different "Book 1" arrives and is given a folder of its own; then it is retitled, and moves.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("src-0.m4b", "book-0-only-copy");
        await Sort(workspace, TempWorkspace.Book(title: "Book 1", author: "Ann Author", filename: "src-0"));
        File.Delete(Path.Combine(workspace.Source, "src-0.m4b"));
        File.Delete(Path.Combine(workspace.Destination, LibraryManifest.FileName));
        workspace.WriteSourceFile("src-2.m4b", "book-2-download");

        var refused = await Sort(workspace, TempWorkspace.Book(title: "Book 1", author: "Ann Author", filename: "src-2", asin: "B2"));
        File.Delete(Path.Combine(workspace.Source, "src-2.m4b"));
        workspace.WriteSourceFile("src-2.mp3", "book-2-download-mp3");
        var moved = await Sort(workspace, TempWorkspace.Book(title: "Foo", author: "Ann Author", filename: "src-2", asin: "B2", m4b: null, mp3: "Yes"));

        Assert.Equal(SortCounts.Empty with { New = 1 }, refused.Counts);
        Assert.Contains(refused.Problems, problem => problem.Message.Contains($"Left \"{Path.Combine("Ann Author", "Book 1")}\" alone"));
        Assert.Equal("book-0-only-copy", ReadDestination(workspace, "Ann Author", "Book 1", "Book 1.m4b"));
        Assert.DoesNotContain(moved.Problems, problem => problem.Kind == SortProblemKind.Failed);
        var entry = LibraryManifest.Load(workspace.Destination).Get("b2");
        Assert.Equal(Path.Combine(workspace.Destination, "Ann Author", "Foo"), entry?.Folder);
        Assert.Contains("Foo.mp3", entry!.Files);
    }

    [Fact]
    public async Task A_book_whose_pdf_the_sort_refuses_records_only_its_audio_and_never_overwrites_the_pdf()
    {
        // Main copied a book's PDF while its audio was missing; that book has left the export. A new
        // book of its title takes the folder, which holds no audio.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 1", "Foo.pdf"), "departed-books-pdf");
        workspace.WriteSourceFile("b.m4b", "b-audio");
        workspace.WriteSourceFile("b.pdf", "b-pdf");
        var book = TempWorkspace.Book(title: "Foo", filename: "b", pdf: "b.pdf", asin: "B1", seriesName: "Saga", seriesSequence: "1");

        var first = await Sort(workspace, book);
        var second = await Sort(workspace, book);

        Assert.Equal(SortCounts.Empty with { New = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
        Assert.Contains("not on record as this book's", Assert.Single(second.Problems).Message);
        Assert.Equal("departed-books-pdf", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.pdf"));
        Assert.Equal("b-audio", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Foo.m4b"));
        Assert.Equal(["Foo.m4b"], LibraryManifest.Load(workspace.Destination).Get("b1")?.Files);
    }

    [Fact]
    public async Task A_book_cancelled_right_after_it_was_given_its_own_folder_is_recorded_there()
    {
        // The run is cancelled as soon as the book is done, before the next one starts.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Title", "Title.m4b"), "someone-elses-only-copy");
        workspace.WriteSourceFile("t.m4b", "download");
        workspace.WriteSourceFile("n.m4b", "next");
        var book = TempWorkspace.Book(title: "Title", filename: "t", asin: "T1");

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, [book, TempWorkspace.Book(title: "Next", filename: "n", asin: "N1")],
            new SortOptions { MaxParallelism = 1 }, new CancelOnFirstReport(cancellation), cancellation.Token));
        var again = await Sort(workspace, book);

        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Title (2)"), LibraryManifest.Load(workspace.Destination).Get("t1")?.Folder);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
        Assert.Equal("someone-elses-only-copy", ReadDestination(workspace, "An Author", "Title", "Title.m4b"));
    }

    [Theory]
    [InlineData("Foo.pdf")]
    [InlineData("Other Book.m4b")]
    public async Task A_book_on_record_keeps_its_folder_exactly_as_spelled_beside_a_folder_spelled_otherwise(string personsFile)
    {
        // Only a case-sensitive disk can hold "Author/Foo" and "Author/foo" side by side.
        if (PathSanitizer.PathComparison != StringComparison.Ordinal)
        {
            return;
        }

        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "book-a");
        workspace.WriteSourceFile("a.pdf", "book-a-pdf");
        var book = TempWorkspace.Book(title: "Foo", author: "Author", filename: "a", pdf: "a.pdf", asin: "A1");
        await Sort(workspace, book);

        File.Delete(Path.Combine(workspace.Source, "a.pdf"));
        workspace.WriteDestinationFile(Path.Combine("Author", "foo", personsFile), "persons-own-file");
        var second = await Sort(workspace, book);
        workspace.WriteSourceFile("a.pdf", "book-a-pdf-v2");
        var third = await Sort(workspace, book);

        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, third.Counts);
        Assert.Equal(["Author/Foo/Foo.m4b", "Author/Foo/Foo.pdf", $"Author/foo/{personsFile}"], workspace.DestinationFiles());
        Assert.Equal("persons-own-file", ReadDestination(workspace, "Author", "foo", personsFile));
        Assert.Equal("book-a-pdf-v2", ReadDestination(workspace, "Author", "Foo", "Foo.pdf"));
        var entry = LibraryManifest.Load(workspace.Destination).Get("a1");
        Assert.Equal(Path.Combine(workspace.Destination, "Author", "Foo"), entry?.Folder);
        Assert.Equal(["Foo.m4b", "Foo.pdf"], entry?.Files);
    }

    [Fact]
    public async Task A_different_book_downloaded_under_a_departed_books_file_name_never_takes_its_record()
    {
        // Edition A had no ASIN, so it was recorded by its file's name. It leaves the export, and edition B,
        // with an ASIN of its own, is downloaded under the same file name.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Title.m4b", "edition-a-only-copy");
        await Sort(workspace, TempWorkspace.Book(title: "Title", filename: "Title"));

        workspace.WriteSourceFile("Title.m4b", "edition-b");
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Title", filename: "Title", asin: "B0NEW"));

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("edition-a-only-copy", ReadDestination(workspace, "An Author", "Title", "Title.m4b"));
        Assert.Equal("edition-b", ReadDestination(workspace, "An Author", "Title (2)", "Title.m4b"));
        var manifest = LibraryManifest.Load(workspace.Destination);
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Title"), manifest.Get("file:Title.m4b")?.Folder);
        Assert.Equal(Path.Combine(workspace.Destination, "An Author", "Title (2)"), manifest.Get("b0new")?.Folder);
    }

    [Fact]
    public async Task A_loose_file_in_a_folder_a_book_moves_out_of_is_named()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("x.m4b", "x-audio");
        await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "x", asin: "X1", seriesName: "Saga"));
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Loose.m4b"), "loose");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 2", "Other.m4b"), "departed-book");

        // It leaves the series: nothing is filed in the series folder any more, but it changes all the same.
        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "x", asin: "X1"));

        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
        Assert.Contains(summary.Problems, problem => problem.Message.Contains(Path.Combine("An Author", "Saga", "Loose.m4b")));
    }

    [Fact]
    public async Task A_loose_recording_beside_a_book_folder_is_named_with_the_folder_it_keeps_a_book_from()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("foo.m4b", "audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Foo.m4b"), "another recording");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Inner", "Inner.m4b"), "inner");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo"));

        var message = Assert.Single(summary.Problems).Message;
        Assert.Contains($"Left \"{Path.Combine("An Author", "Foo")}\" alone", message);
        Assert.Contains($"Left \"{Path.Combine("An Author", "Foo", "Foo.m4b")}\" where it was", message);
    }

    [Fact]
    public async Task A_loose_file_in_a_folder_a_file_is_adopted_from_is_named()
    {
        // The book's old folder has come to hold another book's folder, so its old audio lies beside it.
        using var workspace = new TempWorkspace();
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Foo.m4b"), "old-audio");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Foo.pdf"), "pdf");
        workspace.WriteDestinationFile(Path.Combine("An Author", "Foo", "Inner", "Inner.m4b"), "inner");
        workspace.WriteSourceFile("foo.mp3", "new-audio");
        workspace.WriteSourceFile("foo.pdf", "pdf");

        var summary = await Sort(workspace, TempWorkspace.Book(title: "Foo", filename: "foo", pdf: "foo.pdf", m4b: null, mp3: "Yes"));

        Assert.Equal(["An Author/Foo (2)/Foo.mp3", "An Author/Foo (2)/Foo.pdf", "An Author/Foo/Foo.m4b", "An Author/Foo/Inner/Inner.m4b"], workspace.DestinationFiles());
        Assert.Contains(summary.Problems, problem => problem.Message.Contains(Path.Combine("An Author", "Foo", "Foo.m4b")));
    }

    [Theory]
    [InlineData(null, "Emma", false)]
    [InlineData(null, "Emma", true)]
    [InlineData("Saga", "Saga/Book 1", false)]
    [InlineData("Saga", "Saga/Book 1", true)]
    public async Task A_book_whose_audio_a_person_changed_gets_a_fresh_copy_beside_it_with_its_other_files(string? series, string folder, bool isOldRecord)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("e.m4b", "download");
        workspace.WriteSourceFile("e.pdf", "pdf");
        workspace.WriteSourceFile("e.jpg", "cover");
        var book = TempWorkspace.Book(title: "Emma", filename: "e", pdf: "e.pdf", asin: "E1", seriesName: series, seriesSequence: series is null ? null : "1");
        var options = new SortOptions { CopyCovers = true, WriteDetails = true };
        await Sort(workspace, options, book);
        if (isOldRecord)
        {
            workspace.ForgetHashesAndTimes();
        }

        workspace.WriteDestinationFile($"An Author/{folder}/Emma.m4b", "a person's own tags");
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book], options);
        var first = await Sort(workspace, options, book);
        var second = await Sort(workspace, options with { ComparisonMode = FileComparisonMode.Full }, book);

        Assert.Equal(
            new[] { $"An Author/{folder} (2)/Emma.jpg", $"An Author/{folder} (2)/Emma.m4b", $"An Author/{folder} (2)/Emma.opf", $"An Author/{folder} (2)/Emma.pdf", $"An Author/{folder}/Emma.m4b" }.Order(StringComparer.Ordinal),
            workspace.DestinationFiles());
        Assert.Equal("a person's own tags", ReadDestination(workspace, "An Author", folder, "Emma.m4b"));
        Assert.Equal("download", ReadDestination(workspace, "An Author", $"{folder} (2)", "Emma.m4b"));
        Assert.Equal(SortCounts.Empty with { New = 1 }, first.Counts);
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, second.Counts);
        Assert.Equal(first.Problems, preview.Problems);

        // Told in one way, and again until the person deletes theirs.
        Assert.Contains($"Left \"{Path.Combine(["An Author", .. folder.Split('/')])}\" alone", Assert.Single(first.Problems).Message);
        Assert.Equal(first.Problems, second.Problems);
    }

    [Fact]
    public async Task A_changed_copy_in_the_format_a_book_is_downloaded_in_now_does_not_keep_it_failing_for_its_older_one()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("e.m4b", "m4b");
        await Sort(workspace, TempWorkspace.Book(title: "Emma", filename: "e", asin: "E1"));
        File.Delete(Path.Combine(workspace.Source, "e.m4b"));
        workspace.WriteSourceFile("e.mp3", "mp3");
        var book = TempWorkspace.Book(title: "Emma", filename: "e", asin: "E1", m4b: null, mp3: "Yes");
        await Sort(workspace, book);
        Assert.Equal(["An Author/Emma/Emma.m4b", "An Author/Emma/Emma.mp3"], workspace.DestinationFiles());
        workspace.WriteDestinationFile("An Author/Emma/Emma.mp3", "a person's own tags");

        var summary = await Sort(workspace, book);

        Assert.Equal(["An Author/Emma (2)/Emma.m4b", "An Author/Emma (2)/Emma.mp3", "An Author/Emma/Emma.mp3"], workspace.DestinationFiles());
        Assert.Equal("a person's own tags", ReadDestination(workspace, "An Author", "Emma", "Emma.mp3"));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal(2, summary.Problems.Count);
        Assert.Contains(summary.Problems, problem => problem.Message.Contains("Emma\" alone"));
        Assert.Contains(summary.Problems, problem => problem.Message.Contains($"\"{Path.Combine("An Author", "Emma (2)", "Emma.m4b")}\", stays beside the new"));
    }

    [Fact]
    public async Task A_book_whose_audio_a_person_deleted_is_copied_back_beside_its_pdf()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("e.m4b", "download");
        workspace.WriteSourceFile("e.pdf", "pdf");
        var book = TempWorkspace.Book(title: "Emma", filename: "e", pdf: "e.pdf", asin: "E1");
        await Sort(workspace, book);
        File.Delete(Path.Combine(workspace.Destination, "An Author", "Emma", "Emma.m4b"));

        var summary = await Sort(workspace, book);

        Assert.Equal(["An Author/Emma/Emma.m4b", "An Author/Emma/Emma.pdf"], workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
    }

    public static TheoryData<string, FolderLayout, FileComparisonMode> SortsThatPassABookOver() => new()
    {
        { "failed", FolderLayout.BookNumber, FileComparisonMode.Quick },
        { "failed", FolderLayout.BookNumber, FileComparisonMode.Full },
        { "failed", FolderLayout.AuthorTitle, FileComparisonMode.Quick },
        { "failed", FolderLayout.BookNumberTitle, FileComparisonMode.Quick },
        { "missing", FolderLayout.BookNumber, FileComparisonMode.Quick },
        { "missing", FolderLayout.BookNumber, FileComparisonMode.Full },
        { "missing", FolderLayout.SeriesTitle, FileComparisonMode.Quick },
        { "pdf missing", FolderLayout.BookNumber, FileComparisonMode.Quick },
        { "pdf missing", FolderLayout.BookNumber, FileComparisonMode.Full }
    };

    /// <summary>
    /// Version 3.1.2 put every book with one number in one folder. When the first sort since only gets to one of them,
    /// the folder is on record as that one's, and the others are still in it.
    /// </summary>
    [Theory]
    [MemberData(nameof(SortsThatPassABookOver))]
    public async Task Upgrade_moves_a_book_out_of_a_shared_folder_that_an_earlier_sort_gave_to_another(string trigger, FolderLayout layout, FileComparisonMode mode)
    {
        using var workspace = new TempWorkspace();
        foreach (var name in new[] { "Alpha.m4b", "Beta.m4b", "Beta.pdf", "Gamma.m4b", "Gamma (2).m4b" })
        {
            workspace.WriteDestinationFile($"An Author/Saga/Book 1/{name}", name);
        }

        // Named like a book, or by a person: neither is a book's download.
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta (2).m4b", "a person's own");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Notes.pdf", "a person's own notes");
        var downloads = new[] { ("a.m4b", "Alpha.m4b"), ("b.m4b", "Beta.m4b"), ("b.pdf", "Beta.pdf"), ("c.m4b", "Gamma (2).m4b") };
        foreach (var (file, content) in downloads)
        {
            workspace.WriteSourceFile(file, content);
        }

        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Alpha", filename: "a", asin: "A1", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Beta", filename: "b", asin: "B1", pdf: "b.pdf", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Gamma", filename: "c", asin: "C1", seriesName: "Saga", seriesSequence: "1")
        ];
        string[] inTheWay = ["An Author/Saga/Book 1 (2)", "An Author/Saga/Book 1 (3)"];
        switch (trigger)
        {
            case "failed":
                // As where the folder may not be written in.
                Array.ForEach(inTheWay, name => workspace.WriteDestinationFile(name, "in the way"));
                break;
            case "missing":
                Array.ForEach(["b.m4b", "b.pdf", "c.m4b"], name => File.Delete(Path.Combine(workspace.Source, name)));
                break;
            default:
                File.Delete(Path.Combine(workspace.Source, "b.pdf"));
                break;
        }

        var first = await Sort(workspace, new SortOptions(), books);
        Assert.Equal(trigger == "failed" ? 2 : 0, first.Counts.Failed);
        foreach (var name in inTheWay.Where(_ => trigger == "failed"))
        {
            File.Delete(Path.Combine(workspace.Destination, name));
        }

        foreach (var (file, content) in downloads)
        {
            workspace.WriteSourceFile(file, content);
        }

        var options = new SortOptions { Layout = layout, ComparisonMode = mode };
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books, options);
        var second = await Sort(workspace, options, books);

        Assert.Equal((0, 0), (second.Counts.New, second.Counts.Failed));
        Assert.Equal((second.Counts, 0), (preview.Counts, preview.BytesToCopy));
        Assert.Equal(second.Problems, preview.Problems);
        var files = workspace.DestinationFiles().Select(file => ReadDestination(workspace, file)).ToList();
        Assert.Equal(7, files.Count);
        Assert.Equal(7, files.Distinct().Count());
        Assert.Equal("a person's own", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Beta (2).m4b"));
        Assert.Equal("a person's own notes", ReadDestination(workspace, "An Author", "Saga", "Book 1", "Notes.pdf"));
        var third = await Sort(workspace, options, books);
        Assert.Equal(SortCounts.Empty with { UpToDate = 3 }, third.Counts);
        if (layout == FolderLayout.BookNumber)
        {
            // Of the files that stay only the one named just like a book is told of, once that book has its copy.
            var problem = Assert.Single(third.Problems);
            Assert.Contains($"Left \"{Path.Combine("An Author", "Saga", "Book 1", "Gamma.m4b")}\" in the folder of another book", problem.Message);
            Assert.Equal(trigger == "pdf missing" ? [problem] : [], second.Problems);
        }
    }

    [Fact]
    public async Task A_second_copy_an_earlier_version_left_in_another_books_folder_is_named_until_it_is_gone()
    {
        // As after 3.1.2 and then 3.1.4, whose first sort failed for Beta.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "alpha");
        workspace.WriteSourceFile("b.m4b", "beta");
        workspace.WriteSourceFile("b.pdf", "beta-pdf");
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Alpha", filename: "a", asin: "A1", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Beta", filename: "b", asin: "B1", pdf: "b.pdf", seriesName: "Saga", seriesSequence: "1")
        ];
        await Sort(workspace, books);
        var copy = workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta.m4b", "beta");
        var pdf = workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta.pdf", "beta-pdf");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta (2).m4b", "a person's own");

        var summary = await Sort(workspace, books);

        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, summary.Counts);
        var problem = Assert.Single(summary.Problems);
        Assert.Equal((SortProblemKind.Warning, "Beta — An Author"), (problem.Kind, problem.Book));
        Assert.Contains(Path.Combine("An Author", "Saga", "Book 1", "Beta.m4b"), problem.Message);
        Assert.Contains(Path.Combine("An Author", "Saga", "Book 1", "Beta.pdf"), problem.Message);
        Assert.DoesNotContain("Beta (2)", problem.Message);

        // Also once it is no longer like the download. A missing book's file is never offered for deletion.
        workspace.WriteSourceFile("b.m4b", "beta, downloaded again");
        workspace.WriteSourceFile("b.pdf", "beta-pdf, downloaded again");
        books = [.. books, TempWorkspace.Book(title: "Beta", filename: "gone", asin: "B2")];
        var updated = await Sort(workspace, books);
        Assert.Equal((1, problem), (updated.Counts.Updated, Assert.Single(updated.Problems, found => found.Kind == SortProblemKind.Warning)));
        books[2] = TempWorkspace.Book(title: "Beta", filename: "gone", asin: "B2", seriesName: "Saga", seriesSequence: "1");
        Assert.DoesNotContain((await Sort(workspace, books)).Problems, found => found.Kind == SortProblemKind.Warning);
        books = books[..2];

        File.Delete(copy);
        File.Delete(pdf);
        Assert.Empty((await Sort(workspace, books)).Problems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_copy_in_another_books_folder_is_never_called_the_same_as_the_download(bool isMissingAtFirst)
    {
        // As 3.1.2 left two books with one number, the second changed since where the quick check does not look.
        using var workspace = new TempWorkspace();
        var (download, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", "alpha");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Alpha.m4b", "alpha");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta.m4b", edited);
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Beta.pdf", edited);
        OpenAudible[] books =
        [
            TempWorkspace.Book(title: "Alpha", filename: "a", asin: "A1", seriesName: "Saga", seriesSequence: "1"),
            TempWorkspace.Book(title: "Beta", filename: "b", asin: "B1", pdf: "b.pdf", seriesName: "Saga", seriesSequence: "1")
        ];
        if (isMissingAtFirst)
        {
            await Sort(workspace, books);
        }

        workspace.WriteSourceFile("b.m4b", download);
        workspace.WriteSourceFile("b.pdf", download);
        var full = new SortOptions { ComparisonMode = FileComparisonMode.Full };
        Assert.Contains("differs from the download", Assert.Single((await Sort(workspace, full, books)).Problems).Message);

        foreach (var options in new[] { new SortOptions(), full })
        {
            var message = Assert.Single((await Sort(workspace, options, books)).Problems).Message;
            Assert.Contains(Path.Combine("Book 1", "Beta.m4b"), message);
            Assert.Contains(Path.Combine("Book 1", "Beta.pdf"), message);
            Assert.DoesNotContain("the same", message);
            Assert.DoesNotContain("second copy", message);
            Assert.Contains("that you did not change", message);
        }

        Assert.Equal((edited, edited), (ReadDestination(workspace, "An Author", "Saga", "Book 1", "Beta.m4b"), ReadDestination(workspace, "An Author", "Saga", "Book 1", "Beta.pdf")));
    }

    [Theory]
    [InlineData(FolderLayout.BookNumberTitle, "An Author", "An Author/Saga/Book 1 - Gamma")]
    [InlineData(FolderLayout.AuthorTitle, "An Author", "An Author/Gamma")]
    [InlineData(FolderLayout.BookNumber, "Another Author", "Another Author/Saga/Book 1")]
    public async Task A_pdf_left_off_the_record_moves_out_of_the_books_folder_with_it(FolderLayout layout, string author, string folder)
    {
        // As 3.1.2 left the book. The first sort since does not find the PDF's download, so only the audio goes on record.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("g.m4b", "gamma");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Gamma.m4b", "gamma");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Gamma.pdf", "gamma-pdf");
        await Sort(workspace, TempWorkspace.Book(title: "Gamma", filename: "g", asin: "G1", pdf: "g.pdf", seriesName: "Saga", seriesSequence: "1"));
        workspace.WriteSourceFile("g.pdf", "gamma-pdf");
        var book = TempWorkspace.Book(title: "Gamma", author: author, filename: "g", asin: "G1", pdf: "g.pdf", seriesName: "Saga", seriesSequence: "1");

        var options = new SortOptions { Layout = layout };
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book], options);
        var summary = await Sort(workspace, options, book);

        Assert.Equal([$"{folder}/Gamma.m4b", $"{folder}/Gamma.pdf"], workspace.DestinationFiles());
        Assert.Equal((SortCounts.Empty with { Moved = 1 }, 0), (summary.Counts, summary.ProblemCount));
        Assert.Equal((summary.Counts, 0), (preview.Counts, preview.BytesToCopy));
    }

    [Fact]
    public async Task A_pdf_that_cannot_be_compared_is_not_called_nobodys_when_its_book_moves_out()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("g.m4b", "gamma");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Gamma.m4b", "gamma");
        workspace.WriteDestinationFile("An Author/Saga/Book 1/Gamma.pdf", "gamma-pdf");
        var book = TempWorkspace.Book(title: "Gamma", filename: "g", asin: "G1", seriesName: "Saga", seriesSequence: "1");
        await Sort(workspace, book);

        var summary = await Sort(workspace, new SortOptions { Layout = FolderLayout.BookNumberTitle }, book);

        Assert.Contains("the source folder has no PDF of that book", Assert.Single(summary.Problems).Message);
    }

    /// <summary>Cancels as soon as the first book is done (not at the report made when the run starts).</summary>
    private sealed class CancelOnFirstReport(CancellationTokenSource cancellation) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value)
        {
            if (value.CurrentBook > 0)
            {
                cancellation.Cancel();
            }
        }
    }

    /// <summary>Reports on the calling thread, in the order the sorter made the reports.</summary>
    private sealed class InlineProgress(Action<SortProgressInfo> handler) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => handler(value);
    }

    private static string ReadDestination(TempWorkspace workspace, params string[] parts)
    {
        return File.ReadAllText(Path.Combine([workspace.Destination, .. parts]));
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace, params OpenAudible[] books)
    {
        return Sort(workspace, progress: null, books);
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace, SortOptions options, params OpenAudible[] books)
    {
        return new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [.. books], options);
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace, IProgress<SortProgressInfo>? progress, params OpenAudible[] books)
    {
        return new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [.. books], progress: progress);
    }

    /// <summary>
    /// <see cref="Progress{T}"/> dispatches on the thread pool, so the last report can arrive
    /// just after the sort returns.
    /// </summary>
    private static async Task WaitForAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail("Timed out waiting for the expected progress report.");
    }
}
