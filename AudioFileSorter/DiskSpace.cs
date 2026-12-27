namespace AudioFileSorter;

/// <summary>
/// The room on the destination's disk during one sort. Books are copied until the disk itself says that it is full, as what a network share
/// says of its free space is not always true. From then on it is asked first: writing gigabytes for each book that is left, only to
/// delete them again, helps nobody, while smaller books may still fit.
/// </summary>
internal sealed class DiskSpace(string folder)
{
    // What the system answers when a disk, or what a user may have on it, is full.
    private static readonly int[] FullOnWindows = [unchecked((int)0x80070027), unchecked((int)0x80070070), unchecked((int)0x8007050F)];
    private static readonly int[] FullOnLinux = [28, 122];
    private static readonly int[] FullOnMac = [28, 69];

    private volatile bool _isFull;
    private int _booksRefused;

    /// <summary>How many books there was no room for.</summary>
    public int BooksRefused => _booksRefused;

    /// <summary>Whether a book could not be copied for want of room, which is then remembered.</summary>
    public bool Refuses(Exception exception)
    {
        if (exception is not DiskFullException &&
            !(exception is IOException && (OperatingSystem.IsWindows() ? FullOnWindows : OperatingSystem.IsMacOS() ? FullOnMac : FullOnLinux).Contains(exception.HResult)))
        {
            return false;
        }

        _isFull = true;
        Interlocked.Increment(ref _booksRefused);
        return true;
    }

    /// <exception cref="DiskFullException">A disk was found full, and the one of <paramref name="destination"/> has no room for <paramref name="file"/>.</exception>
    public void ThrowIfTooSmallFor(string file, string destination)
    {
        // Not the library's: a folder in it can be on a disk of its own.
        if (_isFull && FreeBytes(Path.GetDirectoryName(destination)!) < new FileInfo(file).Length)
        {
            throw new DiskFullException();
        }
    }

    /// <summary>The room there is, or null when the system does not say. For a folder that is still to be made, where it will be.</summary>
    public long? FreeBytes() => FreeBytes(folder);

    private static long? FreeBytes(string folder)
    {
        try
        {
            var existing = Path.GetFullPath(folder);
            while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent)
            {
                existing = parent;
            }

            return new DriveInfo(existing).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // On Windows a network path without a drive letter is none it can say this of.
            return null;
        }
    }

    private sealed class DiskFullException() : IOException("There is no room left on the disk.");
}
