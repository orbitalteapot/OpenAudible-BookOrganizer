using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>Books whose files are all called the same, each in a folder of its own in the source.</summary>
public class SameFileNameTests
{
    private static OpenAudible Dune(string by, string? path, string? asin = null, string title = "Dune", string? filePaths = null) =>
        TempWorkspace.Book(title: title, author: by, filename: "Dune", asin: asin, m4b: path, filePaths: filePaths);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_that_is_gone_from_the_source_does_not_become_another_of_its_name(bool inFilePaths)
    {
        using var workspace = new TempWorkspace();
        var nested = workspace.WriteSourceFile("Y/Dune.m4b", "audio of Y");
        workspace.WriteSourceFile("Dune.m4b", "audio of X");
        OpenAudible Row(string by, string path) => inFilePaths ? Dune(by, null, by, filePaths: path) : Dune(by, path, by);
        var books = new[] { Row("Y", "/data/books/Y/Dune.m4b"), Row("X", "/data/books/Dune.m4b") };
        var first = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        Assert.Equal(SortCounts.Empty with { New = 2 }, first.Counts);

        File.Delete(nested);
        var second = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(SortCounts.Empty with { UpToDate = 1, NotFound = 1 }, second.Counts);
        Assert.Equal("audio of Y", File.ReadAllText(Path.Combine(workspace.Destination, "Y", "Dune", "Dune.m4b")));
        Assert.Equal("audio of X", File.ReadAllText(Path.Combine(workspace.Destination, "X", "Dune", "Dune.m4b")));
    }

    /// <summary>What a fresh export says of a book whose download was deleted, and of the one that is still there.</summary>
    [Theory]
    [InlineData(null, "/data/books/Dune.m4b", false)]
    [InlineData(null, "/data/books/Dune.m4b", true)]
    [InlineData(null, "true", false)]
    [InlineData("true", "true", false)]
    [InlineData("/data/books/Y/Dune.m4b", "true", false)]
    [InlineData("/data/books/Y/Dune.m4b", "true", true)]
    [InlineData("/data/books/Y/Dune.m4b", "/data/books/X/Dune.m4b", false)]
    public async Task Whatever_the_export_says_the_copy_of_one_does_not_become_the_other(string? pathOfY, string pathOfX, bool isXNew)
    {
        foreach (var isXFirst in new[] { false, true })
        {
            using var workspace = new TempWorkspace();
            var ofY = workspace.WriteSourceFile("Y/Dune.m4b", "audio of Y");
            workspace.WriteSourceFile("Dune.m4b", "audio of X");
            var before = new[] { Dune("Y", "/data/books/Y/Dune.m4b", "1"), Dune("X", "/data/books/Dune.m4b", "2") };
            await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, isXNew ? before[..1] : before);
            File.Delete(ofY);

            var after = new[] { Dune("Y", pathOfY, "1"), Dune("X", pathOfX, "2") };
            var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, isXFirst ? after.Reverse().ToList() : after);

