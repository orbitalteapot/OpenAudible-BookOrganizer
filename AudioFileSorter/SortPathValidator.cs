using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// The one place the paths a sort needs are checked, so the Sort page, the schedule and the sorter
/// itself all reject the same things with the same words.
/// </summary>
public static class SortPathValidator
{
    private const string WriteProbePrefix = ".oabo-write-test-";

    /// <summary>
    /// Checks the paths in the order a person fixes them: CSV, source, destination. Returns the
    /// first problem, or null when a sort can go ahead.
    ///
    /// Nothing is created unless <paramref name="createDestination"/> is true. A destination that
    /// does not exist is most often an unplugged drive or an unmounted share, and quietly creating
    /// it would copy the whole library onto the internal disk instead.
    /// </summary>
    /// <param name="csvPath">
    /// The export to check, or null to skip the CSV entirely (the sorter is handed the books, not
    /// the file). An empty string is checked, and reported as not set.
    /// </param>
    /// <param name="createDestination">Create a missing destination instead of reporting it.</param>
    public static SortPathProblem? Validate(string? csvPath, string? sourcePath, string? destinationPath, bool createDestination)
    {
        return (csvPath is null ? null : ValidateCsv(csvPath))
               ?? ValidateSource(sourcePath)
               ?? ValidateDestination(sourcePath!, destinationPath, createDestination);
    }

    /// <summary>Checks the library export on its own: set, and a file that exists.</summary>
    public static SortPathProblem? ValidateCsv(string? csvPath)
    {
        if (string.IsNullOrWhiteSpace(csvPath))
        {
            return new SortPathProblem(SortPathField.Csv, SortPathProblemCode.NotSet, "No library export is set.");
        }

        return File.Exists(csvPath) ? null
            : IsClosed(csvPath) ? NotReadable(SortPathField.Csv, "library export", csvPath)
            : new SortPathProblem(SortPathField.Csv, SortPathProblemCode.NotFound, $"The library export was not found: {csvPath}");
    }

    /// <summary>Checks the source folder on its own: set, and a folder that exists and lets its files be found.</summary>
    public static SortPathProblem? ValidateSource(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return new SortPathProblem(SortPathField.Source, SortPathProblemCode.NotSet, "No source folder is set.");
        }

