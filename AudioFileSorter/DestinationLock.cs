namespace AudioFileSorter;

/// <summary>
/// Held for the whole of a sort, so that no two ever sort into one destination at once: not the desktop
/// app, the container and the command line on one share either. Two of them would each plan from what the
/// destination held before the other began, and the one to finish last would save its record over the
/// other's.
///
/// It is an open file at the top of the destination that shares with no one, <see cref="FileName"/>. The
/// system lets go of it when the program that has it ends, however it ends, so one a crash or a power
/// cut leaves behind blocks nobody. On a file system that cannot lock, a sort goes ahead without: that is
/// how every sort went before, and each file is still only replaced when it is provably the book's.
/// </summary>
internal sealed class DestinationLock : IDisposable
{
    /// <summary>The leading dot hides it on macOS and Linux, and library tools pass it by everywhere.</summary>
    internal const string FileName = ".openaudible-organizer.lock";

    /// <summary>Tries before taking it that the file system cannot tell one file from another.</summary>
    private const int MaxAttempts = 50;

    /// <summary>Tries at a file that Windows denies access to, and the wait between two.</summary>
    private const int MaxDeniedAttempts = 10;

    private static readonly TimeSpan DeniedWait = TimeSpan.FromMilliseconds(20);

    private readonly string _path;
    private readonly FileStream? _stream;

    private DestinationLock(string path, FileStream? stream)
    {
        _path = path;
        _stream = stream;
    }

    /// <exception cref="SortBusyException">Another sort has it.</exception>
    public static DestinationLock Acquire(string destinationRoot)
    {
        var path = Path.Combine(destinationRoot, FileName);
        for (var attempt = 1; ; attempt++)
        {
            var stream = Open(path);
            if (stream is null || attempt == MaxAttempts || StillNamed(path, stream))
            {
                return new DestinationLock(path, stream);
            }

            // Opened just before the sort that had it deleted it: this is a file no one else will ever open.
            stream.Dispose();
        }
    }

    public void Dispose()
    {
        if (_stream is null)
        {
            return;
        }

        // Windows deletes it with the closing of the file, in one step. Elsewhere it is deleted while still
        // locked: once it is let go, the name may already be another sort's lock.
        if (!OperatingSystem.IsWindows())
        {
            TryDelete(_path);
        }

        _stream.Dispose();
    }

    /// <summary>The file, open and locked, or null when it cannot be locked here at all.</summary>
    private static FileStream? Open(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite);
            }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows() && attempt < MaxDeniedAttempts)
            {
                // Denied is also what Windows says of a file that is just being deleted, by a sort that is done.
                Thread.Sleep(DeniedWait);
            }
            catch (UnauthorizedAccessException)
            {
                // Left behind by another account, as a container running as root does. Reading is enough to lock it.
                return OpenReadOnly(path);
            }
            catch (IOException ex) when (ex is not SortBusyException)
            {
                return null;
            }
        }
    }

    private static FileStream? OpenReadOnly(string path)
    {
        try
        {
            return Open(path, FileMode.Open, FileAccess.Read);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or (IOException and not SortBusyException))
        {
            return null;
        }
    }

    /// <exception cref="SortBusyException">Another sort has it.</exception>
    private static FileStream Open(string path, FileMode mode, FileAccess access)
    {
        // Not deleted on close anywhere but on Windows: .NET deletes by name there, and by then the name can
        // be another sort's lock (see StillNamed).
        var options = OperatingSystem.IsWindows() ? FileOptions.DeleteOnClose : FileOptions.None;
        try
        {
            return new FileStream(path, mode, access, FileShare.None, bufferSize: 1, options);
        }
        catch (IOException ex) when (IsTaken(ex))
        {
            throw new SortBusyException();
        }
    }

    /// <summary>
    /// Whether <paramref name="path"/> still names the file locked. On Linux and macOS a file can be
    /// deleted while it is open, so between opening and locking it the sort that had it may have finished
    /// and deleted it, and a third may since have locked a new one under the name. Told by its length,
    /// which each sort sets at random: it can be asked for by name without opening the file, which would
    /// run into the very lock.
    /// </summary>
    private static bool StillNamed(string path, FileStream stream)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            if (stream.CanWrite)
            {
                stream.SetLength(Random.Shared.Next(1, 1 << 16));
            }

            var named = new FileInfo(path);
            return named.Exists && named.Length == stream.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A full disk, say. The lock is held; only that it is the right file is not proven.
            return File.Exists(path);
        }
    }

    /// <summary>Whether opening failed because another program has the file open.</summary>
    private static bool IsTaken(IOException ex)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int lockViolation = unchecked((int)0x80070021);
        const int wouldBlockOnLinux = 11;
        const int wouldBlockOnMac = 35;

        return OperatingSystem.IsWindows()
            ? ex.HResult is sharingViolation or lockViolation
            : ex.HResult == (OperatingSystem.IsLinux() ? wouldBlockOnLinux : wouldBlockOnMac);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file left behind blocks nobody, and the next sort deletes it.
        }
    }
}
