using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// What a sort may never do to a file a person put in the library or changed there, nor to the source, however
/// unlucky the moment. <see cref="NoDataLossPropertyTests"/> looks for more of them at random; these name the
/// cases worth being able to read, and those that need a disk or a moment of their own.
/// </summary>
public class DataSafetyTests
{
    private static readonly OpenAudible BookA = TempWorkspace.Book("A", filename: "a", asin: "1");
    private static readonly OpenAudible BookB = TempWorkspace.Book("B", filename: "b", asin: "2");

    // ----- Changed while the sort runs -----------------------------------------------------------

    [Theory]
    [InlineData("A.m4b", FileComparisonMode.Quick)]
    [InlineData("A.m4b", FileComparisonMode.Full)]
    [InlineData("A.jpg", FileComparisonMode.Quick)]
    [InlineData("A.opf", FileComparisonMode.Quick)]
    public async Task A_file_edited_once_its_book_is_done_does_not_go_on_record_as_the_books(string name, FileComparisonMode mode)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        workspace.WriteSourceFile("a.jpg", "a-cover");
        workspace.WriteSourceFile("b.m4b", "b-book");
        var options = new SortOptions { MaxParallelism = 1, CopyCovers = true, WriteDetails = true, ComparisonMode = mode };
        await Sort(workspace, options, BookA);
        var file = InLibrary(workspace, "An Author", "A", name);

        // Book A is done, and book B still to come: the record is only saved after that.
        await Sort(workspace, options, new InlineProgress(report =>
        {
            if (report.Counts.Total == 1)
            {
                File.WriteAllText(file, "my edit");
            }
        }), BookA, BookB);
        await Sort(workspace, options, BookA, BookB);
        await Sort(workspace, options, BookA, BookB);

        Assert.Equal("my edit", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_put_in_place_while_the_copy_is_made_is_left_alone(bool replacesOldCopy)
    {
        using var workspace = new TempWorkspace();
        var file = InLibrary(workspace, "An Author", "A", "A.m4b");
        if (replacesOldCopy)
        {
            workspace.WriteSourceFile("a.m4b", "old download");
            await Sort(workspace, BookA);
        }

        // Big enough that the copy is still being made when the person's file arrives.
        using (var download = File.Create(Path.Combine(workspace.Source, "a.m4b")))
        {
            download.SetLength(256 << 20);
        }

        using var done = new CancellationTokenSource();
        var person = Task.Run(() =>
        {
            while (!done.IsCancellationRequested)
            {
                if (File.Exists(file + ".oabo-partial"))
                {
                    File.WriteAllText(file, "my file");
                    return true;
                }
            }

            return false;
        });
        var summary = await Sort(workspace, BookA);
        await done.CancelAsync();

        Assert.True(await person, "The copy was over before the person's file could be written.");
        Assert.Equal("my file", File.ReadAllText(file));
        Assert.Equal(SortCounts.Empty with { Failed = 1 }, summary.Counts);
        Assert.Contains(file, Assert.Single(summary.Problems).Message);
        Assert.Equal(["An Author/A/A.m4b"], workspace.DestinationFiles());
    }

    // ----- Edits the quick check cannot see ------------------------------------------------------

    [Theory]
    [InlineData(FileComparisonMode.Quick, false)]
    [InlineData(FileComparisonMode.Quick, true)]
    [InlineData(FileComparisonMode.Full, false)]
    [InlineData(FileComparisonMode.Full, true)]
    public async Task An_edit_the_samples_miss_is_not_replaced_by_a_new_download(FileComparisonMode mode, bool keepsTime)
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        var options = new SortOptions { MaxParallelism = 1, ComparisonMode = mode };
        await Sort(workspace, options, BookA);
        var file = InLibrary(workspace, "An Author", "A", "A.m4b");

        // A tag editor can be told to put the time back, so that alone must not vouch for the file.
        var written = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, edited);
        File.SetLastWriteTimeUtc(file, keepsTime ? written : written.AddHours(3).AddMinutes(4));

        await Sort(workspace, options, BookA);
        Assert.Equal(edited, File.ReadAllText(file));

