using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// What sorting one book does to the destination. Everything that decides what to do with a book asks and
/// acts through this, so a sort (<see cref="LiveFiles"/>) and a preview (<see cref="PreviewFiles"/>) run the
/// very same decisions, and what a preview says is what the sort then does.
///
/// The source is only ever read, by either.
/// </summary>
internal abstract class DestinationFiles
{
    /// <summary>The folders this book's files were moved out of, in order.</summary>
    public List<string> LeftFolders { get; } = [];

    /// <summary>The folders that were not there and were made for this book.</summary>
    public List<string> CreatedFolders { get; } = [];

    /// <summary>What was copied for the book, in bytes.</summary>
    public long BytesWritten { get; protected set; }

    /// <exception cref="IOException">It cannot be created.</exception>
    /// <exception cref="SortPathException">The destination is no longer the folder the sort began with.</exception>
    public abstract void CreateFolder(string folder);

    public abstract bool Exists(string file);

    /// <summary>Where on the disk what <paramref name="file"/> holds can be read, given that it <see cref="Exists"/>.</summary>
    public abstract string Readable(string file);

    /// <summary>Moves a file within the destination. Never replaces one.</summary>
    /// <param name="source">The book's file in the source folder that <paramref name="from"/> is a copy of, if any.</param>
    /// <returns>
    /// False when <paramref name="from"/> turned out to be <paramref name="source"/> itself, reached another way,
    /// as through a second mount of the source folder. It is left where it was.
    /// </returns>
    public abstract Task<bool> MoveAsync(string from, string to, string? source, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes <paramref name="from"/>, whose move to <paramref name="to"/> was cut short once the copy there was made, given
    /// that both hold the same.
    /// </summary>
    /// <returns>False when it cannot be, or they turned out to be one file, reached in two ways. It is left as it was.</returns>
    public abstract bool FinishMove(string from, string to);

    /// <summary>Copies a file of the source folder into place.</summary>
    /// <param name="mayReplace">
    /// Asked once the copy is made, which can take minutes, whether the file at <paramref name="destination"/> is still the
    /// one the sort may replace. Null when nothing was there.
    /// </param>
    /// <returns>What was written, or null when there is a file by now that may not be replaced: it is left alone.</returns>
    public abstract Task<ContentStamp?> CopyAsync(string source, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken);

    /// <summary>Whether the sort has found the disk full.</summary>
    public DiskSpace? Space { get; set; }

    /// <summary>Renames a file that is about to be replaced to <paramref name="aside"/>, which is free.</summary>
    public abstract void KeepAside(string file, string aside);

    /// <summary>Undoes <see cref="KeepAside"/>, if it can be: where it stays otherwise, it is as safe.</summary>
    public virtual void PutBack(string aside, string file)
    {
        try
        {
            File.Move(aside, file, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What went wrong with the new file is what is told of.
        }
    }

    /// <summary>What <paramref name="file"/> is to be called when it is kept beside the one that replaces it. No player takes it for audio.</summary>
    public string NameToKeepAside(string file) => Enumerable.Range(1, int.MaxValue)
        .Select(attempt => $"{file}{(attempt == 1 ? "" : $" ({attempt})")}.previous")
        .First(name => !Exists(name) && !Path.Exists(name));

    /// <summary>
    /// A link in the source folder is not followed: it may lead into the library, to a file the sort then moves or replaces.
    /// </summary>
    protected static void RefuseLink(string source)
    {
        if (SourceFileLocator.IsLink(source))
        {
            throw new IOException($"{source} is a symbolic link, and only the file itself is copied. Put that in the source folder instead.");
        }
    }

    /// <summary>Writes <paramref name="content"/> into place. Otherwise as <see cref="CopyAsync"/>.</summary>
    public abstract Task<ContentStamp?> WriteAsync(byte[] content, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the disk only has <paramref name="file"/> under another spelling of its name. On a share that passes over case "It.m4b" is
    /// there once "IT.m4b" is, and it is not a file of its own.
    /// </summary>
    public static bool IsSpelledOtherwise(string file)
    {
        try
        {
            return File.Exists(file) &&
                   !Directory.EnumerateFiles(Path.GetDirectoryName(file)!).Contains(file, StringComparer.FromComparison(PathSanitizer.PathComparison));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether a folder in <paramref name="folder"/>, other than <paramref name="except"/>, holds audio.</summary>
    public bool HoldsBookFolders(string folder, string? except)
    {
        return Directory.Exists(folder) && Directory.EnumerateDirectories(folder)
            .Where(inner => !string.Equals(inner, except, PathSanitizer.PathComparison))
            .Any(inner => Directory.EnumerateFiles(inner).Any(file =>
                SourceFileLocator.IsAudioFile(file) && !DestinationListing.IsNoOnes(Path.GetFileName(file)) && Exists(file)));
    }
}

/// <summary>Does it.</summary>
/// <param name="manifest">The destination's record, on the disk since before the sort began.</param>
internal class LiveFiles(LibraryManifest manifest) : DestinationFiles
{
    private const int CopyBufferSize = 81920;

    /// <summary>What a file is called until it is complete, after its name.</summary>
    internal const string PartialFileSuffix = ".oabo-partial";

    /// <summary>What Linux and macOS alike answer when asked to rename a file into another file system.</summary>
    private const int CrossDeviceLink = 18;

    /// <summary>Takes the bytes of a new file, in order.</summary>
    private delegate ValueTask Append(ReadOnlyMemory<byte> bytes);

    /// <summary>
    /// Looks first that the destination is still the one the sort began with. A drive that goes in the middle of a
    /// sort can leave the empty folder it was mounted on, and creating the book's folder there would sort
    /// the rest of the library onto the system disk.
    /// </summary>
    public override void CreateFolder(string folder)
    {
        manifest.ThrowIfGoneFromDisk();
        for (var path = folder; path is not null && !Directory.Exists(path); path = Path.GetDirectoryName(path))
        {
            CreatedFolders.Add(path);
        }

        Directory.CreateDirectory(folder);
    }

    public override bool Exists(string file) => File.Exists(file);

    public override string Readable(string file) => file;

    public override async Task<bool> MoveAsync(string from, string to, string? source, CancellationToken cancellationToken)
    {
        var hadSource = File.Exists(source);
        await RenameOrMoveAcrossAsync(from, to, cancellationToken);
        if (hadSource && !File.Exists(source))
        {
            // The same file under another name: moving it took it out of the source, which is only ever read.
            await RenameOrMoveAcrossAsync(to, from, CancellationToken.None);
            return false;
        }

        LeftFolders.Add(Path.GetDirectoryName(Path.GetFullPath(from))!);
        return true;
    }

    public override bool FinishMove(string from, string to)
    {
        try
        {
            var aside = from + PartialFileSuffix;
            File.Move(from, aside, overwrite: true);
            if (FileComparison.Stamp(to) is null)
            {
                // One file after all, on a disk where FileComparison.AreHeldAsOne does not tell.
                File.Move(aside, from, overwrite: false);
                return false;
            }

            File.Delete(aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        LeftFolders.Add(Path.GetDirectoryName(Path.GetFullPath(from))!);
        return true;
    }

    public override void KeepAside(string file, string aside) => File.Move(file, aside, overwrite: false);

    private static async Task RenameOrMoveAcrossAsync(string from, string to, CancellationToken cancellationToken)
    {
        if (!TryRename(from, to))
        {
            await MoveAcrossAsync(from, to, cancellationToken);
        }
    }

    /// <summary>
    /// Renames a file, and says false when it would have to go to another file system, as when an author's folder is a
    /// mount of its own. <see cref="File.Move(string, string)"/> then copies straight to the final name, and a disk
    /// that fills up part way, or an app that is killed, leaves half a book under it that passes for the book.
    /// </summary>
    private static bool TryRename(string from, string to)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows deletes what a failed copy of its own has left.
            File.Move(from, to, overwrite: false);
            return true;
        }

        try
        {
            // It moves files too, and only ever renames.
            Directory.Move(from, to);
            return true;
        }
        catch (IOException ex) when (ex.HResult == CrossDeviceLink)
        {
            return false;
        }
    }

    /// <summary>Copies the file as a book is copied, and deletes the original once the copy is safely in place.</summary>
    private static async Task MoveAcrossAsync(string from, string to, CancellationToken cancellationToken)
    {
        var before = FileStamp(from);
        var copied = await ReplaceAsync(
            to, append => ReadAsync(from, append, "It changed while it was being moved.", cancellationToken), mayReplace: null, before.LastWriteUtc);
        if (copied is null)
        {
            throw new IOException($"The file '{to}' already exists.");
        }

        if (FileStamp(from) == before)
        {
            File.Delete(from);
        }
    }

    /// <summary>
    /// The source is shared for writing, because OpenAudible may be working on it. A copy taken
    /// while it changed is only part of a book, so it never replaces anything: the book is copied
    /// again on the next sort, once the file has settled.
    /// </summary>
    public override async Task<ContentStamp?> CopyAsync(string source, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
    {
        RefuseLink(source);
        Space?.ThrowIfTooSmallFor(source, destination);
        const string changed = "The file in the source folder changed while it was being copied, as it does while OpenAudible " +
                               "is still writing it. It is copied again on the next sort.";

        return Counted(await ReplaceAsync(destination, append => ReadAsync(source, append, changed, cancellationToken), mayReplace));
    }

    public override async Task<ContentStamp?> WriteAsync(byte[] content, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Counted(await ReplaceAsync(destination, append => append(content).AsTask(), mayReplace));
    }

    private ContentStamp? Counted(ContentStamp? written)
    {
        BytesWritten += written?.Size ?? 0;
        return written;
    }

    /// <exception cref="IOException">The file changed while it was read, with <paramref name="changedMessage"/>.</exception>
    private static async Task ReadAsync(string file, Append append, string changedMessage, CancellationToken cancellationToken)
    {
        var before = FileStamp(file);
        var length = 0L;
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            await using var stream = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 0,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            while (await stream.ReadAsync(buffer, cancellationToken) is var read and > 0)
            {
                await append(buffer.AsMemory(0, read));
                length += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (length != before.Length || FileStamp(file) != before)
        {
            throw new IOException(changedMessage);
        }
    }

    /// <summary>
    /// Writes to a temporary file in the destination folder and renames it into place, so an
    /// interrupted run (cancel, crash, full disk) can never leave a half written book behind that
    /// a later run would mistake for a complete one.
    /// </summary>
    /// <param name="write">Appends what the file is to hold.</param>
    /// <param name="lastWriteUtc">When the file is to have been last written, or null for now.</param>
    /// <returns>What was written, or null when a file is there by now that may not be replaced.</returns>
    private static async Task<ContentStamp?> ReplaceAsync(string destination, Func<Append, Task> write, Func<bool>? mayReplace, DateTime? lastWriteUtc = null)
    {
        var partialFile = destination + PartialFileSuffix;

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var stream = new FileStream(
                             partialFile, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await write(bytes =>
                {
                    hash.AppendData(bytes.Span);
                    return stream.WriteAsync(bytes);
                });

                // On the disk before the rename replaces the old copy: without it, a power cut or an
                // unplugged drive can leave an empty or truncated book where the good copy was on
                // file systems that do not order the two (exFAT, NTFS-3g, XFS, many network shares).
                stream.Flush(flushToDisk: true);
            }

            if (lastWriteUtc is { } time)
            {
                TrySetLastWriteTime(partialFile, time);
            }

            // Before it gets the name a person may find it by: what it holds from then on may be theirs.
            var written = FileComparison.Stamp(partialFile, storedAs: destination)
                          ?? throw new IOException("The copy could not be read back.");
            if (!TryPutInPlace(partialFile, destination, mayReplace))
            {
                TryDelete(partialFile);
                return null;
            }

            return written with { Hash = Convert.ToHexStringLower(hash.GetHashAndReset()) };
        }
        catch
        {
            TryDelete(partialFile);
            throw;
        }
    }

    private static void TrySetLastWriteTime(string file, DateTime timeUtc)
    {
        try
        {
            File.SetLastWriteTimeUtc(file, timeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Some network shares keep no time but their own, which is no reason to leave the book where it was.
        }
    }

    /// <summary>
    /// Whatever was found at <paramref name="destination"/> before, a person or another program may have put a file there,
    /// or changed the one that was, in the minutes the copy took. So it only replaces the very file it was to
    /// replace, and otherwise takes the place only when it is free.
    /// </summary>
    private static bool TryPutInPlace(string partialFile, string destination, Func<bool>? mayReplace)
    {
        if (mayReplace?.Invoke() == true)
        {
            File.Move(partialFile, destination, overwrite: true);
            return true;
        }

        try
        {
            File.Move(partialFile, destination, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(destination))
        {
            return false;
        }
    }

    /// <summary>A file's size and when it was last written, which change whenever anything writes to it.</summary>
    private static (long Length, DateTime LastWriteUtc) FileStamp(string path)
    {
        var info = new FileInfo(path);
        return (info.Length, info.LastWriteTimeUtc);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover .oabo-partial file is overwritten by the next run.
        }
    }
}

/// <summary>What a preview has moved so far, by where it still is on the disk. Safe to use from several threads.</summary>
internal sealed class MovedAwayFiles
{
    private readonly ConcurrentDictionary<string, bool> _files = new(StringComparer.FromComparison(PathSanitizer.PathComparison));
    private readonly ConcurrentDictionary<string, bool> _keys = new(StringComparer.Ordinal);

    public void Add(string file)
    {
        _files[file] = true;
        _keys[PathSanitizer.AnyDisksKey(file)] = true;
    }

    public void Remove(string file) => _files.TryRemove(file, out _);

    /// <summary>Whether that is the file the disk gives for <paramref name="file"/>, which may be another spelling of its name.</summary>
    public bool Contains(string file) =>
        _files.ContainsKey(file) || (_keys.ContainsKey(PathSanitizer.AnyDisksKey(file)) && DestinationFiles.IsSpelledOtherwise(file));
}

/// <summary>
/// Only remembers what a sort would have done, and answers as the disk would after it. The planner gives
/// every book a folder of its own, so one book never depends on what is done for another, except for one
/// that waits for others to leave a folder: hence <paramref name="movedAway"/>, shared by the whole preview.
/// </summary>
/// <param name="movedAway">The files the preview has moved so far, by where they are on the disk.</param>
internal sealed class PreviewFiles(MovedAwayFiles movedAway) : DestinationFiles
{
    /// <summary>What the book's moves and copies would have put in the destination, and where on the disk that can be read.</summary>
    private readonly Dictionary<string, string> _arrived = new(StringComparer.FromComparison(PathSanitizer.PathComparison));

    public override void CreateFolder(string folder)
    {
        for (var path = folder; path is not null && !Directory.Exists(path); path = Path.GetDirectoryName(path))
        {
            if (File.Exists(path))
            {
                throw new IOException($"There is a file where the folder '{path}' should be.");
            }
        }
    }

    public override bool Exists(string file) => _arrived.ContainsKey(file) || (!movedAway.Contains(file) && File.Exists(file));

    public override string Readable(string file) => _arrived.GetValueOrDefault(file, file);

    public override Task<bool> MoveAsync(string from, string to, string? source, CancellationToken cancellationToken)
    {
        RefuseFolder(to);
        _arrived[to] = Readable(from);
        _arrived.Remove(from);
        movedAway.Remove(to);
        return Task.FromResult(FinishMove(from, to));
    }

    public override bool FinishMove(string from, string to)
    {
        movedAway.Add(from);
        LeftFolders.Add(Path.GetDirectoryName(Path.GetFullPath(from))!);
        return true;
    }

    public override Task<ContentStamp?> CopyAsync(string source, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RefuseFolder(destination);

        RefuseLink(source);

        // Opened, so a file that cannot be read shows up now and not when the sort gets to it.
        using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 1);
        _arrived[destination] = source;
        return Written(stream.Length);
    }

    public override Task<ContentStamp?> WriteAsync(byte[] content, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RefuseFolder(destination);
        _arrived[destination] = destination;
        return Written(content.Length);
    }

    public override void KeepAside(string file, string aside)
    {
    }

    /// <summary>Nothing is kept of a preview, so what the file would hold is not worked out.</summary>
    private Task<ContentStamp?> Written(long size)
    {
        BytesWritten += size;
        return Task.FromResult<ContentStamp?>(new ContentStamp(size, string.Empty));
    }

    private static void RefuseFolder(string file)
    {
        if (Directory.Exists(file))
        {
            throw new IOException($"There is a folder where the file '{file}' should be.");
        }
    }
}
