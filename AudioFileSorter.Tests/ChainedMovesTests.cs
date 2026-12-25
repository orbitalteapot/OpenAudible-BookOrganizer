using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// A series that is numbered anew: each book moves into the folder another one leaves, and gets a new download too. What may
/// happen to one of them on the way, or to the whole sort, and what then becomes of the others.
/// </summary>
public class ChainedMovesTests
{
    private static readonly SortOptions Options = new() { MaxParallelism = 1, CopyCovers = true, WriteDetails = true };

    // ----- One book cannot move -------------------------------------------------------------------

    [Fact]
    public async Task A_book_is_updated_and_moved_into_the_folder_of_one_that_is_too()
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 2));
        var books = new[] { Book(workspace, "one", 2, "new"), Book(workspace, "two", 3, "new"), Book(workspace, "prequel", 1) };

        var preview = await PreviewAsync(workspace, books);
        var summary = await SortAsync(workspace, books);

        Assert.Equal(SortCounts.Empty with { New = 1, Updated = 2 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Empty(summary.Problems.Concat(preview.Problems));
        AssertInPlace(workspace, ("prequel", 1, "old"), ("one", 2, "new"), ("two", 3, "new"));
    }

    [Theory]
    [InlineData("destination/An Author/Saga/Book 2/Foo.m4b")]
    [InlineData("source/two.m4b")]
    public async Task When_a_book_cannot_leave_its_folder_those_waiting_for_it_stay_whole_in_theirs(string unreadable)
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 2));
        var before = Contents(workspace);
        var folders = workspace.DestinationDirectories();
        var books = new[] { Book(workspace, "one", 2, "new"), Book(workspace, "two", 3, "new"), Book(workspace, "prequel", 1) };

        SortPreview preview;
        SortSummary summary;
        using (new FileStream(Path.Combine(workspace.Root, unreadable), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            preview = await PreviewAsync(workspace, books);
            summary = await SortAsync(workspace, books);
        }

        Assert.Equal(SortCounts.Empty with { Failed = 3 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal(summary.Problems.OrderBy(problem => problem.Book), preview.Problems.OrderBy(problem => problem.Book));
        Assert.Equal(2, summary.Problems.Count(problem => problem.Message.StartsWith("Not sorted yet: its folder", StringComparison.Ordinal)));

        Assert.Equal(before, Contents(workspace));
        Assert.Equal(folders, workspace.DestinationDirectories());

        Assert.Equal(0, (await SortAsync(workspace, books)).ProblemCount);
        AssertInPlace(workspace, ("prequel", 1, "old"), ("one", 2, "new"), ("two", 3, "new"));
    }

    [Fact]
    public async Task A_book_that_moves_back_as_its_audio_cannot_be_moved_keeps_its_folder()
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 2));
        var before = workspace.DestinationFiles();
        var books = new[] { Book(workspace, "one", 2, "new"), Book(workspace, "two", 3, "new") };

        // Put in the way of the audio only, once the sort has begun: until then it could still be planned for.
        var obstacle = Path.Combine(workspace.Destination, "An Author", "Saga", "Book 3", "Foo.m4b");
        var summary = await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, books, Options, new AtStart(() => Directory.CreateDirectory(obstacle)));

        Assert.Equal(SortCounts.Empty with { Failed = 2 }, summary.Counts);
        Assert.Equal(before, workspace.DestinationFiles());
        Assert.Equal("one, old", Contents(workspace)["An Author/Saga/Book 1/Foo.m4b"]);
        Assert.Equal("two, new", Contents(workspace)["An Author/Saga/Book 2/Foo.m4b"]);

        Directory.Delete(Path.GetDirectoryName(obstacle)!, recursive: true);
        Assert.Equal(0, (await SortAsync(workspace, books)).ProblemCount);
        AssertInPlace(workspace, ("one", 2, "new"), ("two", 3, "new"));
    }

    [Fact]
    public async Task A_folder_left_by_one_book_goes_when_the_next_cannot_be_copied_into_it()
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1));
        var books = new[] { Book(workspace, "one", 2), Book(workspace, "prequel", 1) };

        SortSummary summary;
        using (new FileStream(Path.Combine(workspace.Source, "prequel.m4b"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            summary = await SortAsync(workspace, books);
        }

        Assert.Equal(SortCounts.Empty with { Updated = 1, Failed = 1 }, summary.Counts);
        Assert.Equal(["An Author", "An Author/Saga", "An Author/Saga/Book 2"], workspace.DestinationDirectories());
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, (await SortAsync(workspace, books)).Counts);
        AssertInPlace(workspace, ("prequel", 1, "old"), ("one", 2, "old"));
    }

    [Fact]
    public async Task An_older_format_goes_along_before_the_next_book_takes_the_folder()
    {
        using var workspace = new TempWorkspace();
        var one = Book(workspace, "one", 1);
        one.M4B = null;
        one.MP3 = "Yes";
        File.Move(Path.Combine(workspace.Source, "one.m4b"), Path.Combine(workspace.Source, "one.mp3"));
        await SortAsync(workspace, one);
        File.Delete(Path.Combine(workspace.Source, "one.mp3"));
        var books = new[] { Book(workspace, "one", 2, "new"), Book(workspace, "prequel", 1) };

        var preview = await PreviewAsync(workspace, books);
        var summary = await SortAsync(workspace, books);

        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Equal(summary.Problems, preview.Problems);
        Assert.Contains($"\"{Path.Combine("An Author", "Saga", "Book 2", "Foo.mp3")}\", stays beside the new \"Foo.m4b\"", Assert.Single(summary.Problems).Message);
        Assert.Equal("one, old", Contents(workspace)["An Author/Saga/Book 2/Foo.mp3"]);
        Assert.Equal("one, new", Contents(workspace)["An Author/Saga/Book 2/Foo.m4b"]);
        Assert.Equal("prequel, old", Contents(workspace)["An Author/Saga/Book 1/Foo.m4b"]);
        Assert.Equal(SortCounts.Empty with { UpToDate = 2 }, (await SortAsync(workspace, books)).Counts);
    }

    // ----- The sort is stopped --------------------------------------------------------------------

    [Fact]
    public async Task A_sort_canceled_between_two_such_books_is_carried_on_by_the_next()
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 2));
        var books = new[] { Book(workspace, "one", 2, "new"), Book(workspace, "two", 3, "new"), Book(workspace, "prequel", 1) };

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, books, Options, new CancelOnceDone(1, cancellation), cancellation.Token));

        // Book 2 is free, and the record has each book where it is.
        AssertInPlace(workspace, ("one", 1, "old"), ("two", 3, "new"));

        Assert.Equal(SortCounts.Empty with { New = 1, Updated = 1, UpToDate = 1 }, (await SortAsync(workspace, books)).Counts);
        AssertInPlace(workspace, ("prequel", 1, "old"), ("one", 2, "new"), ("two", 3, "new"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whenever_the_sort_is_killed_the_next_has_every_book_in_the_folder_of_its_number(bool toAnotherDisk)
    {
        await KillAtEveryStepAsync(
            toAnotherDisk,
            workspace => [Book(workspace, "one", 1), Book(workspace, "two", 2)],
            workspace => [Book(workspace, "one", 2, "new"), Book(workspace, "two", 3, "new"), Book(workspace, "prequel", 1)],
            workspace => AssertInPlace(workspace, ("prequel", 1, "old"), ("one", 2, "new"), ("two", 3, "new")));
    }

    [Fact]
    public async Task Whenever_the_sort_is_killed_books_that_share_a_number_are_there_once()
    {
        var step = 1;
        for (var wasKilled = true; wasKilled; step++)
        {
            using var workspace = new TempWorkspace();
            await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 2), Book(workspace, "three", 3));
            OpenAudible[] books = [Book(workspace, "one", 2), Book(workspace, "two", 1), Book(workspace, "three", 1)];
            var kill = new Kill(step, toAnotherDisk: true);
            await kill.SortAsync(workspace, books, Options);
            wasKilled = kill.Happened;

            // Books that swap numbers need a second sort.
            var summary = await SortAsync(workspace, books);
            await SortAsync(workspace, books);

            Assert.Empty(summary.Problems);
            var files = workspace.DestinationFiles().ToList();
            Assert.Contains("An Author/Saga/Book 1/Foo.m4b", files);
            Assert.Contains("An Author/Saga/Book 2/Foo.m4b", files);
            Assert.Equal(12, files.Count);
        }

        Assert.True(step > 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whenever_the_sort_that_takes_the_2_off_a_folder_is_killed_the_next_does(bool toAnotherDisk)
    {
        await KillAtEveryStepAsync(
            toAnotherDisk,
            workspace => [Book(workspace, "one", 1), Book(workspace, "two", 1)],
            workspace => [Book(workspace, "two", 1, "new")],
            workspace => AssertInPlace(workspace, ("two", 1, "new")),
            change: workspace => Directory.Delete(Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1"), recursive: true));
    }

    [Fact]
    public async Task A_book_of_which_only_the_cover_is_left_does_not_go_back_to_its_2()
    {
        using var workspace = new TempWorkspace();
        await SortAsync(workspace, Book(workspace, "one", 1), Book(workspace, "two", 1));
        Directory.Delete(Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1"), recursive: true);
        foreach (var file in new[] { "Foo.m4b", "Foo.pdf" })
        {
            File.Delete(Path.Combine(workspace.Destination, "An Author", "Saga", "Book 1 (2)", file));
        }

        await SortAsync(workspace, Book(workspace, "two", 1));

        AssertInPlace(workspace, ("two", 1, "old"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_under_another_asin_is_found_again_whenever_the_sort_is_killed(bool toAnotherDisk)
    {
        await KillAtEveryStepAsync(
            toAnotherDisk,
            workspace => [Book(workspace, "one", 1)],
            workspace =>
            {
                var book = Book(workspace, "one", 2);
                book.ASIN = "another";
                workspace.WriteSourceFile("one.jpg", "one, new cover");
                return [book];
            },
            workspace => AssertInPlace(workspace, ("one", 2, "old")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_named_like_its_series_gets_the_folder_of_that_whenever_the_sort_is_killed(bool toAnotherDisk)
    {
        await KillAtEveryStepAsync(
            toAnotherDisk,
            NamedLikeIt,
            NamedLikeIt,
            workspace => Assert.Equal(
                ["An Author/Saga/Saga.jpg", "An Author/Saga/Saga.m4b", "An Author/Saga/Saga.opf", "An Author/Saga/Saga.pdf"], workspace.DestinationFiles()),
            Options with { Layout = FolderLayout.AuthorTitle });

        static OpenAudible[] NamedLikeIt(TempWorkspace workspace)
        {
            var book = Book(workspace, "one", 1);
            book.Title = "Saga";
            return [book];
        }
    }

    /// <summary>
    /// With covers and details turned off since, and an audio file in a format of before, the source has nothing to tell those files by.
    /// The sort after the killed one is killed too, or canceled, before a last one carries on and the series is numbered anew again.
    /// </summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 5)]
    public async Task What_the_source_has_nothing_of_still_goes_along_after_a_sort_was_killed(bool toAnotherDisk, int secondStep)
    {
        var off = Options with { CopyCovers = false, WriteDetails = false };
        string[] names = ["one", "two", "three"];
        var step = 1;
        for (var wasKilled = true; wasKilled; step++)
        {
            using var workspace = new TempWorkspace();
            File.WriteAllText(Path.Combine(workspace.Source, "two.mp3"), "two, older format");
            var first = Numbered(workspace, 1);
            (first[1].M4B, first[1].MP3) = (null, "Yes");
            File.Delete(Path.Combine(workspace.Source, "two.m4b"));
            await SortAsync(workspace, first);
            File.Delete(Path.Combine(workspace.Source, "two.mp3"));
            await SortAsync(workspace, Numbered(workspace, 1));

            var kill = new Kill(step, toAnotherDisk);
            await kill.SortAsync(workspace, Numbered(workspace, 2), off);
            wasKilled = kill.Happened;
            if (secondStep > 0)
            {
                await new Kill(secondStep).SortAsync(workspace, Numbered(workspace, 2), off);
            }

            await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, Numbered(workspace, 2), off);
            AssertAllInPlace(2);
            var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, Numbered(workspace, 3), off);
            Assert.Empty(summary.Problems);
            AssertAllInPlace(3);

            void AssertAllInPlace(int from)
            {
                var contents = Contents(workspace);
                Assert.Equal(13, contents.Count);
                Assert.Equal("two, older format", contents[$"An Author/Saga/Book {from + 1}/Foo.mp3"]);
                foreach (var (name, number) in names.Select((name, index) => (name, from + index)))
                {
                    Assert.Equal($"{name}, old", contents[$"An Author/Saga/Book {number}/Foo.m4b"]);
                    Assert.Equal($"{name}, old pdf", contents[$"An Author/Saga/Book {number}/Foo.pdf"]);
                    Assert.Equal($"{name}, old cover", contents[$"An Author/Saga/Book {number}/Foo.jpg"]);
                    Assert.Contains($"An Author/Saga/Book {number}/Foo.opf", contents.Keys);
                }
            }
        }

        Assert.True(step > 5);

        OpenAudible[] Numbered(TempWorkspace workspace, int from) => names.Select((name, index) => Book(workspace, name, from + index)).ToArray();
    }

    private static async Task KillAtEveryStepAsync(
        bool toAnotherDisk,
        Func<TempWorkspace, OpenAudible[]> first,
        Func<TempWorkspace, OpenAudible[]> then,
        Action<TempWorkspace> assertInPlace,
        SortOptions? options = null,
        Action<TempWorkspace>? change = null)
    {
        options ??= Options;
        var step = 1;
        for (var wasKilled = true; wasKilled; step++)
        {
            using var workspace = new TempWorkspace();
            await SortAsync(workspace, first(workspace));
            change?.Invoke(workspace);
            var books = then(workspace);
            var kill = new Kill(step, toAnotherDisk);
            await kill.SortAsync(workspace, books, options);
            wasKilled = kill.Happened;

            var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books, options);
            var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options);
            var again = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options);

            Assert.Empty(summary.Problems);
            Assert.Equal(summary.Counts, preview.Counts);
            assertInPlace(workspace);
            Assert.Equal(SortCounts.Empty with { UpToDate = books.Length }, again.Counts);
        }

        Assert.True(step > 5);
    }

    // ----- Helpers --------------------------------------------------------------------------------

    /// <summary>One title for all, so that each book is moved to the very names another has just left. With the files to sort it from.</summary>
    private static OpenAudible Book(TempWorkspace workspace, string name, int number, string download = "old")
    {
        workspace.WriteSourceFile($"{name}.m4b", $"{name}, {download}");
        workspace.WriteSourceFile($"{name}.pdf", $"{name}, {download} pdf");
        workspace.WriteSourceFile($"{name}.jpg", $"{name}, {download} cover");
        return TempWorkspace.Book("Foo", filename: name, seriesName: "Saga", seriesSequence: $"{number}", asin: name, pdf: $"{name}.pdf");
    }

    private static void AssertInPlace(TempWorkspace workspace, params (string Name, int Number, string Download)[] books)
    {
        var contents = Contents(workspace);
        Assert.Equal(
            books.SelectMany(book => new[] { "jpg", "m4b", "opf", "pdf" }.Select(extension => $"An Author/Saga/Book {book.Number}/Foo.{extension}")),
            contents.Keys);
        foreach (var (name, number, download) in books)
        {
            Assert.Equal($"{name}, {download}", contents[$"An Author/Saga/Book {number}/Foo.m4b"]);
            Assert.Equal($"{name}, {download} pdf", contents[$"An Author/Saga/Book {number}/Foo.pdf"]);
        }

        Assert.Equal(
            books.Select(book => $"An Author/Saga/Book {book.Number}"),
            LibraryManifest.Load(workspace.Destination).Books.Values
                .Select(entry => Path.GetRelativePath(workspace.Destination, entry.Folder).Replace(Path.DirectorySeparatorChar, '/'))
                .Order(StringComparer.Ordinal));
    }

    private static SortedDictionary<string, string> Contents(TempWorkspace workspace) => new(
        workspace.DestinationFiles().ToDictionary(file => file, file => File.ReadAllText(Path.Combine(workspace.Destination, file))), StringComparer.Ordinal);

    private static Task<SortSummary> SortAsync(TempWorkspace workspace, params OpenAudible[] books) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, Options);

    private static Task<SortPreview> PreviewAsync(TempWorkspace workspace, OpenAudible[] books) =>
        new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books, Options);

    private sealed class CancelOnceDone(int books, CancellationTokenSource cancellation) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value)
        {
            if (value.Counts.Total == books)
            {
                cancellation.Cancel();
            }
        }
    }

    private sealed class AtStart(Action action) : IProgress<SortProgressInfo>
    {
        private Action? _action = action;

        public void Report(SortProgressInfo value) => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}
