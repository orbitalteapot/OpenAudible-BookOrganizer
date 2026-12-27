using AudioFileSorter.Model;
using ManagerApi.Services;

namespace AudioFileSorter.Tests;

/// <summary>A disk with no room left for the library.</summary>
public class DiskFullTests
{
    private static readonly int Full = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;

    [Fact]
    public async Task It_is_told_of_once_and_what_needs_no_room_is_still_sorted()
    {
        using var workspace = new TempWorkspace();
        var books = Enumerable.Range(0, 8).Select(i => TempWorkspace.Book(title: $"Book {i}", filename: $"b{i}", asin: $"{i}")).ToList();
        for (var i = 0; i < 4; i++)
        {
            workspace.WriteSourceFile($"b{i}.m4b", $"audio {i}");
        }

        await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        for (var i = 4; i < 8; i++)
        {
            workspace.WriteSourceFile($"b{i}.m4b", $"audio {i}");
        }

        books[0].Title = "Another Title";
        var copies = 0;
        var sorter = new FileSorter
        {
            NewFiles = manifest => new HookedFiles(manifest)
            {
                OnCopy = _ =>
                {
                    if (Interlocked.Increment(ref copies) > 1)
                    {
                        throw new IOException("No space left on device", Full);
                    }
                }
            }
        };

        // Fewer problems are kept than there are, and this one is among them all the same.
        var summary = await sorter.SortAudioFiles(workspace.Source, workspace.Destination, books, new SortOptions { MaxParallelism = 1, MaxProblems = 2 });

        Assert.Equal(SortCounts.Empty with { New = 1, Moved = 1, UpToDate = 3, Failed = 3 }, summary.Counts);
        Assert.Equal((2, 4), (summary.Problems.Count, summary.ProblemCount));
        var library = Assert.Single(summary.Problems, problem => problem.IsAboutLibrary);
        Assert.Contains("is full, so 3 books were not copied", library.Message);
        Assert.StartsWith("There is not enough room", Assert.Single(summary.Problems, problem => !problem.IsAboutLibrary).Message);
        Assert.DoesNotContain(workspace.DestinationFiles(), file => file.EndsWith(LiveFiles.PartialFileSuffix, StringComparison.Ordinal));

        var run = RunStatus.Starting(RunTrigger.Scheduled, DateTime.UtcNow).Completed(summary, DateTime.UtcNow);
        Assert.EndsWith(library.Message, RunSummary.Describe(run));

        // Once there is room, the next sort does the rest.
        var next = await new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, books);
        Assert.Equal(SortCounts.Empty with { New = 3, UpToDate = 5 }, next.Counts);
    }

    [Fact]
    public async Task A_preview_says_how_much_room_there_is_also_for_a_library_still_to_be_made()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");

        var preview = await new FileSorter().PreviewAsync(workspace.Source, Path.Combine(workspace.Root, "new", "library"), [TempWorkspace.Book()]);

        Assert.True(preview.FreeBytes > 0);
    }
}
