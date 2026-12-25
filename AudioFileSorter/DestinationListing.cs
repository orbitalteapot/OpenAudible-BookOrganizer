namespace AudioFileSorter;

/// <summary>
/// What the destination held when planning started, each folder listed at most once. Planning
/// writes nothing, so the disk does not change under it, and on a network share every listing saved
/// is a round trip saved. A folder that cannot be read lists as empty rather than failing the sort.
/// Folder names are looked up without regard to case, as a case-insensitive disk (Windows, macOS,
/// most NAS shares) holds one folder however it is spelled; but a folder spelled exactly as asked
/// comes first, as on a case-sensitive disk "Foo" and "foo" beside it are two folders, maybe two books'.
/// What is no one's (see <see cref="IsNoOnes"/>) is not listed.
/// </summary>
internal sealed class DestinationListing
{
    private static readonly StringComparer NameComparer = StringComparer.FromComparison(PathSanitizer.PathComparison);

    // As the disk tells folders apart: on a case-sensitive one "Author/Foo" and "Author/foo" are listed each on its own.
    private readonly Dictionary<string, (string[] Folders, string[] Files)> _listings = new(NameComparer);

    /// <summary>
    /// What macOS, Windows, and the NAS systems of Synology and QNAP keep of their own in a folder they have shown or indexed. Not every
    /// hidden name: a person puts an ".ignore" beside a book to keep it out of a player.
    /// </summary>
    private static readonly string[] SystemNames = [".DS_Store", ".AppleDouble", "Thumbs.db", "desktop.ini", "@eaDir", ".@__thumb"];

    /// <summary>
    /// Whether a name is that of a file or folder that is no book's and that no person put there: one of the system's, or what a sort was still
    /// writing when it was killed. Also the hidden file in which macOS keeps what belongs to another, on a disk that has no place
    /// for it (exFAT, FAT, many network shares): "._Dune.m4b" beside "Dune.m4b". It ends as audio does, and is none.
    /// </summary>
    public static bool IsNoOnes(string name) =>
        name.StartsWith("._", StringComparison.Ordinal) || name.EndsWith(LiveFiles.PartialFileSuffix, StringComparison.Ordinal) ||
        SystemNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the folders in <paramref name="folder"/>, spelled as on disk, in ordinal order.</summary>
    public string[] Folders(string folder) => List(folder).Folders;

    /// <summary>Whether <paramref name="parent"/> holds a folder of <paramref name="name"/>, spelled any way.</summary>
    public bool HasFolder(string parent, string name) => Folders(parent).Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the files in <paramref name="folder"/>, in ordinal order.</summary>
    public string[] Files(string folder) => List(folder).Files;

    public List<string> AudioFiles(string folder) => FilesOfType(folder, SourceFileLocator.AudioExtensions);

    /// <summary>The files in <paramref name="folder"/> library tools take for a book's: its audio, and PDFs.</summary>
    public List<string> BookFiles(string folder) => FilesOfType(folder, [.. SourceFileLocator.AudioExtensions, ".pdf"]);

    /// <summary>Whether a folder in <paramref name="folder"/> holds audio, whoever put it there.</summary>
    public bool HoldsFoldersWithAudio(string folder) => Folders(folder).Any(name => AudioFiles(Path.Combine(folder, name)).Count > 0);

    /// <summary>
    /// Whether <paramref name="folder"/> is not there, or holds nothing but what is <see cref="IsNoOnes">no one's</see>, and folders
    /// of which that is true too. False when it cannot be told, and for a file.
    /// </summary>
    public static bool IsVacant(string folder)
    {
        try
        {
            return !Path.Exists(folder) || Directory.EnumerateFileSystemEntries(folder)
                .All(entry => IsNoOnes(Path.GetFileName(entry)) || (Directory.Exists(entry) && IsVacant(entry)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// <paramref name="name"/> inside <paramref name="parent"/>, spelled as the folder on disk is when there is one: the
    /// folder spelled exactly so, or else one spelled otherwise, which a case-insensitive disk holds under either name.
    /// </summary>
    public string Spelled(string parent, string name)
    {
        var names = Folders(parent);
        var spelled = names.FirstOrDefault(folder => string.Equals(folder, name, StringComparison.Ordinal))
                      ?? names.FirstOrDefault(folder => string.Equals(folder, name, StringComparison.OrdinalIgnoreCase));
        return Path.Combine(parent, spelled ?? name);
    }

    private List<string> FilesOfType(string folder, string[] extensions)
    {
        return Files(folder)
            .Where(name => extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            .Select(name => Path.Combine(folder, name))
            .ToList();
    }

    private (string[] Folders, string[] Files) List(string folder)
    {
        if (!_listings.TryGetValue(folder, out var listing))
        {
            listing = (Names(folder, Directory.EnumerateDirectories).Order(StringComparer.Ordinal).ToArray(),
                       Names(folder, Directory.EnumerateFiles).Order(StringComparer.Ordinal).ToArray());
            _listings[folder] = listing;
        }

        return listing;
    }

    private static string[] Names(string folder, Func<string, IEnumerable<string>> enumerate)
    {
        try
        {
            return Directory.Exists(folder)
                ? enumerate(folder).Select(Path.GetFileName).OfType<string>().Where(name => !IsNoOnes(name)).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
