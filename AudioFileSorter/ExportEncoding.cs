using System.Buffers;
using System.Text;

namespace AudioFileSorter;

/// <summary>
/// Tells how the text of an export is encoded. OpenAudible writes UTF-8, but a spreadsheet can save it back in the
/// Windows code page: read as UTF-8, every accented letter of that is lost, and the next sort would rename the
/// folder of every author and book that has one to match.
/// </summary>
internal static class ExportEncoding
{
    private const int BufferSize = 81920;

    /// <summary>
    /// The encoding to open the file with, which a byte order mark in it overrules, and what to tell the person
    /// when it is not the UTF-8 it should be.
    ///
    /// One damaged letter does not make a file another encoding, nor does it make it UTF-8 that a pair of letters in
    /// another happens to look like one, as "ß’" does: most of them decide. What is not UTF-8 is read as Windows-1252,
    /// the code page of western Europe and the Americas. That may be the wrong one, so it is said either way.
    /// </summary>
    public static async Task<(Encoding Encoding, string? Warning)> DetectAsync(string path, CancellationToken cancellationToken)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var (valid, invalid) = await CountAsync(path, cancellationToken);
        if (invalid == 0)
        {
            return (utf8, null);
        }

        return invalid > valid
            ? (
                CodePagesEncodingProvider.Instance.GetEncoding(1252)!,
                "The export is not saved as UTF-8, as OpenAudible saves it, so it was read as Windows text (code page 1252). Check that " +
                "accented letters look right before sorting, or export the library from OpenAudible again.")
            : (
                utf8,
                "Some letters in the export are damaged and show as \uFFFD. Books that have them would be renamed to match, so " +
                "export the library from OpenAudible again before sorting.");
    }

    /// <summary>
    /// How many characters beyond ASCII the file holds as UTF-8 writes them, and how many it holds that are none. None of
    /// either in a file whose byte order mark says it is UTF-16 or UTF-32.
    /// </summary>
    private static async Task<(long Valid, long Invalid)> CountAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var (valid, invalid) = (0L, 0L);
        var buffer = new byte[BufferSize];
        var read = await stream.ReadAtLeastAsync(buffer, 4, throwOnEndOfStream: false, cancellationToken);
        if (buffer.AsSpan(0, read) is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] or [0, 0, 0xFE, 0xFF, ..])
        {
            return (0, 0);
        }

        var kept = 0;
        while (read > 0)
        {
            kept = Count(buffer.AsSpan(0, kept + read), isLast: false, ref valid, ref invalid);
            read = await stream.ReadAsync(buffer.AsMemory(kept), cancellationToken);
        }

        Count(buffer.AsSpan(0, kept), isLast: true, ref valid, ref invalid);
        return (valid, invalid);
    }

    /// <summary>Counts what <paramref name="bytes"/> hold, moves a character cut off at their end to the front, and says how long that is.</summary>
    private static int Count(Span<byte> bytes, bool isLast, ref long valid, ref long invalid)
    {
        var rest = bytes;
        while (rest.IndexOfAnyExceptInRange((byte)0, (byte)0x7F) is var start and >= 0)
        {
            rest = rest[start..];
            var status = Rune.DecodeFromUtf8(rest, out _, out var length);
            if (status == OperationStatus.NeedMoreData && !isLast)
            {
                rest.CopyTo(bytes);
                return rest.Length;
            }

            if (status == OperationStatus.Done)
            {
                valid++;
            }
            else
            {
                invalid++;
            }

            rest = rest[length..];
        }

        return 0;
    }
}
