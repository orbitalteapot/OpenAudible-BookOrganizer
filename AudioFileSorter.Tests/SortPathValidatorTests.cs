using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

public class SortPathValidatorTests
{
    [Fact]
    public void Paths_that_exist_and_can_be_written_pass()
    {
        using var workspace = new TempWorkspace();
        var csv = WriteCsv(workspace);

        Assert.Null(SortPathValidator.Validate(csv, workspace.Source, workspace.Destination, createDestination: false));
    }

    [Fact]
    public void The_csv_is_not_checked_when_none_is_passed()
    {
        using var workspace = new TempWorkspace();

        Assert.Null(SortPathValidator.Validate(null, workspace.Source, workspace.Destination, createDestination: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_csv_is_not_set(string csv)
    {
        using var workspace = new TempWorkspace();

        AssertProblem(
            SortPathField.Csv, SortPathProblemCode.NotSet,
            SortPathValidator.Validate(csv, workspace.Source, workspace.Destination, createDestination: false));
    }

    [Fact]
    public void A_missing_csv_is_not_found()
    {
        using var workspace = new TempWorkspace();

        AssertProblem(
            SortPathField.Csv, SortPathProblemCode.NotFound,
            SortPathValidator.Validate(
                Path.Combine(workspace.Root, "missing.csv"), workspace.Source, workspace.Destination, createDestination: false));
    }

    [Fact]
    public void The_csv_is_reported_before_the_folders()
    {
        AssertProblem(SortPathField.Csv, SortPathProblemCode.NotSet, SortPathValidator.Validate("", null, null, createDestination: false));
    }

    [Fact]
    public void A_missing_source_is_not_found()
    {
        using var workspace = new TempWorkspace();

        AssertProblem(
            SortPathField.Source, SortPathProblemCode.NotFound,
            SortPathValidator.Validate(null, Path.Combine(workspace.Root, "missing"), workspace.Destination, createDestination: false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_blank_destination_is_not_set(string? destination)
    {
        using var workspace = new TempWorkspace();

        AssertProblem(
            SortPathField.Destination, SortPathProblemCode.NotSet,
            SortPathValidator.Validate(null, workspace.Source, destination, createDestination: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("sorted")]
    public void A_destination_that_is_or_is_inside_the_source_is_refused(string subfolder)
    {
        using var workspace = new TempWorkspace();

        AssertProblem(
            SortPathField.Destination, SortPathProblemCode.DestinationInsideSource,
            SortPathValidator.Validate(null, workspace.Source, Path.Combine(workspace.Source, subfolder), createDestination: true));
    }

    [Fact]
    public void A_destination_anywhere_on_a_source_that_is_a_whole_drive_is_refused()
    {
        // "/" or "C:\" keeps its separator when trimmed, which a plain prefix test got wrong.
        using var workspace = new TempWorkspace();
        var driveRoot = Path.GetPathRoot(workspace.Destination)!;

        AssertProblem(
            SortPathField.Destination, SortPathProblemCode.DestinationInsideSource,
            SortPathValidator.Validate(null, driveRoot, workspace.Destination, createDestination: false));
    }

    [Fact]
    public void A_missing_destination_is_reported_and_left_alone()
    {
        using var workspace = new TempWorkspace();
        var destination = Path.Combine(workspace.Root, "unplugged");

        var problem = SortPathValidator.Validate(null, workspace.Source, destination, createDestination: false);

        AssertProblem(SortPathField.Destination, SortPathProblemCode.DestinationMissing, problem);
        Assert.Contains("Is the drive connected?", problem!.Message);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void A_missing_destination_is_created_when_asked_to()
    {
        using var workspace = new TempWorkspace();
        var destination = Path.Combine(workspace.Root, "new", "library");

        Assert.Null(SortPathValidator.Validate(null, workspace.Source, destination, createDestination: true));
        Assert.True(Directory.Exists(destination));
    }

    [Fact]
    public void The_write_check_leaves_nothing_behind()
    {
        using var workspace = new TempWorkspace();

        SortPathValidator.Validate(null, workspace.Source, workspace.Destination, createDestination: false);

        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace.Destination));
    }

    [Fact]
    public void A_destination_that_cannot_be_written_is_reported()
    {
        // Permission bits do not stop root, and Windows has no Unix modes to set.
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            return;
        }

        using var workspace = new TempWorkspace();
        File.SetUnixFileMode(workspace.Destination, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var problem = SortPathValidator.Validate(null, workspace.Source, workspace.Destination, createDestination: false);

            AssertProblem(SortPathField.Destination, SortPathProblemCode.NotWritable, problem);
            Assert.StartsWith("Cannot write to the destination folder: ", problem!.Message);
        }
        finally
        {
            File.SetUnixFileMode(workspace.Destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_destination_that_cannot_be_written_is_reported_in_the_same_words_every_time()
    {
        // Not even root can write there.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var workspace = new TempWorkspace();

        var first = SortPathValidator.Validate(null, workspace.Source, "/proc", createDestination: false);
        var second = SortPathValidator.Validate(null, workspace.Source, "/proc", createDestination: false);

        AssertProblem(SortPathField.Destination, SortPathProblemCode.NotWritable, first);
        Assert.Equal(first!.Message, second!.Message);
        Assert.Contains("'/proc'", first.Message);
    }

    /// <summary>A closed folder, or anything in one, is there as far as anyone can tell: "not found" would send people looking for a drive.</summary>
    [Theory]
    [InlineData("closed/books.csv", null, null, SortPathField.Csv)]
    [InlineData(null, "closed", null, SortPathField.Source)]
    [InlineData(null, "closed/folder", null, SortPathField.Source)]
    [InlineData(null, null, "closed", SortPathField.Destination)]
    [InlineData(null, null, "closed/folder", SortPathField.Destination)]
    [InlineData(null, null, "closed/new", SortPathField.Destination)]
    public void What_the_user_may_not_open_is_not_called_missing(string? csv, string? source, string? destination, SortPathField field)
    {
        using var workspace = new TempWorkspace();
        var folder = Path.Combine(workspace.Root, "closed");
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        File.WriteAllText(Path.Combine(folder, "books.csv"), "Title,Author,File name\n");
        File.WriteAllText(Path.Combine(folder, LibraryManifest.FileName), "");
        using var closed = TempWorkspace.TryClose(folder);
        if (closed is null)
        {
            return;
        }

        var problem = SortPathValidator.Validate(
            In(csv), In(source) ?? workspace.Source, In(destination) ?? workspace.Destination, createDestination: true);

        AssertProblem(field, SortPathProblemCode.NotReadable, problem);
        Assert.EndsWith(In(csv ?? source ?? destination)!, problem!.Message);

        string? In(string? path) => path is null ? null : Path.Combine(workspace.Root, path);
    }

    /// <summary>What counts is whether a file whose name is known can be found, not whether the folder can be listed.</summary>
    [Theory]
    [InlineData(UnixFileMode.UserRead, false)]
    [InlineData(UnixFileMode.UserExecute, true)]
    public void A_source_that_lets_its_files_be_found_will_do(UnixFileMode mode, bool willDo)
    {
        using var workspace = new TempWorkspace();
        using var reopens = TempWorkspace.TryClose(workspace.Source);
        if (reopens is null || OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(workspace.Source, mode);

        Assert.Equal(willDo ? null : SortPathProblemCode.NotReadable, SortPathValidator.ValidateSource(workspace.Source)?.Code);
    }

    /// <summary>OpenAudible's folder is only ever read, whatever name it is reached by.</summary>
    [Theory]
    [InlineData("link-to-source", true)]
    [InlineData("link-to-source/new/deep", true)]
    [InlineData("link-to-inside", true)]
    [InlineData("link-to-inside/new", true)]
    [InlineData("source/link-out", true)]
    [InlineData("link-to-link", true)]
    [InlineData("link-to-destination", false)]
    [InlineData("link-to-destination/new", false)]
    public void A_link_does_not_get_a_destination_into_the_source(string destination, bool isRefused)
    {
        using var workspace = new TempWorkspace();
        var inside = Directory.CreateDirectory(Path.Combine(workspace.Source, "inside")).FullName;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(workspace.Root, "link-to-source"), workspace.Source);
            Directory.CreateSymbolicLink(Path.Combine(workspace.Root, "link-to-inside"), inside);
            Directory.CreateSymbolicLink(Path.Combine(workspace.Root, "link-to-link"), "link-to-source");
            Directory.CreateSymbolicLink(Path.Combine(workspace.Root, "link-to-destination"), workspace.Destination);
            Directory.CreateSymbolicLink(Path.Combine(workspace.Source, "link-out"), workspace.Destination);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            return; // Only some accounts may make links there.
        }

        var path = Path.Combine(workspace.Root, destination);

        Assert.Equal(isRefused, SortPathValidator.InspectDestination(workspace.Source, path)?.Code == SortPathProblemCode.DestinationInsideSource);

        // The same when it is the source that is given by the link.
        var linkedSource = Path.Combine(workspace.Root, "link-to-source");
        Assert.Equal(isRefused && destination != "source/link-out",
            SortPathValidator.InspectDestination(linkedSource, path)?.Code == SortPathProblemCode.DestinationInsideSource);
    }

    private static void AssertProblem(SortPathField field, SortPathProblemCode code, SortPathProblem? problem)
    {
        Assert.NotNull(problem);
        Assert.Equal(field, problem.Field);
        Assert.Equal(code, problem.Code);
        Assert.False(string.IsNullOrWhiteSpace(problem.Message));
    }

    private static string WriteCsv(TempWorkspace workspace)
    {
        var path = Path.Combine(workspace.Root, "books.csv");
        File.WriteAllText(path, "Title,Author,File name\n");
        return path;
    }
}
