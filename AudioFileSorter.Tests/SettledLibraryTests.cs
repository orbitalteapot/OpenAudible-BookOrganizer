using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>A library comes to rest: what names that are nearly the same, or a sort that was cut off, must not keep moving or double.</summary>
public class SettledLibraryTests
{
    public static TheoryData<string, string, bool, FolderLayout> NamesAlike()
    {
        var data = new TheoryData<string, string, bool, FolderLayout>();
        foreach (var layout in new[] { FolderLayout.BookNumber, FolderLayout.SeriesTitle })
        {
            foreach (var bookFirst in new[] { true, false })
            {
                foreach (var (title, series) in new[] { ("Mr. Mercedes", "Mr Mercedes"), ("Ender's Game", "Ender\u2019s Game"), ("\u00c9mile", "E\u0301mile"), ("Dune", "dune"), ("Dune", "The Dune Saga") })
                {
                    data.Add(title, series, bookFirst, layout);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(NamesAlike))]
    public async Task A_book_named_like_a_series_that_is_not_downloaded_stays_where_the_first_sort_puts_it(string title, string series, bool bookFirst, FolderLayout layout)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "one");
        var books = new List<OpenAudible> { Book("one", title), Book("two", "Other", series, "3") };
        if (!bookFirst)
        {
            books.Reverse();
        }

        await SortAsync(workspace, books, layout);
        var files = workspace.DestinationFiles();
        for (var sort = 2; sort <= 4; sort++)
        {
            // Nor does the order of the export matter.
            books.Reverse();
            Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, (await SortAsync(workspace, books, layout)).Counts);
            Assert.Equal(files, workspace.DestinationFiles());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_book_makes_way_once_for_a_series_named_like_it(bool bookFirst)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "one");
        var books = new List<OpenAudible> { Book("one", "Mr. Mercedes") };
        await SortAsync(workspace, books);
        books.Insert(bookFirst ? 1 : 0, Book("two", "Other", "Mr Mercedes", "3"));
        Assert.Equal(1, (await SortAsync(workspace, books)).Counts.Moved);

        Assert.Equal(0, (await SortAsync(workspace, books)).Counts.Moved);
        Assert.Equal(["Ann Lee/Mr. Mercedes (2)/Mr. Mercedes.m4b"], workspace.DestinationFiles());

        workspace.WriteSourceFile("two.m4b", "two");
        Assert.Equal(SortCounts.Empty with { New = 1, UpToDate = 1 }, (await SortAsync(workspace, books)).Counts);
        Assert.Equal(["Ann Lee/Mr. Mercedes (2)/Mr. Mercedes.m4b", "Ann Lee/Mr. Mercedes/Book 3/Other.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_book_does_not_get_the_name_of_a_series_listed_in_two_spellings()
    {
        using var workspace = new TempWorkspace();
        foreach (var name in new[] { "one", "two", "three" })
        {
            workspace.WriteSourceFile($"{name}.m4b", name);
        }

        await SortAsync(workspace, [Book("two", "Messiah", "The Dune Saga", "2"), Book("three", "Children", "Dune", "3"), Book("one", "Dune")]);

        Assert.Equal(["Ann Lee/Dune/Dune.m4b", "Ann Lee/The Dune Saga/Book 2/Messiah.m4b", "Ann Lee/The Dune Saga/Book 3/Children.m4b"], workspace.DestinationFiles());
    }

    /// <summary>Told apart by the disk or not: run on Windows and macOS as well, whose disks pass over case.</summary>
    [Fact]
    public async Task Books_whose_titles_differ_in_case_only_follow_each_other_in_one_folder()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("one.m4b", "one");
        workspace.WriteSourceFile("two.m4b", "two");
        await SortAsync(workspace, [Book("one", "It", "Saga", "1"), Book("two", "IT", "Saga", "2")]);

        OpenAudible[] books = [Book("one", "It", "Saga", "2"), Book("two", "IT", "Saga", "3")];
        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, books);
        var summary = await SortAsync(workspace, books);

        Assert.Equal(SortCounts.Empty with { Moved = 2 }, summary.Counts);
        Assert.Equal(summary.Counts, preview.Counts);
        Assert.Empty(summary.Problems.Concat(preview.Problems));
        Assert.Equal(["Ann Lee/Saga/Book 2/It.m4b", "Ann Lee/Saga/Book 3/IT.m4b"], workspace.DestinationFiles());
    }

    /// <summary>What a killed sort had done is on record but for the last of it, so a correction made since moves those books too.</summary>
    [Theory]
    [InlineData(FolderLayout.BookNumber, 4, 2)]
    [InlineData(FolderLayout.AuthorTitle, 0, 6)]
    public async Task Books_corrected_after_a_sort_was_killed_are_not_there_twice(FolderLayout layout, int created, int moved)
    {
        using var workspace = new TempWorkspace();
        for (var i = 1; i <= 6; i++)
        {
            workspace.WriteSourceFile($"b{i}.m4b", $"content {i}");
        }

        if (layout != FolderLayout.BookNumber)
        {
            await SortAsync(workspace, Books("A Lee"));
        }

        var kill = new Kill(6, saveEvery: TimeSpan.Zero);
        await kill.SortAsync(workspace, Books("A Lee"), new SortOptions { MaxParallelism = 1, Layout = layout });
        Assert.True(kill.Happened);

        Assert.Equal(SortCounts.Empty with { New = created, Moved = moved }, (await SortAsync(workspace, Books("Ann Lee"), layout)).Counts);
        Assert.Equal(6, workspace.DestinationFiles().Count(SourceFileLocator.IsAudioFile));

        static OpenAudible[] Books(string author) => [.. Enumerable.Range(1, 6).Select(i => Book($"b{i}", $"Title {i}", "Saga", $"{i}", author))];
    }

    private static OpenAudible Book(string id, string title, string? series = null, string? number = null, string author = "Ann Lee") =>
        TempWorkspace.Book(title: title, author: author, filename: id, seriesName: series, seriesSequence: number, asin: id);

    private static Task<SortSummary> SortAsync(TempWorkspace workspace, IReadOnlyList<OpenAudible> books, FolderLayout layout = FolderLayout.BookNumber) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books, new SortOptions { MaxParallelism = 1, Layout = layout });
}
