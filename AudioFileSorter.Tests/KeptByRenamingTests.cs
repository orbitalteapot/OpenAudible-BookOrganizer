using AudioFileSorter.Model;
using Xunit.Abstractions;

namespace AudioFileSorter.Tests;

/// <summary>What a person renames in the library to keep it is theirs from then on: the book is copied again beside it (see "If you move or rename a book" in docs/how-it-works.md).</summary>
public class KeptByRenamingTests(ITestOutputHelper output)
{
    [Theory]
    [Renames]
    public async Task A_file_or_folder_that_was_renamed_stays_as_it_is(string renamed, string to, bool newDownload, bool withPdf, FileComparisonMode mode)
    {
        using var workspace = new TempWorkspace();
        var options = new SortOptions { CopyCovers = true, ComparisonMode = mode };
        workspace.WriteSourceFile("hobbit.m4b", "old audio");
        workspace.WriteSourceFile("hobbit.jpg", "old cover");
        var book = TempWorkspace.Book(title: "The Hobbit", author: "Tolkien", filename: "hobbit", seriesName: "Middle-earth", seriesSequence: "1", asin: "h1");
        if (withPdf)
        {
            workspace.WriteSourceFile("hobbit.pdf", "old pdf");
            book.PDF = "hobbit.pdf";
        }

        await Sort();
        var root = Path.Combine(workspace.Destination, "Tolkien", "Middle-earth");
        var (from, kept) = (Path.Combine(root, renamed), Path.Combine(root, to));
        var isFolder = Directory.Exists(from);
        Directory.Move(from, kept);
        var before = isFolder ? Directory.GetFiles(kept).ToDictionary(file => file, File.ReadAllText) : new() { [kept] = File.ReadAllText(kept) };
        if (newDownload)
        {
            workspace.WriteSourceFile("hobbit.m4b", "new audio!");
            workspace.WriteSourceFile("hobbit.jpg", "new cover!");
            if (withPdf)
            {
                workspace.WriteSourceFile("hobbit.pdf", "new pdf!");
            }
        }

        for (var sort = 1; sort <= 2; sort++)
        {
            var summary = await Sort();
            output.WriteLine($"{summary.Counts} {string.Join(" | ", summary.Problems.Select(problem => problem.Message))}");
            foreach (var file in workspace.DestinationFiles())
            {
                output.WriteLine($"  {file} = {File.ReadAllText(Path.Combine(workspace.Destination, file))}");
            }
        }

        Assert.All(before, file => Assert.Equal(file.Value, File.Exists(file.Key) ? File.ReadAllText(file.Key) : null));

        Task<SortSummary> Sort() => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [book], options);
    }

    private sealed class RenamesAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from rename in new[]
            {
                ("Book 1/The Hobbit.m4b", "Book 1/The Hobbit (first edition).m4b"), ("Book 1/The Hobbit.m4b", "Book 1/old.m4b"),
                ("Book 1/The Hobbit.pdf", "Book 1/Maps.pdf"), ("Book 1/The Hobbit.jpg", "Book 1/cover.jpg"),
                ("Book 1", "The Hobbit"), ("Book 1", "Book 1 (2)"), ("Book 1", "Book 1 old")
            }
            from newDownload in new[] { false, true }
            from withPdf in new[] { false, true }
            from mode in new[] { FileComparisonMode.Quick, FileComparisonMode.Full }
            // A folder with the very download in it is the book's, and goes back to its place.
            where newDownload || rename.Item1 != "Book 1" || rename.Item2 == "Book 1 old"
            where withPdf || !rename.Item1.EndsWith("pdf")
            select new object[] { rename.Item1, rename.Item2, newDownload, withPdf, mode };
    }

    /// <summary>The quick check does not see the change, and the sort would take the file for its own copy, moved: off the record, only all it holds tells.</summary>
    [Theory]
    [InlineData("Tolkien/Middle-earth/Book 1", "Tolkien/Middle-earth/The Hobbit")]
    [InlineData("Tolkien/Middle-earth/Book 1", "Tolkien/Middle-earth/Book 1 - The Hobbit")]
    [InlineData("Tolkien/Middle-earth/Book 1", "Tolkien/The Hobbit")]
    [InlineData("Tolkien/Middle-earth/Book 1", "Tolkien/Middle-earth/Book 1 (2)")]
    [InlineData("Tolkien/Middle-earth", "Tolkien/The Middle-earth")]
    [InlineData("Tolkien", "Tol.kien")]
    [InlineData("Tolkien/Middle-earth/Book 1/The Hobbit.m4b", "Tolkien/Middle-earth/Book 1/The Hobbit!.m4b")]
    public async Task A_copy_that_was_changed_unseen_and_then_renamed_stays_as_it_is(string renamed, string to)
    {
        var (download, edited) = TempWorkspace.SameSizeEditedPair();
        foreach (var isFoundFirst in new[] { false, true })
        {
            using var workspace = new TempWorkspace();
            workspace.WriteSourceFile("hobbit.m4b", download);
            var book = TempWorkspace.Book(title: "The Hobbit", author: "Tolkien", filename: "hobbit", seriesName: "Middle-earth", seriesSequence: "1", asin: "h1");
            await Sort(FileComparisonMode.Quick);
            workspace.WriteDestinationFile("Tolkien/Middle-earth/Book 1/The Hobbit.m4b", edited);
            if (isFoundFirst)
            {
                await Sort(FileComparisonMode.Full);
            }

            Directory.Move(Path.Combine(workspace.Destination, renamed), Path.Combine(workspace.Destination, to));
            var kept = Assert.Single(workspace.DestinationFiles());
            var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [book], SortOptions.Default);
            var first = await Sort(FileComparisonMode.Quick);
            output.WriteLine($"{first.Counts} {string.Join(" | ", first.Problems.Select(problem => problem.Message))}");
            Assert.Equal((first.Counts, 1), (preview.Counts, first.Counts.New));

            for (var sort = 1; sort <= 3; sort++)
            {
                workspace.WriteSourceFile("hobbit.m4b", $"edition {sort}");
                var summary = await Sort(FileComparisonMode.Quick);
                output.WriteLine($"{summary.Counts} {string.Join(", ", workspace.DestinationFiles())}");
                Assert.Equal(1, summary.Counts.Updated);
            }

            Assert.Equal(edited, File.ReadAllText(Path.Combine(workspace.Destination, kept)));

            Task<SortSummary> Sort(FileComparisonMode mode) => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [book], new SortOptions { ComparisonMode = mode });
        }
    }

    [Fact]
    public async Task Only_a_sort_that_is_to_move_files_marks_the_record_and_takes_the_mark_off_again()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var record = Path.Combine(workspace.Destination, LibraryManifest.FileName);
        var marks = new List<bool>();

        await Sort(TempWorkspace.Book());
        Assert.DoesNotContain(true, marks);
        await Sort(TempWorkspace.Book(title: "Other"));
        Assert.Contains(true, marks);
        Assert.False(IsMarked());

        var kill = new Kill(2);
        await kill.SortAsync(workspace, [TempWorkspace.Book()], SortOptions.Default);
        Assert.True(kill.Happened && IsMarked());

        // Canceled while it is planning, so nothing is known yet of what the killed one had moved.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [TempWorkspace.Book()], cancellationToken: new CancellationToken(true)));
        Assert.True(IsMarked());

        await Sort(TempWorkspace.Book());
        Assert.False(IsMarked());

        bool IsMarked() => File.ReadAllText(record).Contains("\"moving\": [");

        Task Sort(OpenAudible book) => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [book], progress: new Marks(() => marks.Add(IsMarked())));
    }

    /// <summary>Even then the sort only looks where the one that was cut off was to move files.</summary>
    [Fact]
    public async Task A_file_renamed_after_a_sort_was_cut_off_stays_as_it_is()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "old one");
        workspace.WriteSourceFile("two.m4b", "old two");
        await Sort(null, SortOptions.Default);

        // Both were to move, and the first one did.
        var kill = new Kill(2);
        await Sort(kill.Sorter(), SortOptions.Default with { Layout = FolderLayout.SeriesTitle });
        kill.LeaveAsKilled(workspace.Destination);
        var left = workspace.DestinationFiles().Where(SourceFileLocator.IsAudioFile).ToList();
        output.WriteLine(string.Join(", ", left));
        Assert.Equal(2, left.Count);
        foreach (var file in left)
        {
            File.Move(Path.Combine(workspace.Destination, file), Path.Combine(workspace.Destination, Path.GetDirectoryName(file)!, "kept.m4b"));
        }

        workspace.WriteSourceFile("one.m4b", "new one!");
        workspace.WriteSourceFile("two.m4b", "new two!");
        await Sort(null, SortOptions.Default with { Layout = FolderLayout.SeriesTitle });

        Assert.All(left, file => Assert.StartsWith("old ", File.ReadAllText(Path.Combine(workspace.Destination, Path.GetDirectoryName(file)!, "kept.m4b"))));

        Task<SortSummary> Sort(FileSorter? sorter, SortOptions options) => (sorter ?? new FileSorter()).SortAudioFiles(
            workspace.Source, workspace.Destination,
            [
                TempWorkspace.Book(title: "One", filename: "one", seriesName: "Saga", seriesSequence: "1", asin: "1"),
                TempWorkspace.Book(title: "Two", filename: "two", seriesName: "Saga", seriesSequence: "2", asin: "2")
            ],
            options with { MaxParallelism = 1 });
    }

    private sealed class Marks(Action look) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => look();
    }

    /// <summary>A person's own details file keeps the sort's from moving back, so the killed sort has not put the book on record.</summary>
    [Fact]
    public async Task A_book_that_left_a_file_is_not_copied_again_after_two_sorts_were_cut_off()
    {
        var options = new SortOptions { WriteDetails = true, MaxParallelism = 1 };
        var bad = new List<string>();
        for (var step = 1; step <= 40; step++)
        {
            for (var second = -1; second <= 6; second++)
            {
                using var workspace = new TempWorkspace();
                var books = Enumerable.Range(1, 3).Select(i =>
                {
                    workspace.WriteSourceFile($"b{i}.m4b", $"content {i}");
                    return TempWorkspace.Book(title: $"Title {i}", author: "Ann", filename: $"b{i}", seriesName: "Saga", seriesSequence: $"{i}", asin: $"b{i}");
                }).ToArray();
                await Sort(options);
                workspace.WriteDestinationFile("Ann/Saga/Book 1/Title 1.opf", "mine");
                await Sort(options with { Layout = FolderLayout.AuthorTitle });

                var kill = new Kill(step, saveEvery: TimeSpan.Zero);
                await kill.SortAsync(workspace, books, options);
                if (!kill.Happened)
                {
                    step = 99;
                    break;
                }

                if (second > 0)
                {
                    await new Kill(second, saveEvery: TimeSpan.Zero).SortAsync(workspace, books, options);
                }
                else if (second == 0)
                {
                    using var cancel = new CancellationTokenSource();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options, new CancelAtOnce(cancel), cancel.Token));
                }

                var summary = await Sort(options);
                var audio = workspace.DestinationFiles().Where(SourceFileLocator.IsAudioFile).ToList();
                if (audio.Count != 3 || summary.Counts.New > 0)
                {
                    bad.Add($"{step}/{second}: {summary.Counts} {string.Join(", ", audio)}; {string.Join("|", summary.Problems.Select(p => p.Message))}");
                }

                Assert.Equal("mine", File.ReadAllText(Path.Combine(workspace.Destination, "Ann/Saga/Book 1/Title 1.opf")));

                Task<SortSummary> Sort(SortOptions with) => new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, with);
            }
        }

        bad.ForEach(output.WriteLine);
        Assert.Empty(bad);
    }

    /// <summary>Cancels as soon as the first book is to be sorted.</summary>
    private sealed class CancelAtOnce(CancellationTokenSource cancel) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => cancel.Cancel();
    }
}
