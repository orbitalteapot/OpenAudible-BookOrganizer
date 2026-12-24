using System.Collections.Concurrent;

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

    /// <summary>What was copied for the book, in bytes.</summary>
    public long BytesWritten { get; protected set; }

    /// <exception cref="IOException">It cannot be created.</exception>
    public abstract void CreateFolder(string folder);

    public abstract bool Exists(string file);

    /// <summary>Where on the disk what <paramref name="file"/> holds can be read, given that it <see cref="Exists"/>.</summary>
    public abstract string Readable(string file);

    /// <summary>Renames within the destination. Never replaces a file.</summary>
    public abstract void Move(string from, string to);

    /// <summary>Copies a file of the source folder over <paramref name="destination"/>, or into its place.</summary>
    public abstract Task CopyAsync(string source, string destination, CancellationToken cancellationToken);

    /// <summary>Writes <paramref name="content"/> over <paramref name="destination"/>, or into its place.</summary>
    public abstract Task WriteAsync(byte[] content, string destination, CancellationToken cancellationToken);

    /// <summary>Whether a folder in <paramref name="folder"/>, other than <paramref name="except"/>, holds audio.</summary>
    public bool HoldsBookFolders(string folder, string? except)
    {
        return Directory.Exists(folder) && Directory.EnumerateDirectories(folder)
            .Where(inner => !string.Equals(inner, except, PathSanitizer.PathComparison))
            .Any(inner => Directory.EnumerateFiles(inner).Any(file => SourceFileLocator.IsAudioFile(file) && Exists(file)));
    }
}

/// <summary>Does it.</summary>
internal sealed class LiveFiles : DestinationFiles
{
    private const int CopyBufferSize = 81920;
    private const string PartialFileSuffix = ".oabo-partial";

    public override void CreateFolder(string folder) => Directory.CreateDirectory(folder);

    public override bool Exists(string file) => File.Exists(file);

    public override string Readable(string file) => file;

    public override void Move(string from, string to)
    {
        File.Move(from, to, overwrite: false);
        LeftFolders.Add(Path.GetDirectoryName(Path.GetFullPath(from))!);
    }

    /// <summary>
    /// The source is shared for writing, because OpenAudible may be working on it. A copy taken
    /// while it changed is only part of a book, so it never replaces anything: the book is copied
    /// again on the next sort, once the file has settled.
    /// </summary>
    public override Task CopyAsync(string source, string destination, CancellationToken cancellationToken)
    {
        return ReplaceAsync(destination, async stream =>
        {
            var before = FileStamp(source);
            await using (var sourceStream = new FileStream(
                             source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, CopyBufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await sourceStream.CopyToAsync(stream, CopyBufferSize, cancellationToken);
            }

            await stream.FlushAsync(cancellationToken);
            if (stream.Length != before.Length || FileStamp(source) != before)
            {
                throw new IOException(
                    "The file in the source folder changed while it was being copied, as it does while OpenAudible " +
                    "is still writing it. It is copied again on the next sort.");
            }
        }, cancellationToken);
    }

    public override Task WriteAsync(byte[] content, string destination, CancellationToken cancellationToken)
    {
        return ReplaceAsync(destination, stream => stream.WriteAsync(content, cancellationToken).AsTask(), cancellationToken);
    }

    /// <summary>
    /// Writes to a temporary file in the destination folder and renames it into place, so an
    /// interrupted run (cancel, crash, full disk) can never leave a half written book behind that
    /// a later run would mistake for a complete one.
    /// </summary>
    private async Task ReplaceAsync(string destination, Func<FileStream, Task> write, CancellationToken cancellationToken)
    {
        var partialFile = destination + PartialFileSuffix;

        try
        {
            long written;
            await using (var stream = new FileStream(
                             partialFile, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await write(stream);

                // On the disk before the rename replaces the old copy: without it, a power cut or an
                // unplugged drive can leave an empty or truncated book where the good copy was on
                // file systems that do not order the two (exFAT, NTFS-3g, XFS, many network shares).
                stream.Flush(flushToDisk: true);
                written = stream.Length;
            }

            File.Move(partialFile, destination, overwrite: true);
            BytesWritten += written;
        }
        catch
        {
            TryDelete(partialFile);
            throw;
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

/// <summary>
/// Only remembers what a sort would have done, and answers as the disk would after it. The planner gives
/// every book a folder of its own, so one book never depends on what is done for another, except for one
/// that waits for others to leave a folder: hence <paramref name="movedAway"/>, shared by the whole preview.
/// </summary>
/// <param name="movedAway">The files the preview has moved so far, by where they are on the disk.</param>
internal sealed class PreviewFiles(ConcurrentDictionary<string, bool> movedAway) : DestinationFiles
{
    /// <summary>What the book's moves and copies would have put in the destination, and where on the disk that can be read.</summary>
    private readonly Dictionary<string, string> _arrived = new(StringComparer.FromComparison(PathSanitizer.PathComparison));

    /// <summary>What the preview has moved so far, by where it is on the disk, before anything has been.</summary>
    public static ConcurrentDictionary<string, bool> NothingMoved() => new(StringComparer.FromComparison(PathSanitizer.PathComparison));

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

    public override bool Exists(string file) => _arrived.ContainsKey(file) || (!movedAway.ContainsKey(file) && File.Exists(file));

    public override string Readable(string file) => _arrived.GetValueOrDefault(file, file);

    public override void Move(string from, string to)
    {
        RefuseFolder(to);
        _arrived[to] = Readable(from);
        _arrived.Remove(from);
        movedAway[from] = true;
        LeftFolders.Add(Path.GetDirectoryName(Path.GetFullPath(from))!);
    }

    public override Task CopyAsync(string source, string destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RefuseFolder(destination);

        // Opened, so a file that cannot be read shows up now and not when the sort gets to it.
        using (var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 1))
        {
            BytesWritten += stream.Length;
        }

        _arrived[destination] = source;
        return Task.CompletedTask;
    }

    public override Task WriteAsync(byte[] content, string destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RefuseFolder(destination);
        BytesWritten += content.Length;
        _arrived[destination] = destination;
        return Task.CompletedTask;
    }

    private static void RefuseFolder(string file)
    {
        if (Directory.Exists(file))
        {
            throw new IOException($"There is a folder where the file '{file}' should be.");
        }
    }
}
