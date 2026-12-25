using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

public class DestinationLockTests
{
    [Fact]
    public async Task A_sort_is_refused_while_another_sorts_into_the_destination()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        using (DestinationLock.Acquire(workspace.Destination))
        {
            var busy = await Assert.ThrowsAsync<SortBusyException>(() => Sort(workspace));
            Assert.StartsWith("Another sort is already running", busy.Message);
            Assert.Empty(workspace.DestinationDirectories());
        }

        Assert.Equal(SortCounts.Empty with { New = 1 }, (await Sort(workspace)).Counts);
    }

    [Fact]
    public async Task A_sort_keeps_others_out_until_it_is_done_and_leaves_no_lock_behind()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        var refused = 0;

        await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, [TempWorkspace.Book()], progress: new InlineProgress(_ =>
            {
                Assert.Throws<SortBusyException>(() => DestinationLock.Acquire(workspace.Destination));
                refused++;
            }));

        Assert.Equal(2, refused);
        Assert.Equal(["An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_lock_file_a_crash_left_behind_blocks_nobody_and_goes_away()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        workspace.WriteDestinationFile(DestinationLock.FileName, "left behind");

        Assert.Equal(SortCounts.Empty with { New = 1 }, (await Sort(workspace)).Counts);
        Assert.Equal(["An Author/A Book/A Book.m4b"], workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_canceled_sort_lets_go_of_the_destination()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination, [TempWorkspace.Book()], cancellationToken: canceled.Token));

        Assert.Empty(workspace.DestinationFiles());
    }

    [Fact]
    public async Task A_preview_neither_needs_the_lock_nor_leaves_one()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("a-book.m4b");
        using var held = DestinationLock.Acquire(workspace.Destination);

        var preview = await new FileSorter().PreviewAsync(workspace.Source, workspace.Destination, [TempWorkspace.Book()]);

        Assert.Equal(1, preview.Counts.New);
    }

    /// <summary>
    /// The file is deleted each time it is let go of, so on Linux and macOS one that is about to be locked can be
    /// gone by then, and another created under its name. Two holders at once is what must never come of it.
    /// </summary>
    [Fact]
    public async Task Never_two_hold_it_at_once_however_fast_it_changes_hands()
    {
        using var workspace = new TempWorkspace();
        // Enough for the race to show without the check for it. Windows has no such race, and is slower at this.
        var rounds = OperatingSystem.IsWindows() ? 500 : 15000;
        var holders = 0;
        var taken = 0;
        var overlaps = 0;

        await Parallel.ForAsync(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, (_, _) =>
        {
            for (var i = 0; i < rounds; i++)
            {
                try
                {
                    using var held = DestinationLock.Acquire(workspace.Destination);
                    if (Interlocked.Increment(ref holders) != 1)
                    {
                        Interlocked.Increment(ref overlaps);
                    }

                    Interlocked.Increment(ref taken);
                    Interlocked.Decrement(ref holders);
                }
                catch (SortBusyException)
                {
                    // Someone else has it, which is the point.
                }
            }

            return ValueTask.CompletedTask;
        });

        Assert.Equal(0, overlaps);
        Assert.True(taken > 0);
        Assert.Empty(workspace.DestinationFiles());
    }

    private static Task<SortSummary> Sort(TempWorkspace workspace) =>
        new FileSorter().SortAudioFiles(workspace.Source, workspace.Destination, [TempWorkspace.Book()]);

    private sealed class InlineProgress(Action<SortProgressInfo> handler) : IProgress<SortProgressInfo>
    {
        public void Report(SortProgressInfo value) => handler(value);
    }
}