            Assert.Equal(SortCounts.Empty with { NotFound = 1, New = isXNew ? 1 : 0, UpToDate = isXNew ? 0 : 1 }, summary.Counts);
            Assert.Equal("audio of Y", File.ReadAllText(Path.Combine(workspace.Destination, "Y", "Dune", "Dune.m4b")));
            Assert.Equal("audio of X", File.ReadAllText(Path.Combine(workspace.Destination, "X", "Dune", "Dune.m4b")));
        }
    }

    [Fact]
    public async Task A_book_does_not_get_another_that_was_put_where_it_was()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Y/Dune.m4b", "audio of Y");
        workspace.WriteSourceFile("X/Dune.m4b", "audio of X");
        var books = new[] { Dune("Y", "/data/books/Y/Dune.m4b", "1"), Dune("X", "/data/books/X/Dune.m4b", "2") };
        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        // The export is older than this.
        File.Move(Path.Combine(workspace.Source, "X", "Dune.m4b"), Path.Combine(workspace.Source, "Y", "Dune.m4b"), overwrite: true);
        var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);

        Assert.Equal(SortCounts.Empty with { NotFound = 2 }, summary.Counts);
        Assert.Equal("audio of Y", File.ReadAllText(Path.Combine(workspace.Destination, "Y", "Dune", "Dune.m4b")));
        Assert.Equal("audio of X", File.ReadAllText(Path.Combine(workspace.Destination, "X", "Dune", "Dune.m4b")));
    }

    [Theory]
    [InlineData(null, "/data/books/Dune.m4b", null, "2", "Dune")]
    [InlineData("/data/m4b/Dune.m4b", "/data/m4b/Dune.m4b", "/data/mp3/Dune.mp3", "2", "Dune")]
    [InlineData("/data/m4b/Dune.m4b", "/data/m4b/Dune.m4b", "/data/mp3/Dune.mp3", "1", "Dune")]
    [InlineData("true", "true", null, "2", "Dune, Unabridged")]
    [InlineData(null, null, null, "2", "Dune, Unabridged")]
    public async Task A_new_download_of_a_book_listed_twice_takes_the_place_of_the_old(string? path, string? otherPath, string? mp3, string otherAsin, string otherTitle)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("Dune.m4b", "audio");
        var books = new[] { Dune("X", path, "1"), Dune("X", otherPath, otherAsin, otherTitle) };
        (books[0].MP3, books[1].MP3) = (mp3, mp3);
        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        workspace.WriteSourceFile("Dune.m4b", "newer audio");

        Assert.Equal(SortCounts.Empty with { Updated = 1, UpToDate = 1 }, (await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books)).Counts);
        Array.Reverse(books);
        Assert.Equal(0, (await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books)).Counts.New);
        Assert.Single(workspace.DestinationFiles());
    }

    [Fact]
    public void Nor_does_a_book_get_the_other_format_of_another()
    {
        using var workspace = new TempWorkspace();
        var file = workspace.WriteSourceFile("Dune.m4b");
        workspace.WriteSourceFile("Dune.mp3");
        var other = Dune("X", "/data/books/Dune.m4b", "2");
        other.MP3 = "/data/books/Dune.mp3";

        var found = SourceFileLocator.FindAudioFiles([Dune("Y", "/data/books/Y/Dune.m4b", "1"), other], workspace.Source);

        Assert.True(found[0] is null && found[1] == file);
    }

    [Fact]
    public void One_that_the_export_places_nowhere_may_be_the_same_book_again()
    {
        using var workspace = new TempWorkspace();
        var file = workspace.WriteSourceFile("Dune.m4b");

        Assert.All(SourceFileLocator.FindAudioFiles(
            [Dune("X", "/data/books/Dune.m4b", "1"), Dune("X", "yes", "2"), Dune("X", @"\data\books\Dune.m4b", "3")], workspace.Source), found => Assert.Equal(file, found));
    }

    [Fact]
    public void Files_put_together_since_the_export_are_found()
    {
        using var workspace = new TempWorkspace();
        var dune = workspace.WriteSourceFile("Dune.m4b");
        var emma = workspace.WriteSourceFile("Emma.m4b");

        var found = SourceFileLocator.FindAudioFiles(
            [Dune("Y", "/data/books/Y/Dune.m4b"), TempWorkspace.Book(filename: "Emma", m4b: "/data/books/Z/Emma.m4b")], workspace.Source);

        Assert.Equal(new[] { dune, emma }, found.OfType<string>());
    }

    [Fact]
    public async Task Without_an_id_they_are_still_two_books()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("X/Dune.m4b", "audio of X");
        workspace.WriteSourceFile("Y/Dune.m4b", "audio of Y");
        var books = new[] { Dune("X", "/data/books/X/Dune.m4b"), Dune("Y", "/data/books/Y/Dune.m4b") };

        var first = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        Assert.Equal(SortCounts.Empty with { New = 2 }, first.Counts);
        Assert.Equal(0, first.ProblemCount);

        // A new download of one is that one's, in whatever order they are listed.
        workspace.WriteSourceFile("Y/Dune.m4b", "newer audio of Y");
        Array.Reverse(books);
        var second = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        Assert.Equal(SortCounts.Empty with { Updated = 1, UpToDate = 1 }, second.Counts);
        Assert.Equal("newer audio of Y", File.ReadAllText(Path.Combine(workspace.Destination, "Y", "Dune", "Dune.m4b")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_that_version_4_0_0_knew_by_the_name_alone_is_known_again(bool isNewDownload)
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("X/Dune.m4b", "audio of X");
        var books = new[] { Dune("X", "/data/books/X/Dune.m4b") };
        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        var record = Path.Combine(workspace.Destination, LibraryManifest.FileName);
        var text = File.ReadAllText(record);
        Assert.Contains("file:X/Dune.m4b", text);
        File.WriteAllText(record, text.Replace("file:X/Dune.m4b", "file:Dune.m4b"));

        if (!isNewDownload)
        {
            Assert.Equal(SortCounts.Empty with { UpToDate = 1 }, (await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books)).Counts);
        }

        workspace.WriteSourceFile("X/Dune.m4b", "newer audio of X");
        Assert.Equal(SortCounts.Empty with { Updated = 1 }, (await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books)).Counts);
        Assert.Equal(["X/Dune/Dune.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public void Each_has_the_PDF_beside_it()
    {
        using var workspace = new TempWorkspace();
        var nested = workspace.WriteSourceFile("Y/Dune.m4b");
        workspace.WriteSourceFile("Dune.m4b");
        var root = workspace.WriteSourceFile("Dune.pdf");
        var book = Dune("Y", "/data/books/Y/Dune.m4b");

        Assert.Null(SourceFileLocator.FindPdfFile(book, workspace.Source, nested));
        workspace.WriteSourceFile("mp3/Dune.mp3");
        var beside = workspace.WriteSourceFile("mp3/Dune.pdf");
        Assert.Equal(beside, SourceFileLocator.FindPdfFile(Dune("Y", null, filePaths: "m4b/Dune.m4b|mp3/Dune.mp3|mp3/Dune.pdf"), workspace.Source, nested));
        Assert.Equal(root, SourceFileLocator.FindPdfFile(Dune("X", "/data/books/Dune.m4b"), workspace.Source));
        Assert.Equal(workspace.WriteSourceFile("Y/Dune.pdf"), SourceFileLocator.FindPdfFile(book, workspace.Source, nested));
    }

    [Fact]
    public void The_format_that_comes_first_does_so_wherever_it_is()
    {
        using var workspace = new TempWorkspace();
        var m4b = workspace.WriteSourceFile("Dune.m4b");
        workspace.WriteSourceFile("mp3/Dune.mp3");

        Assert.Equal(m4b, SourceFileLocator.FindAudioFile(TempWorkspace.Book(filename: "Dune", m4b: "/data/m4b/Dune.m4b", mp3: "/data/mp3/Dune.mp3"), workspace.Source));
    }

    private static readonly int Scenarios = int.Parse(Environment.GetEnvironmentVariable("OABO_PROPERTY_SCENARIOS") ?? "150", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Books come, go and change places in the export and the source. No book's copy ever holds another's audio.</summary>
    [Fact]
    public async Task No_copy_ever_holds_another_books_audio()
    {
        string[] folders = ["", "A/", "B/", "A/Dune/", "B/Dune/", "Dune/"];
        for (var seed = 0; seed < Scenarios; seed++)
        {
            var random = new Random(seed);
            using var workspace = new TempWorkspace();
            var hasIds = random.Next(3) > 0;
            var versions = new int[folders.Length];
            for (var sort = 0; sort < 5; sort++)
            {
                for (var i = 0; i < folders.Length; i++)
                {
                    var file = Path.Combine(workspace.Source, folders[i], "Dune.m4b");
                    if (random.Next(3) == 0 && File.Exists(file))
                    {
                        File.Delete(file);
                    }
                    else if (!File.Exists(file) || random.Next(4) == 0)
                    {
                        workspace.WriteSourceFile($"{folders[i]}Dune.m4b", $"audio of W{i}, {versions[i]++}");
                    }
                }

                var rows = Enumerable.Range(0, folders.Length)
                    .Select(i => (Index: i, IsThere: File.Exists(Path.Combine(workspace.Source, folders[i], "Dune.m4b"))))

                    // One that is not downloaded may be left out of a fresh export, or be in it without a path.
                    .Where(row => row.IsThere || random.Next(4) > 0)
                    .OrderBy(_ => random.Next())
                    .Select(row => Dune($"W{row.Index}", row.IsThere || random.Next(2) == 0 ? $"/data/books/{folders[row.Index]}Dune.m4b" : null, hasIds ? $"{row.Index}" : null))
                    .ToList();
                var summary = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, rows);

                Assert.True(summary.Counts.Failed == 0, $"seed {seed}");
                foreach (var file in workspace.DestinationFiles())
                {
                    Assert.True(File.ReadAllText(Path.Combine(workspace.Destination, file)).StartsWith($"audio of {file.Split('/')[0]},", StringComparison.Ordinal), $"seed {seed}, sort {sort}: {file}");
                }
            }
        }
    }
}
