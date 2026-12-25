using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// The preview. That it foretells what a sort does, and writes nothing, is checked for every random library in
/// <see cref="NoDataLossPropertyTests"/>; these cover what those cannot: what each item says, and odd paths.
/// </summary>
public class SortPreviewTests
{
    [Fact]
    public async Task A_preview_counts_what_is_copied_for_a_book_that_then_fails()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a.m4b", "a-book");
        var pdf = workspace.WriteSourceFile("a.pdf", "a-pdf");
        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [Book("A")]);
        workspace.WriteSourceFile("a.m4b", "a new a-book");

        // The audio is brought up to date before the PDF is looked at.
        using (new FileStream(pdf, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [Book("B")]);
            var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [Book("B")]);

            Assert.Equal(SortCounts.Empty with { Failed = 1 }, summary.Counts);
            Assert.Equal((summary.Counts, "a new a-book".Length), (preview.Counts, preview.BytesToCopy));
        }

        Assert.Equal("a new a-book", File.ReadAllText(Path.Combine(workspace.Destination, "An Author", "A", "A.m4b")));

        static OpenAudible Book(string title) => TempWorkspace.Book(title, filename: "a", asin: "1", pdf: "a.pdf");
    }

    [Fact]
    public async Task A_preview_says_where_each_book_goes_and_how_much_is_copied()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("kept.m4b", "kept");
        workspace.WriteSourceFile("moved.m4b", "moved");
        workspace.WriteSourceFile("changed.m4b", "changed");
        await Sort(workspace, null, Kept, Moved, Changed);
        workspace.WriteSourceFile("changed.m4b", "changed since");
        workspace.WriteSourceFile("new.m4b", "brand new");
        workspace.WriteSourceFile("new.pdf", "pdf");

        var preview = await Preview(
            workspace, null,
            Kept, TempWorkspace.Book("Moved", filename: "moved", seriesName: "Saga", seriesSequence: "1"), Changed,
            TempWorkspace.Book("New", filename: "new"), TempWorkspace.Book("Missing", filename: "missing"), Kept);

        Assert.Equal(6, preview.TotalBooks);
        Assert.Equal(new SortCounts(New: 1, Updated: 1, Moved: 1, UpToDate: 2, NotFound: 1, Failed: 0), preview.Counts);
        Assert.Equal(
            [
                new PreviewItem("Kept — An Author", PreviewAction.UpToDate, null, "An Author/Kept", 0, null),
                new PreviewItem("Moved — An Author", PreviewAction.Moved, "An Author/Moved", "An Author/Saga/Book 1", 0, null),
                new PreviewItem("Changed — An Author", PreviewAction.Updated, null, "An Author/Changed", "changed since".Length, null),
                new PreviewItem("New — An Author", PreviewAction.New, null, "An Author/New", "brand newpdf".Length, null),
                new PreviewItem("Missing — An Author", PreviewAction.NotFound, null, null, 0, "No audio file for this book in the source folder"),
                new PreviewItem("Kept — An Author", PreviewAction.UpToDate, null, null, 0, null)
            ],
            preview.Items);
        Assert.Equal(preview.Items.Sum(item => item.Bytes), preview.BytesToCopy);
        Assert.Equal(SortProblemKind.NotFound, Assert.Single(preview.Problems).Kind);
        Assert.Equal(1, preview.ProblemCount);
    }

    [Fact]
    public async Task A_destination_that_does_not_exist_is_previewed_as_empty_and_not_created()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("kept.m4b");
        Directory.Delete(workspace.Destination);

        var preview = await Preview(workspace, null, Kept);

        Assert.Equal(SortCounts.Empty with { New = 1 }, preview.Counts);
        Assert.False(Directory.Exists(workspace.Destination));
    }

    [Theory]
    [InlineData(true, SortPathField.Source, SortPathProblemCode.NotFound)]
    [InlineData(false, SortPathField.Destination, SortPathProblemCode.DestinationInsideSource)]
    public async Task Paths_no_sort_could_use_are_refused(bool missingSource, SortPathField field, SortPathProblemCode code)
    {
        using var workspace = new TempWorkspace();
        var source = missingSource ? Path.Combine(workspace.Root, "nowhere") : workspace.Source;
        var destination = missingSource ? workspace.Destination : Path.Combine(workspace.Source, "sorted");

        var refused = await Assert.ThrowsAsync<SortPathException>(() => new FileSorter().PreviewAsync(source, destination, [Kept]));

        Assert.Equal((field, code), (refused.Problem.Field, refused.Problem.Code));
    }

    [Theory]
    [InlineData(FileComparisonMode.Quick, PreviewAction.UpToDate)]
    [InlineData(FileComparisonMode.Full, PreviewAction.Updated)]
    public async Task A_full_check_is_honored(FileComparisonMode mode, PreviewAction expected)
    {
        using var workspace = new TempWorkspace();
        var (original, edited) = TempWorkspace.SameSizeEditedPair();
        workspace.WriteSourceFile("kept.m4b", original);
        await Sort(workspace, null, Kept);
        workspace.WriteSourceFile("kept.m4b", edited);

        var preview = await Preview(workspace, new SortOptions { ComparisonMode = mode }, Kept);

        Assert.Equal(expected, Assert.Single(preview.Items).Action);
    }

    [Fact]
    public async Task What_would_stop_a_book_from_being_written_shows_in_the_preview()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("blocked.m4b");
        workspace.WriteSourceFile("kept.m4b");
        Directory.CreateDirectory(Path.Combine(workspace.Destination, "An Author", "Blocked", "Blocked.m4b"));
        workspace.WriteDestinationFile(Path.Combine("Other Author"), "a file where the author's folder should be");
        OpenAudible[] books = [TempWorkspace.Book("Blocked", filename: "blocked"), TempWorkspace.Book("Kept", "Other Author", "kept")];

        var preview = await Preview(workspace, null, books);

        Assert.All(preview.Items, item => Assert.Equal((PreviewAction.Failed, 0L), (item.Action, item.Bytes)));
        Assert.All(preview.Items, item => Assert.StartsWith("Could not copy the file: ", item.Message));
        Assert.Equal((await Sort(workspace, null, books)).Counts, preview.Counts);
    }

    [Fact]
    public async Task A_preview_reports_its_progress_and_stops_when_canceled()
    {
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(0, 20).Select(i => TempWorkspace.Book($"Book {i}", filename: $"book-{i}")).ToArray();
        foreach (var book in books)
        {
            workspace.WriteSourceFile($"{book.Filename}.m4b");
        }

        using var cancellation = new CancellationTokenSource();
        var reports = 0;
        var progress = new InlineProgress(report =>
        {
            reports++;
            if (report.CurrentBook == 3)
            {
                cancellation.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().PreviewAsync(
            workspace.Source, workspace.Destination, books, new SortOptions { MaxParallelism = 1 }, progress, cancellation.Token));
        Assert.Equal(4, reports);
    }

    private static OpenAudible Kept => TempWorkspace.Book("Kept", filename: "kept");
    private static OpenAudible Moved => TempWorkspace.Book("Moved", filename: "moved");
    private static OpenAudible Changed => TempWorkspace.Book("Changed", filename: "changed");

    private static Task<SortPreview> Preview(TempWorkspace workspace, SortOptions? options, params OpenAudible[] books) =>
        new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books, options);

    private static Task<SortSummary> Sort(TempWorkspace workspace, SortOptions? options, params OpenAudible[] books) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options);

    private sealed class InlineProgress(Action<SortProgressInfo> handler) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => handler(value);
    }
}