        workspace.WriteSourceFile("a.m4b", "new download");
        for (var sort = 0; sort < 3; sort++)
        {
            var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [BookA], options);
            var summary = await Sort(workspace, options, BookA);

            Assert.Equal(edited, File.ReadAllText(file));
            Assert.Equal(SortCounts.Empty with { Failed = 1 }, summary.Counts);
            Assert.Equal(preview.Problems, summary.Problems);
            Assert.Contains("may have been changed", Assert.Single(summary.Problems).Message);
        }

        // Deleted by the person, as the message says, the new download takes its place.
        File.Delete(file);
        Assert.Equal(SortCounts.Empty with { New = 1 }, (await Sort(workspace, options, BookA)).Counts);
        Assert.Equal("new download", File.ReadAllText(file));
    }

    [Fact]
    public async Task An_edit_the_samples_miss_moves_with_the_book_and_is_still_not_replaced()
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        await Sort(workspace, BookA);
        File.WriteAllText(InLibrary(workspace, "An Author", "A", "A.m4b"), edited);
        workspace.WriteSourceFile("a.m4b", "new download");

        var renamed = TempWorkspace.Book("Renamed", filename: "a", asin: "1");
        await Sort(workspace, renamed);
        await Sort(workspace, renamed);

        Assert.Equal(["An Author/Renamed/Renamed.m4b"], workspace.DestinationFiles());
        Assert.Equal(edited, File.ReadAllText(InLibrary(workspace, "An Author", "Renamed", "Renamed.m4b")));
    }

    [Theory]
    [InlineData(FileComparisonMode.Quick)]
    [InlineData(FileComparisonMode.Full)]
    public async Task A_new_download_replaces_the_untouched_copy_recorded_by_an_earlier_version(FileComparisonMode mode)
    {
        using var workspace = new TempWorkspace();
        var (original, _) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        await Sort(workspace, BookA);
        workspace.ForgetHashesAndTimes();
        workspace.WriteSourceFile("a.m4b", "new download");

        var summary = await Sort(workspace, new SortOptions { ComparisonMode = mode }, BookA);

        Assert.Equal(SortCounts.Empty with { Updated = 1 }, summary.Counts);
        Assert.Equal(0, summary.ProblemCount);
        Assert.Equal("new download", File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.m4b")));
    }

    [Fact]
    public async Task An_edit_in_a_library_recorded_by_an_earlier_version_shows_when_the_download_only_differs_where_the_samples_miss()
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        await Sort(workspace, BookA);
        workspace.ForgetHashesAndTimes();
        var file = InLibrary(workspace, "An Author", "A", "A.m4b");
        File.WriteAllText(file, edited);

        var summary = await Sort(workspace, new SortOptions { ComparisonMode = FileComparisonMode.Full }, BookA);

        Assert.Equal(SortCounts.Empty with { Failed = 1 }, summary.Counts);
        Assert.Equal(edited, File.ReadAllText(file));
    }

    public static TheoryData<string, string, FileComparisonMode> SortsThatFindAnEdit()
    {
        var data = new TheoryData<string, string, FileComparisonMode>();
        foreach (var name in new[] { "A.m4b", "A.pdf", "A.jpg" })
        {
            // "3.1.4" kept a record with samples only, and "3.1.2" none at all.
            foreach (var sorts in new[] { "3.1.4 full", "3.1.4 quick full", "3.1.4 full quick", "3.1.2 full", "3.1.2 quick full", "3.1.2 full quick" })
            {
                data.Add(name, sorts, FileComparisonMode.Quick);
                data.Add(name, sorts, FileComparisonMode.Full);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SortsThatFindAnEdit))]
    public async Task An_edit_a_full_check_found_in_an_older_library_is_never_replaced(string name, string sorts, FileComparisonMode laterMode)
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        var download = "a" + Path.GetExtension(name);
        foreach (var file in new[] { "a.m4b", "a.pdf", "a.jpg" })
        {
            workspace.WriteSourceFile(file, original);
        }

        var book = TempWorkspace.Book("A", filename: "a", asin: "1", pdf: "a.pdf", seriesName: "Saga", seriesSequence: "1");
        await Sort(workspace, With(FileComparisonMode.Quick), book);
        var inLibrary = InLibrary(workspace, "An Author", "Saga", "Book 1", name);
        File.WriteAllText(inLibrary, edited);
        if (sorts.StartsWith("3.1.4", StringComparison.Ordinal))
        {
            workspace.ForgetHashesAndTimes();
        }
        else
        {
            File.Delete(InLibrary(workspace, LibraryManifest.FileName));
        }

        foreach (var sort in sorts.Split(' ').Skip(1))
        {
            var summary = await Sort(workspace, With(sort == "full" ? FileComparisonMode.Full : FileComparisonMode.Quick), book);
            if (sort == "full" && name != "A.jpg")
            {
                Assert.Contains(summary.Problems, problem => problem.Message.Contains($"{inLibrary} differs from the download"));
            }
        }

        workspace.WriteSourceFile(download, "new download");
        await Sort(workspace, With(laterMode), book);
        await Sort(workspace, With(laterMode), book);

        Assert.Equal(edited, File.ReadAllText(inLibrary));

        SortOptions With(FileComparisonMode mode) => new() { ComparisonMode = mode, CopyCovers = true };
    }

    [Fact]
    public async Task A_full_check_finds_the_edited_pdf_and_cover_of_a_book_whose_audio_was_edited_too()
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        string[] kinds = ["m4b", "pdf", "jpg"];
        var book = TempWorkspace.Book("A", filename: "a", asin: "1", pdf: "a.pdf");
        Array.ForEach(kinds, kind => workspace.WriteSourceFile($"a.{kind}", original));
        var quick = new SortOptions { CopyCovers = true };
        await Sort(workspace, quick, book);
        Array.ForEach(kinds, kind => File.WriteAllText(InLibrary(workspace, "An Author", "A", $"A.{kind}"), edited));
        workspace.ForgetHashesAndTimes();

        var full = await Sort(workspace, quick with { ComparisonMode = FileComparisonMode.Full }, book);
        Assert.Equal(SortCounts.Empty with { Failed = 1 }, full.Counts);
        Assert.Contains(InLibrary(workspace, "An Author", "A", "A.pdf"), Assert.Single(full.Problems).Message);

        // The person gives up their audio, as the message suggests, and OpenAudible downloads everything again.
        File.Delete(InLibrary(workspace, "An Author", "A", "A.m4b"));
        await Sort(workspace, quick, book);
        Array.ForEach(kinds, kind => workspace.WriteSourceFile($"a.{kind}", $"new {kind}"));
        await Sort(workspace, quick, book);

        Assert.Equal("new m4b", File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.m4b")));
        Assert.Equal(edited, File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.pdf")));
        Assert.Equal(edited, File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.jpg")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reissue_the_samples_miss_is_refused_with_the_reason_until_the_copy_is_known_whole(bool isSortedInFullFirst)
    {
        // Untouched, but nothing an earlier version put on record tells that from an edit where the samples do not look.
        using var workspace = new TempWorkspace();
        var (original, reissue) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        var full = new SortOptions { ComparisonMode = FileComparisonMode.Full };
        await Sort(workspace, BookA);
        workspace.ForgetHashesAndTimes();
        await Sort(workspace, isSortedInFullFirst ? full : new SortOptions(), BookA);
        workspace.WriteSourceFile("a.m4b", reissue);

        var summary = await Sort(workspace, full, BookA);

        Assert.Equal(isSortedInFullFirst ? SortCounts.Empty with { Updated = 1 } : SortCounts.Empty with { Failed = 1 }, summary.Counts);
        Assert.Equal(isSortedInFullFirst ? reissue : original, File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.m4b")));
        if (!isSortedInFullFirst)
        {
            var message = Assert.Single(summary.Problems).Message;
            Assert.Contains("may have been changed since it was put there", message);
            Assert.Contains("an earlier version put on record", message);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(60 * 60, true)]
    [InlineData(-7 * 60 * 60 + 1, true)]
    [InlineData(5 * 60 * 60 + 45 * 60, true)]
    [InlineData(10 * 60, false)]
    [InlineData(40 * 24 * 60 * 60, false)]
    public async Task Without_a_hash_the_time_a_file_was_written_shows_an_edit(int secondsLater, bool isReplaced)
    {
        // First sorted by an earlier version, and by this one since: only then is the time on record. A disk
        // that keeps local time, or another computer, may tell it an hour or a time zone off.
        using var workspace = new TempWorkspace();
        var (original, _) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("a.m4b", original);
        await Sort(workspace, BookA);
        workspace.ForgetHashesAndTimes();
        await Sort(workspace, BookA);

        var file = InLibrary(workspace, "An Author", "A", "A.m4b");
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddSeconds(secondsLater));
        workspace.WriteSourceFile("a.m4b", "new download");
        var summary = await Sort(workspace, BookA);

        Assert.Equal(isReplaced ? SortCounts.Empty with { Updated = 1 } : SortCounts.Empty with { Failed = 1 }, summary.Counts);
        Assert.Equal(isReplaced ? "new download" : original, File.ReadAllText(file));
    }

    // ----- A book known by its file name alone ---------------------------------------------------

    [Theory]
    [InlineData("Dune", "Other Person", null, "Other Person/Dune/Dune.m4b")]
    [InlineData("Another Book", "Frank Herbert", null, "Frank Herbert/Another Book/Another Book.m4b")]
    [InlineData("Another Book", "Frank Herbert", "Saga", "Frank Herbert/Saga/Book 1 (2)/Another Book.m4b")]
    public async Task Another_book_downloaded_under_a_file_name_that_was_used_before_gets_a_folder_of_its_own(
        string title, string author, string? series, string expected)
    {
        using var workspace = new TempWorkspace();
        OpenAudible Book(string bookTitle, string bookAuthor) =>
            TempWorkspace.Book(bookTitle, bookAuthor, "Dune", seriesName: series, seriesSequence: series is null ? null : "1");
        workspace.WriteSourceFile("Dune.m4b", "herbert");
        await Sort(workspace, Book("Dune", "Frank Herbert"));
        var first = Assert.Single(workspace.DestinationFiles());

        workspace.WriteSourceFile("Dune.m4b", "somebody else");
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [Book(title, author)]);
        var summary = await Sort(workspace, Book(title, author));

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("herbert", File.ReadAllText(InLibrary(workspace, first.Split('/'))));
        Assert.Equal("somebody else", File.ReadAllText(InLibrary(workspace, expected.Split('/'))));

        // Told once, in case it is the same book with a new title and a new download, and settled then.
        Assert.Contains("taken for another book", Assert.Single(summary.Problems).Message);
        Assert.Equal(summary.Problems, preview.Problems);
        var again = await Sort(workspace, Book(title, author));
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, again.Counts);
        Assert.Empty(again.Problems);

        // And a later download of the second book replaces its copy only.
        workspace.WriteSourceFile("Dune.m4b", "somebody else, remastered");
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, (await Sort(workspace, Book(title, author))).Counts);
        Assert.Equal("herbert", File.ReadAllText(InLibrary(workspace, first.Split('/'))));
    }

    [Fact]
    public async Task A_book_known_by_its_file_name_still_moves_and_gets_its_new_download()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Dune.m4b", "herbert");
        await Sort(workspace, TempWorkspace.Book("Dun", "Frank Herbert", "Dune"));

        // The title corrected, the same audio; then a new download under the same title.
        var corrected = TempWorkspace.Book("Dune", "Frank Herbert", "Dune");
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, (await Sort(workspace, corrected)).Counts);
        workspace.WriteSourceFile("Dune.m4b", "herbert, remastered");
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, (await Sort(workspace, corrected)).Counts);

        Assert.Equal(["Frank Herbert/Dune/Dune.m4b"], workspace.DestinationFiles());
    }

    [Theory]
    [InlineData("herbert", 0, 1)]
    [InlineData("herbert, remastered", 1, 0)]
    public async Task A_book_set_aside_for_another_with_its_file_name_is_found_again_when_it_comes_back(string download, int updated, int upToDate)
    {
        using var workspace = new TempWorkspace();
        var herbert = TempWorkspace.Book("Dune", "Frank Herbert", "Dune");
        var other = TempWorkspace.Book("Dune", "Other Person", "Dune");
        workspace.WriteSourceFile("Dune.m4b", "herbert");
        await Sort(workspace, herbert);
        workspace.WriteSourceFile("Dune.m4b", "somebody else");
        await Sort(workspace, other);

        workspace.WriteSourceFile("Dune.m4b", download);
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [herbert]);
        var summary = await Sort(workspace, herbert);

        Assert.Equal(["Frank Herbert/Dune/Dune.m4b", "Other Person/Dune/Dune.m4b"], workspace.DestinationFiles());
        Assert.Equal(download, File.ReadAllText(InLibrary(workspace, "Frank Herbert", "Dune", "Dune.m4b")));
        Assert.Equal(SortCounts.Empty with { Updated = updated, UpToDate = upToDate }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Empty(summary.Problems);

        // And the other one, set aside in turn, comes back as well.
        workspace.WriteSourceFile("Dune.m4b", "somebody else");
        Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, (await Sort(workspace, other)).Counts);
        Assert.Equal(2, workspace.DestinationFiles().Length);
    }

    // ----- Numbers and names an earlier version read otherwise -----------------------------------

    [Theory]
    [InlineData(".5", "5", "Book 0.5")]
    [InlineData("1,5", "1", "Book 1.5")]
    [InlineData("1 - 3", "1", "Book 1-3")]
    [InlineData("1\u20133", "1", "Book 1-3")]
    public async Task A_book_filed_by_the_number_an_earlier_version_read_is_moved_when_there_is_no_record(string sequence, string read, string expected)
    {
        using var workspace = new TempWorkspace();
        var (special, real) = (SagaBook("Special", sequence, "s"), SagaBook("Real", read, "r"));
        workspace.WriteSourceFile("s.m4b", "special");
        workspace.WriteSourceFile("s.pdf", "special-pdf");
        workspace.WriteSourceFile("r.m4b", "real");
        foreach (var (name, content) in new[] { ("Special.m4b", "special"), ("Special.pdf", "special-pdf"), ("Real.m4b", "real") })
        {
            workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", $"Book {read}", name), content);
        }

        var summary = await Sort(workspace, special, real);

        Assert.Equal(
            new[] { $"An Author/Saga/{expected}/Special.m4b", $"An Author/Saga/{expected}/Special.pdf", $"An Author/Saga/Book {read}/Real.m4b" }.Order(StringComparer.Ordinal),
            workspace.DestinationFiles());
        Assert.Equal(SortCounts.Empty with { Moved = 1, UpToDate = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
    }

    [Fact]
    public async Task An_older_copy_filed_by_the_number_an_earlier_version_read_is_named_in_the_problems()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("s.m4b", "special, remastered");
        var old = workspace.WriteDestinationFile(Path.Combine("An Author", "Saga", "Book 5", "Special.m4b"), "special");

        var summary = await Sort(workspace, SagaBook("Special", ".5", "s"));

        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("special", File.ReadAllText(old));
        Assert.Contains(Path.Combine("An Author", "Saga", "Book 5", "Special.m4b"), Assert.Single(summary.Problems).Message);
    }

    [Theory]
    [InlineData("20", null, null, "An Author", "An Author/2.0 (2)/20.m4b", "An Author/20/20.m4b")]
    [InlineData("20", null, null, "An Author", "An Author/2.0.m4b", "An Author/20/20.m4b")]
    [InlineData("A", "Saga 15", "1", "An Author", "An Author/Saga 1.5/Book 1 (2)/A.m4b", "An Author/Saga 15/Book 1/A.m4b")]
    [InlineData("A", null, null, "Studio 20", "Studio 2.0/A/A.m4b", "Studio 20/A/A.m4b")]
    public async Task A_book_filed_under_a_name_an_earlier_version_took_for_its_own_is_moved_when_there_is_no_record(
        string title, string? series, string? sequence, string author, string old, string expected)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        workspace.WriteDestinationFile(Path.Combine(old.Split('/')), "a-book");

        // What made the earlier version take the name: it is there still, and no one's to touch.
        var folder = old.Split('/')[..^1];
        var another = workspace.WriteDestinationFile(Path.Combine([.. folder, "Another", "Another.m4b"]), "another");

        var summary = await Sort(workspace, TempWorkspace.Book(title, author, "a", seriesName: series, seriesSequence: sequence));

        Assert.Equal("a-book", File.ReadAllText(InLibrary(workspace, expected.Split('/'))));
        Assert.Equal("another", File.ReadAllText(another));
        Assert.Equal(2, workspace.DestinationFiles().Length);
        Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
    }

    [Fact]
    public async Task A_recording_under_a_name_only_an_earlier_version_took_for_the_books_is_left_alone_without_a_word()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "fifteen");
        var other = workspace.WriteDestinationFile(Path.Combine("An Author", "Vol. 1.5", "Vol. 1.5.m4b"), "one and a half");

        var summary = await Sort(workspace, TempWorkspace.Book("Vol. 15", filename: "a"));

        Assert.Equal(["An Author/Vol. 1.5/Vol. 1.5.m4b", "An Author/Vol. 15/Vol. 15.m4b"], workspace.DestinationFiles());
        Assert.Equal("one and a half", File.ReadAllText(other));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Empty(summary.Problems);
    }

    // ----- A source folder in the destination ----------------------------------------------------

    [Theory]
    [InlineData("An Author", FolderLayout.BookNumber, 2)]
    [InlineData("An Author", FolderLayout.AuthorTitle, 2)]
    [InlineData("An Author/A", FolderLayout.BookNumber, 1)]
    [InlineData("An Author/Saga", FolderLayout.BookNumber, 2)]
    [InlineData("An Author/Saga/Book 1", FolderLayout.SeriesTitle, 2)]
    [InlineData("an author", FolderLayout.BookNumber, 2)]
    public async Task The_source_is_only_read_when_it_is_a_folder_the_books_are_filed_in(string source, FolderLayout layout, int copied)
    {
        // In "An Author/A" the download of A lies just where it belongs, so nothing is left to do for it.
        using var workspace = new TempWorkspace();
        var folder = Directory.CreateDirectory(InLibrary(workspace, source.Split('/'))).FullName;
        foreach (var (name, content) in new[] { ("a.m4b", "a-book"), ("a.pdf", "a-pdf"), ("a.jpg", "a-cover"), ("Saga One.m4b", "saga-1"), ("left.m4b", "not in the export") })
        {
            File.WriteAllText(Path.Combine(folder, name), content);
        }

        var before = Contents(folder);
        var options = new SortOptions { Layout = layout, CopyCovers = true };
        var saga = TempWorkspace.Book("Saga One", filename: "Saga One", seriesName: "Saga", seriesSequence: "1", asin: "2");
        for (var sort = 0; sort < 2; sort++)
        {
            var preview = await new FileSorter().PreviewAsync(folder, workspace.Destination, [BookA, saga], options);
            var summary = await new FileSorter().SortAudioFiles(folder, workspace.Destination, [BookA, saga], options);

            Assert.Equal(before, Contents(folder).Where(file => before.ContainsKey(file.Key)));
            Assert.Equal(SortCounts.Empty with { New = sort == 0 ? copied : 0, UpToDate = sort == 0 ? 2 - copied : 2 }, summary.Counts);
            Assert.Equal(summary.Counts, preview.Counts);

            // Nor is the person told that a download is an old copy to delete.
            Assert.Empty(summary.Problems);
        }
    }

    [Fact]
    public async Task The_source_is_only_read_when_a_link_leads_to_it()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Links need a right there that a test run may not have.
        }

        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        Directory.CreateSymbolicLink(InLibrary(workspace, "An Author"), workspace.Source);

        var summary = await Sort(workspace, BookA);

        Assert.Equal("a-book", File.ReadAllText(Path.Combine(workspace.Source, "a.m4b")));
        Assert.Equal(SortCounts.Empty with { New = 1 }, summary.Counts);
        Assert.Equal("a-book", File.ReadAllText(InLibrary(workspace, "An Author", "A", "A.m4b")));
    }

    // ----- Disks that do what they like ----------------------------------------------------------

    [Fact]
    public async Task A_book_is_not_left_behind_in_its_own_folder_when_the_disk_spells_the_accent_apart()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Links need a right there that a test run may not have.
        }

        // As on the Mac's HFS+: made under the composed name, listed under the decomposed one, there under both.
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        var (composed, decomposed) = ("Jos\u00e9", "Jose\u0301");
        var book = TempWorkspace.Book("A", composed, "a", asin: "1");
        await Sort(workspace, book);
        Directory.Move(InLibrary(workspace, composed), InLibrary(workspace, decomposed));
        Directory.CreateSymbolicLink(InLibrary(workspace, composed), decomposed);

        for (var sort = 0; sort < 2; sort++)
        {
            var summary = await Sort(workspace, book);

            Assert.Empty(summary.Problems);
            Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
        }

        var onRecord = Assert.Single(LibraryManifest.Load(workspace.Destination).Books);
        Assert.Equal("1", onRecord.Key);
    }

    [Fact]
    public async Task A_sort_stops_when_the_drive_goes_and_leaves_nothing_in_the_folder_it_was_mounted_on()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // The folder cannot be moved away there while the sort holds its lock in it.
        }

        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        workspace.WriteSourceFile("b.m4b", "b-book");
        var drive = workspace.Destination + "-drive";

        var options = new SortOptions { MaxParallelism = 1 };
        var stopped = await Assert.ThrowsAsync<SortPathException>(() => Sort(workspace, options, new InlineProgress(report =>
        {
            if (report.Counts.Total == 1)
            {
                Directory.Move(workspace.Destination, drive);
                Directory.CreateDirectory(workspace.Destination);
            }
        }), BookA, BookB));

        Assert.Equal(SortPathProblemCode.DestinationUnmounted, stopped.Problem.Code);
        Assert.Empty(Directory.GetFileSystemEntries(workspace.Destination));
        Assert.Equal(SortPathProblemCode.DestinationUnmounted, SortPathValidator.InspectMarker(workspace.Destination)?.Code);

        // Connected again, the sort goes on from where it was.
        Directory.Delete(workspace.Destination);
        Directory.Move(drive, workspace.Destination);
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, (await Sort(workspace, BookA, BookB)).Counts);
    }

    [Fact]
    public async Task A_drive_that_goes_after_the_last_book_is_not_given_a_record_either()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // As above.
        }

        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");

        await Assert.ThrowsAsync<SortPathException>(() => Sort(workspace, new SortOptions(), new InlineProgress(report =>
        {
            if (report.Counts.Total == 1)
            {
                Directory.Move(workspace.Destination, workspace.Destination + "-drive");
                Directory.CreateDirectory(workspace.Destination);
            }
        }), BookA));

        Assert.Empty(Directory.GetFileSystemEntries(workspace.Destination));
    }

    [Fact]
    public async Task A_book_that_moves_to_another_disk_is_there_whole_or_not_at_all()
    {
        const string otherDisk = "/dev/shm";
        if (!Directory.Exists(otherDisk) || !TryFindDirectoryOn(otherDisk, out var folder))
        {
            return; // Only Linux has a second file system anyone can write to.
        }

        using var workspace = new TempWorkspace();
        try
        {
            workspace.WriteSourceFile("a.m4b", "a-book");
            await Sort(workspace, TempWorkspace.Book("A", "One", "a", asin: "1"));
            var from = InLibrary(workspace, "One", "A", "A.m4b");
            var written = File.GetLastWriteTimeUtc(from);
            Directory.CreateSymbolicLink(InLibrary(workspace, "Two"), folder);
            var moved = TempWorkspace.Book("A", "Two", "a", asin: "1");

            // Nothing can be written under the temporary name, as when the disk is full.
            var blocked = Directory.CreateDirectory(Path.Combine(folder, "A", "A.m4b.oabo-partial")).FullName;
            var failed = await Sort(workspace, moved);
            Assert.Equal(SortCounts.Empty with { Failed = 1 }, failed.Counts);
            Assert.Equal("a-book", File.ReadAllText(from));
            Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));

            Directory.Delete(blocked);
            var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [moved]);
            var summary = await Sort(workspace, moved);
            Assert.Equal(SortCounts.Empty with { Moved = 1 }, summary.Counts);
            Assert.Equal(summary.Counts, preview.Counts);
            Assert.Empty(summary.Problems);

            var to = Path.Combine(folder, "A", "A.m4b");
            Assert.Equal([to], Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
            Assert.Equal("a-book", File.ReadAllText(to));
            Assert.True((File.GetLastWriteTimeUtc(to) - written).Duration() < TimeSpan.FromSeconds(1));
            Assert.False(Directory.Exists(InLibrary(workspace, "One")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_book_canceled_on_its_way_to_another_disk_takes_its_pdf_along()
    {
        const string otherDisk = "/dev/shm";
        if (!Directory.Exists(otherDisk) || !TryFindDirectoryOn(otherDisk, out var folder))
        {
            return; // Only Linux has a second file system anyone can write to.
        }

        using var workspace = new TempWorkspace();
        try
        {
            // The PDF is no longer in the source, and big enough that it is still being moved when the person cancels.
            workspace.WriteSourceFile("a.m4b", "a-book");
            using (var pdf = File.Create(Path.Combine(workspace.Source, "a.pdf")))
            {
                pdf.SetLength(64 << 20);
            }

            await Sort(workspace, TempWorkspace.Book("A", "One", "a", asin: "1"));
            File.Delete(Path.Combine(workspace.Source, "a.pdf"));
            Directory.CreateSymbolicLink(InLibrary(workspace, "Two"), folder);
            var moved = TempWorkspace.Book("A", "Two", "a", asin: "1");

            using var cancellation = new CancellationTokenSource();
            var sort = Task.Run(() => new FileSorter().SortAudioFiles(
                workspace.Source, workspace.Destination, [moved], cancellationToken: cancellation.Token));
            while (!File.Exists(Path.Combine(folder, "A", "A.m4b")) && !sort.IsCompleted)
            {
            }

            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sort);

            Assert.Equal(["A.m4b", "A.pdf"], Directory.GetFiles(Path.Combine(folder, "A")).Select(Path.GetFileName).Order());
            Assert.Equal(["A.m4b", "A.pdf"], Assert.Single(LibraryManifest.Load(workspace.Destination).Books).Value.Files.Order());
            var summary = await Sort(workspace, moved);
            Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, summary.Counts);
            Assert.Empty(summary.Problems);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---------------------------------------------------------------------------------------------

    private static OpenAudible SagaBook(string title, string sequence, string filename) =>
        TempWorkspace.Book(title, filename: filename, seriesName: "Saga", seriesSequence: sequence);

    private static bool TryFindDirectoryOn(string disk, out string folder)
    {
        folder = Path.Combine(disk, $"oabo-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Dictionary<string, string> Contents(string folder) =>
        Directory.GetFiles(folder).Order(StringComparer.Ordinal).ToDictionary(file => file, File.ReadAllText);

    private static string InLibrary(TempWorkspace workspace, params string[] parts) => Path.Combine([workspace.Destination, .. parts]);

    private static Task<SortSummary> Sort(TempWorkspace workspace, params OpenAudible[] books) => Sort(workspace, new SortOptions(), books);

    private static Task<SortSummary> Sort(TempWorkspace workspace, SortOptions options, params OpenAudible[] books) => Sort(workspace, options, null, books);

    private static Task<SortSummary> Sort(TempWorkspace workspace, SortOptions options, IProgress<SortProgressInfo>? progress, params OpenAudible[] books) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options, progress);

    private sealed class InlineProgress(Action<SortProgressInfo> handler) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => handler(value);
    }
}
