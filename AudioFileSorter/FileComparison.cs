using System.Buffers;
using System.Security.Cryptography;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Whether two files hold the same book. The update check uses it to decide whether a copy is
/// current, and the planner to tell whose an old file in the destination is, so both judge a file
/// by the same rule.
/// </summary>
internal static class FileComparison
{
    private const int SampleSize = 4096;
    private const int ComparisonBufferSize = 131072;

    /// <summary>
    /// Cheap "is this the same file" check. Comparing every byte of a multi-gigabyte library on
    /// every run is not viable, so size plus three sampled chunks is used instead. It reads a few
    /// kilobytes, so it is synchronous: the planner runs it while it decides where books go.
    /// </summary>
    internal static bool AreSameQuick(string filePath1, string filePath2)
    {
        try
        {
            var fileInfo1 = new FileInfo(filePath1);
            var fileInfo2 = new FileInfo(filePath2);

            if (!fileInfo1.Exists || !fileInfo2.Exists || fileInfo1.Length != fileInfo2.Length)
            {
                return false;
            }

            var length = fileInfo1.Length;
            if (length == 0)
            {
                return true;
            }

            var buffer1 = new byte[SampleSize];
            var buffer2 = new byte[SampleSize];

            using var stream1 = new FileStream(filePath1, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SampleSize);
            using var stream2 = new FileStream(filePath2, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SampleSize);

            foreach (var offset in GetSampleOffsets(length))
            {
                stream1.Seek(offset, SeekOrigin.Begin);
                stream2.Seek(offset, SeekOrigin.Begin);

                var read1 = stream1.ReadAtLeast(buffer1, SampleSize, throwOnEndOfStream: false);
                var read2 = stream2.ReadAtLeast(buffer2, SampleSize, throwOnEndOfStream: false);

                if (read1 != read2 || !buffer1.AsSpan(0, read1).SequenceEqual(buffer2.AsSpan(0, read2)))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false; // Assume the files differ: a copy is retried, and an old file is not taken for the book.
        }
    }

    /// <summary>
    /// What <see cref="AreSameQuick"/> compares of one file, to keep and compare with later: its size and a
    /// hash of the same sampled chunks, and when it was last written. Two files of the same size and sample are
    /// the same to <see cref="AreSameQuick"/>. Null when the file is not there or cannot be read right now.
    ///
    /// A details file (see <see cref="DetailsFile"/>) is hashed whole. It is small, and it is text a person may
    /// well edit: a word changed for one as long, between the chunks, would otherwise be lost to the next sort.
    /// </summary>
    /// <param name="storedAs">The name the file is to have, when it does not have it yet.</param>
    internal static ContentStamp? Stamp(string filePath, string? storedAs = null)
    {
        try
        {
            return ReadStamp(filePath, storedAs ?? filePath);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return null; // Proves nothing, so a file on record is not taken for the book's.
        }
    }

    /// <summary>What keeps <see cref="Stamp"/> from reading a file, in the system's words. Null when nothing does, or no such file is there.</summary>
    internal static string? WhyUnreadable(string filePath)
    {
        try
        {
            ReadStamp(filePath, filePath);
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Whether two paths lead to one file, as through a second mount or an accent spelled otherwise: then it cannot be opened by the
    /// one while it is held for the other alone. Some network shares know no such hold. Also true when either cannot be opened.
    /// </summary>
    internal static bool AreHeldAsOne(string filePath1, string filePath2)
    {
        try
        {
            using var held = new FileStream(filePath1, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 1);
            using var other = new FileStream(filePath2, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 1);
            return false;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return true;
        }
    }

    private static ContentStamp ReadStamp(string filePath, string storedAs)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SampleSize);
        var length = stream.Length;
        var written = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
        if (IsDetailsFile(storedAs))
        {
            return new ContentStamp(length, Convert.ToHexStringLower(SHA256.HashData(stream))) { WrittenUtc = written };
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[SampleSize];
        foreach (var offset in GetSampleOffsets(length))
        {
            stream.Seek(offset, SeekOrigin.Begin);
            var read = stream.ReadAtLeast(buffer, SampleSize, throwOnEndOfStream: false);
            hash.AppendData(buffer, 0, read);
        }

        return new ContentStamp(length, Convert.ToHexStringLower(hash.GetHashAndReset())) { WrittenUtc = written };
    }

    /// <summary>Whether the sample in a file's stamp is a hash of all it holds, so there is nothing more to ask.</summary>
    internal static bool IsSampledWhole(string filePath, long size) => size <= SampleSize || IsDetailsFile(filePath);

    private static bool IsDetailsFile(string filePath) =>
        string.Equals(Path.GetExtension(filePath), DetailsFile.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>A hash of everything the file holds (see <see cref="ContentStamp.Hash"/>), or null when it cannot be read right now.</summary>
    internal static async Task<string?> HashAsync(string filePath, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = OpenWhole(filePath);
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether two times a file was last written are the same, as far as a disk can tell. FAT and exFAT keep them to
    /// two seconds, and FAT in local time, so the same file is hours off once the clocks change, or on a computer in
    /// another time zone: by whole quarters of an hour, which an edit is only by a rare chance.
    /// </summary>
    internal static bool SameTime(DateTime first, DateTime second)
    {
        var tolerance = TimeSpan.FromSeconds(2);
        var quarter = TimeSpan.FromMinutes(15);
        var apart = (first - second).Duration();
        var offQuarter = TimeSpan.FromTicks(apart.Ticks % quarter.Ticks);
        return apart <= TimeSpan.FromHours(26) && (offQuarter <= tolerance || quarter - offQuarter <= tolerance);
    }

    /// <summary>
    /// Byte-for-byte comparison of two files. Used by <see cref="Model.FileComparisonMode.Full"/>, where
    /// the point is to notice a re-released book that happens to be exactly the same size as the
    /// copy already on disk — something the sampled check cannot see.
    ///
    /// Internal rather than private so the "cancel stops it promptly" guarantee can be tested
    /// directly: this is the only unbounded loop in a sort, and on a large library it is where a
    /// cancelled run would otherwise keep grinding.
    /// </summary>
    internal static async Task<bool> AreIdenticalAsync(string filePath1, string filePath2, CancellationToken cancellationToken) =>
        await HashIfIdenticalAsync(filePath1, filePath2, cancellationToken) is not null;

    /// <summary>
    /// As <see cref="AreIdenticalAsync"/>, giving the hash of what both files hold (see <see cref="ContentStamp.Hash"/>), as
    /// every byte passes by anyway, or null when they differ.
    /// </summary>
    internal static async Task<string?> HashIfIdenticalAsync(string filePath1, string filePath2, CancellationToken cancellationToken)
    {
        byte[]? buffer1 = null;
        byte[]? buffer2 = null;

        try
        {
            var fileInfo1 = new FileInfo(filePath1);
            var fileInfo2 = new FileInfo(filePath2);

            if (!fileInfo1.Exists || !fileInfo2.Exists || fileInfo1.Length != fileInfo2.Length)
            {
                return null;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            buffer1 = ArrayPool<byte>.Shared.Rent(ComparisonBufferSize);
            buffer2 = ArrayPool<byte>.Shared.Rent(ComparisonBufferSize);

            await using var stream1 = OpenWhole(filePath1);
            await using var stream2 = OpenWhole(filePath2);

            while (true)
            {
                // Checked here as well as passed to the reads: a whole-file comparison of a large
                // book is many iterations long, and cancellation must not have to wait for the
                // reads to notice it.
                cancellationToken.ThrowIfCancellationRequested();

                var read1 = await stream1.ReadAtLeastAsync(
                    buffer1.AsMemory(0, ComparisonBufferSize), ComparisonBufferSize, throwOnEndOfStream: false, cancellationToken);
                var read2 = await stream2.ReadAtLeastAsync(
                    buffer2.AsMemory(0, ComparisonBufferSize), ComparisonBufferSize, throwOnEndOfStream: false, cancellationToken);

                if (read1 != read2)
                {
                    // The lengths matched a moment ago, so one of the files is being written to
                    // right now. Treat it as different and copy again on this or the next run.
                    return null;
                }

                if (read1 == 0)
                {
                    return Convert.ToHexStringLower(hash.GetHashAndReset());
                }

                if (!buffer1.AsSpan(0, read1).SequenceEqual(buffer2.AsSpan(0, read2)))
                {
                    return null;
                }

                hash.AppendData(buffer1, 0, read1);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return null; // Assume the files differ so the copy is retried.
        }
        finally
        {
            if (buffer1 is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer1);
            }

            if (buffer2 is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer2);
            }
        }
    }

    /// <summary>Whether the file holds exactly <paramref name="content"/>. False when it is not there or cannot be read right now.</summary>
    internal static bool Holds(string filePath, byte[] content)
    {
        try
        {
            return new FileInfo(filePath) is { Exists: true } file && file.Length == content.Length &&
                   File.ReadAllBytes(filePath).AsSpan().SequenceEqual(content);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return false;
        }
    }

    /// <summary>Opened to be read from start to end.</summary>
    private static FileStream OpenWhole(string filePath) => new(
        filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, ComparisonBufferSize,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static bool IsFileSystemError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static IEnumerable<long> GetSampleOffsets(long length)
    {
        yield return 0;

        if (length <= SampleSize)
        {
            yield break;
        }

        var middle = Math.Max(0, (length / 2) - (SampleSize / 2));
        if (middle > 0)
        {
            yield return middle;
        }

        yield return Math.Max(0, length - SampleSize);
    }
}
