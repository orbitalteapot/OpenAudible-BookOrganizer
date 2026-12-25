using System.Runtime.CompilerServices;
using ManagerApi.Services;

namespace AudioFileSorter.Tests;

/// <summary>Several devices can have the library open at once, each with the reading of the export it was given.</summary>
public class LibraryServiceTests
{
    [Fact]
    public async Task Opening_the_page_elsewhere_leaves_the_covers_of_those_who_have_it_open()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"));
        var onThePc = await Read(backend);

        for (var opened = 0; opened < LibraryService.KeptReadings * 2; opened++)
        {
            await Read(backend);

            // Scrolling on the PC all the while, which keeps its reading among the last used.
            Assert.NotNull(await backend.Library.FindCoverAsync(0, onThePc));
        }
    }

    [Fact]
    public async Task Readings_of_an_older_export_are_let_go_when_nobody_uses_them()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        var csv = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit");
        using var backend = TestBackend.LockedTo(workspace, csv);
        var tokens = new List<string>();
        for (var opened = 0; opened < LibraryService.KeptReadings + 1; opened++)
        {
            tokens.Add(await Read(backend));
        }

        File.AppendAllText(csv, "\n");

        Assert.Null(await backend.Library.FindCoverAsync(0, tokens[0]));
        foreach (var token in tokens.Skip(1))
        {
            Assert.NotNull(await backend.Library.FindCoverAsync(0, token));
        }
    }

    [Fact]
    public async Task A_page_that_was_open_during_a_restart_keeps_its_covers_as_long_as_the_export_is_the_same()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        var csv = workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit");
        string token;
        using (var before = TestBackend.LockedTo(workspace, csv))
        {
            token = await Read(before);
        }

        using (var restarted = TestBackend.LockedTo(workspace, csv))
        {
            var covers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => restarted.Library.FindCoverAsync(0, token)));
            Assert.All(covers, Assert.NotNull);
            Assert.Null(await restarted.Library.FindCoverAsync(0, "0123456789abcdef"));
        }

        File.AppendAllText(csv, "\n");
        using var afterAnotherExport = TestBackend.LockedTo(workspace, csv);
        Assert.Null(await afterAnotherExport.Library.FindCoverAsync(0, token));
    }

    [Fact]
    public async Task Each_reading_lists_the_cover_folders_once_and_reload_sees_covers_added_since()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("the-hobbit.m4b");
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"));
        var first = await Read(backend);
        Assert.Null(await backend.Library.FindCoverAsync(0, first));

        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        var second = await Read(backend);

        // Two devices taking turns: were either's list of the folders dropped, the first would now find the cover.
        for (var turn = 0; turn < 3; turn++)
        {
            Assert.NotNull(await backend.Library.FindCoverAsync(0, second));
            Assert.Null(await backend.Library.FindCoverAsync(0, first));
        }
    }

    [Fact]
    public async Task Reading_an_unchanged_export_again_keeps_one_list_of_its_books()
    {
        using var workspace = new TempWorkspace();
        using var backend = TestBackend.LockedTo(workspace, workspace.WriteCsv("The Hobbit,Tolkien,the-hobbit"));

        var (firstBooks, firstToken) = ReadHoldingNothing(backend);
        await Read(backend);
        await Read(backend);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(firstBooks.IsAlive);
        workspace.WriteSourceFile("the-hobbit.jpg", "picture");
        Assert.NotNull(await backend.Library.FindCoverAsync(0, firstToken));
    }

    [Fact]
    public async Task Reload_shows_what_is_in_the_export_even_when_its_date_and_size_have_not_changed()
    {
        using var workspace = new TempWorkspace();
        var csv = workspace.WriteCsv("Dune,Herbert,dune");
        using var backend = TestBackend.LockedTo(workspace, csv);
        var date = File.GetLastWriteTimeUtc(csv);
        await Read(backend);

        File.WriteAllText(csv, File.ReadAllText(csv).Replace("Dune", "Emma"));
        File.SetLastWriteTimeUtc(csv, date);

        Assert.Equal("Emma", (await backend.Library.ReadAsync()).Library.Books[0].Title);
        Assert.Equal("Emma", backend.Library.Shown.Books[0].Title);
    }

    /// <summary>Reads the library as opening the page does, and returns the token its covers are asked for with.</summary>
    private static async Task<string> Read(TestBackend backend) => (await backend.Library.ReadAsync()).Library.Token;

    /// <summary>Apart from the test, whose own locals would keep the books in memory.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Books, string Token) ReadHoldingNothing(TestBackend backend)
    {
        var library = Task.Run(() => backend.Library.ReadAsync()).GetAwaiter().GetResult().Library;
        return (new WeakReference(library.Books), library.Token);
    }
}