        return Directory.Exists(sourcePath)
            ? HidesFiles(sourcePath) ? NotReadable(SortPathField.Source, "source folder", sourcePath) : null
            : IsClosed(sourcePath) ? NotReadable(SortPathField.Source, "source folder", sourcePath)
            : new SortPathProblem(SortPathField.Source, SortPathProblemCode.NotFound, $"The source folder was not found: {sourcePath}");
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is there and holds nothing at all, as the place of a drive or share does
    /// while it is not mounted. Not a reason to refuse it: it may be new.
    /// </summary>
    public static bool IsEmptyFolder(string? folder)
    {
        try
        {
            return Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Whether this user is kept from finding out what is at <paramref name="path"/>. File.Exists and
    /// Directory.Exists answer false for that too, as if nothing were there.
    /// </summary>
    public static bool IsClosed(string path)
    {
        try
        {
            File.GetAttributes(path);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Whether every book in <paramref name="folder"/> would seem not to be there. Being able to list a folder
    /// is something else: a user can have the one permission without the other.
    /// </summary>
    private static bool HidesFiles(string folder)
    {
        // Any name does, whether or not a file has it.
        if (IsClosed(Path.Combine(folder, LibraryManifest.FileName)))
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        // Windows says "not there" of a name nobody has, whatever the permissions are.
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// The destination checks that only look: set, not the source or inside it, present, and open to this user.
    /// Never creates or writes anything, so it is safe to run whenever a page asks for the status.
    /// Whether the folder can actually be written is only known by writing to it, which
    /// <see cref="Validate"/> does.
    /// </summary>
    /// <param name="sourcePath">The source folder, or null to skip the overlap check.</param>
    public static SortPathProblem? InspectDestination(string? sourcePath, string? destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return Destination(SortPathProblemCode.NotSet, "No destination folder is set.");
        }

        if (!string.IsNullOrWhiteSpace(sourcePath) && PathsOverlap(sourcePath, destinationPath))
        {
            return Destination(
                SortPathProblemCode.DestinationInsideSource,
                "The destination folder cannot be the source folder or a folder inside it.");
        }

        // Of a folder that is there, the file InspectMarker looks for: it would seem to be gone.
        var exists = Directory.Exists(destinationPath);
        if (IsClosed(exists ? Path.Combine(destinationPath, LibraryManifest.FileName) : destinationPath))
        {
            return NotReadable(SortPathField.Destination, "destination folder", destinationPath);
        }

        return exists
            ? null
            : Destination(
                SortPathProblemCode.DestinationMissing,
                "The destination folder does not exist. Is the drive connected?");
    }

    /// <summary>
    /// Whether the destination still holds the manifest sorts leave in it (see <see cref="LibraryManifest"/>).
    /// A folder that exists and can be written is not proof of the library: Docker recreates a
    /// bind-mounted host folder that is missing (an unplugged drive, a NAS share not mounted yet) as an
    /// empty one on the system disk, and a Linux mount point is an empty folder while nothing is mounted
    /// on it. Only meaningful for a folder a sort has left the manifest in before.
    /// </summary>
    public static SortPathProblem? InspectMarker(string destinationPath)
    {
        return File.Exists(Path.Combine(destinationPath, LibraryManifest.FileName))
            ? null
            : Destination(
                SortPathProblemCode.DestinationUnmounted,
                $"The destination folder {destinationPath} no longer holds the {LibraryManifest.FileName} file earlier sorts left in it, " +
                "as happens when the drive or share it is on is not mounted and an empty folder stands in for it. " +
                "Automatic sorts wait for it rather than copy the whole library there. " +
                "If the folder was emptied on purpose, press Start sorting and confirm to sort into it again.");
    }

    private static SortPathProblem? ValidateDestination(string sourcePath, string? destinationPath, bool createDestination)
    {
        var problem = InspectDestination(sourcePath, destinationPath);
        if (problem is { Code: SortPathProblemCode.DestinationMissing } && createDestination)
        {
            try
            {
                Directory.CreateDirectory(destinationPath!);
                problem = null;
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                return NotWritable(ex.Message);
            }
        }

        return problem ?? ProbeWritable(destinationPath!);
    }

    /// <summary>
    /// Proves the destination can be written by writing to it. Permission bits do not tell the
    /// whole story: a read-only NAS share or a full disk only shows up when a write is attempted,
    /// and finding out before the first book beats every book failing one by one.
    /// </summary>
    private static SortPathProblem? ProbeWritable(string destinationPath)
    {
        var probe = Path.Combine(destinationPath, WriteProbePrefix + Guid.NewGuid().ToString("N"));
        try
        {
            // DeleteOnClose removes it even if this process dies before the stream is disposed.
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return null;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            // The system names the file it could not make. The person knows the folder, and a name that is
            // another one every time would make each failed attempt look like a new problem.
            return NotWritable(ex.Message.Replace(Path.GetFullPath(probe), destinationPath));
        }
    }

    /// <summary>
    /// Copying a library into itself (or into a subfolder of itself) makes the source grow while it
    /// is being read, which never terminates cleanly, and leaves things in a folder that is only to be read.
    /// </summary>
    private static bool PathsOverlap(string sourcePath, string destinationPath)
    {
        try
        {
            var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourcePath));
            var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationPath));

            // As they are written as well as where they lead: a link in the source is in it, wherever it leads.
            // The source is known again where a container has it mounted a second time, as the destination.
            var real = new RealPaths(source);
            return Holds(source, destination) || Holds(real.Folder(source), real.Folder(destination));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        // IsWithin, not a prefix test of its own: a source that is a drive root ("D:\", "/")
        // keeps its separator when trimmed, which a hand-made "source + separator" test misses.
        static bool Holds(string source, string destination) =>
            string.Equals(source, destination, PathSanitizer.PathComparison) || PathSanitizer.IsWithin(source, destination);
    }

    private static SortPathProblem Destination(SortPathProblemCode code, string message)
    {
        return new SortPathProblem(SortPathField.Destination, code, message);
    }

    private static SortPathProblem NotReadable(SortPathField field, string noun, string path)
    {
        return new SortPathProblem(field, SortPathProblemCode.NotReadable, $"The organizer has no permission to open the {noun}: {path}");
    }

    private static SortPathProblem NotWritable(string reason)
    {
        return Destination(SortPathProblemCode.NotWritable, $"Cannot write to the destination folder: {reason}");
    }

    private static bool IsFileSystemError(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException;
    }
}
