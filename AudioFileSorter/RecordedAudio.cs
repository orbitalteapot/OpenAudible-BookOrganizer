using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>The audio that the library has on record for the books of an export, to tell one from another whose file has the same name.</summary>
/// <param name="ids">The ids of each book that are its own, such as its ASIN, by its index.</param>
internal sealed class RecordedAudio(IReadOnlyList<List<string>> ids, LibraryManifest manifest)
{
    private readonly ILookup<long, string> _idsBySize = manifest.Books
        .SelectMany(book => book.Value.Files
            .Where(name => SourceFileLocator.IsAudioFile(name) && book.Value.Stamps.ContainsKey(name))
            .Select(name => (book.Value.Stamps[name].Size, Id: book.Key)))
        .ToLookup(audio => audio.Size, audio => audio.Id);

    /// <summary>Whether <paramref name="file"/> holds the audio on record for a book, or null when there is none on record.</summary>
    public bool? IsOf(int index, string file)
    {
        var entries = EntriesOf(index);
        return entries.Count == 0 || FileComparison.Stamp(file) is not { } audio ? null : entries.Any(entry => Holds(entry, audio));
    }

    /// <summary>Whether <paramref name="file"/> holds what is on record for another book, and not for this one, which has audio of its own there.</summary>
    public bool IsOfAnother(int index, string file)
    {
        // Read only when there is audio of that size, which hardly two books have.
        var own = EntriesOf(index);
        if (own.Count == 0 || SizeOf(file) is not { } size || _idsBySize[size].Where(id => !IsOwn(index, id)).ToList() is not { Count: > 0 } others ||
            FileComparison.Stamp(file) is not { } audio)
        {
            return false;
        }

        return !own.Any(entry => Holds(entry, audio)) && others.Any(id => manifest.Get(id) is { } entry && Holds(entry, audio));
    }

    public static bool Holds(ManifestEntry entry, ContentStamp audio) =>
        entry.Files.Where(SourceFileLocator.IsAudioFile).Any(name => entry.Stamps.TryGetValue(name, out var held) && held.LooksLike(audio));

    // What a book left in a folder it moved out of is on record under its id and more (see LibraryManifest.LeftBehindBy).
    private bool IsOwn(int index, string id) => ids[index].Any(own => id == own || id.StartsWith(own + " ", StringComparison.Ordinal));

    private List<ManifestEntry> EntriesOf(int index) =>
        ids[index].Select(manifest.Get).OfType<ManifestEntry>().Where(entry => entry.Files.Any(SourceFileLocator.IsAudioFile)).ToList();

    private static long? SizeOf(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
