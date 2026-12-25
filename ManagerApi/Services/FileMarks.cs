using System.Runtime.InteropServices;

namespace ManagerApi.Services;

/// <summary>
/// The files a look at the library found, by the folder they are in, each as eight bytes of a digest of its
/// path, size and date: enough to tell a file that came or changed from one that went, at a tenth of what
/// the names take.
/// </summary>
/// <param name="Files">The audio and PDF files. Only folders that have any.</param>
/// <param name="Images">The images a cover can be. Empty while covers are not copied.</param>
public sealed record FileMarks(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyDictionary<string, byte[]> Images)
{
    /// <summary>Whether every file here is in <paramref name="known"/> as well.</summary>
    public bool AreAllIn(FileMarks known) => AreAllIn(Files, known.Files) && AreAllIn(Images, known.Images);

    /// <summary>These, and those of <paramref name="other"/> in the folders there is nothing in here, except for <paramref name="source"/>.</summary>
    public FileMarks FilledFrom(FileMarks other, string source) =>
        new(FilledFrom(Files, other.Files, source), FilledFrom(Images, other.Images, source));

    private static bool AreAllIn(IReadOnlyDictionary<string, byte[]> found, IReadOnlyDictionary<string, byte[]> known)
    {
        return found.All(folder => known.TryGetValue(folder.Key, out var before) && IsSubset(folder.Value, before));

        static bool IsSubset(byte[] marks, byte[] others) =>
            Split(marks).ToArray().ToHashSet().IsSubsetOf(Split(others).ToArray());

        static ReadOnlySpan<ulong> Split(byte[] marks) => MemoryMarshal.Cast<byte, ulong>(marks);
    }

    private static IReadOnlyDictionary<string, byte[]> FilledFrom(
        IReadOnlyDictionary<string, byte[]> marks, IReadOnlyDictionary<string, byte[]> others, string source)
    {
        return marks.Concat(others.Where(folder => folder.Key != source && !marks.ContainsKey(folder.Key))).ToDictionary(StringComparer.Ordinal);
    }
}
