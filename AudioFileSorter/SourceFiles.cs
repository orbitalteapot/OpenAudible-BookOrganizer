namespace AudioFileSorter;

/// <summary>
/// The files a sort copies from, for recognizing one met in the destination. The source folder can lie in the
/// destination, and be named like an author there, and an export can name files anywhere. A book's download is
/// its own content, so by that alone it would be moved into the book's folder as an old copy, and the source is only
/// ever read.
/// </summary>
internal sealed class SourceFiles
{
    private static readonly StringComparer PathComparer = StringComparer.FromComparison(PathSanitizer.PathComparison);

    private readonly RealPaths _real;
    private readonly string? _root;
    private readonly HashSet<string> _files;
    private readonly HashSet<string> _folders;

    /// <param name="files">The files of the books in the export, wherever they were found.</param>
    public SourceFiles(string sourceRoot, IEnumerable<string> files)
    {
        _real = new RealPaths(sourceRoot);
        _root = _real.Folder(sourceRoot);
        _files = files.Select(_real.File).ToHashSet(PathComparer);
        _folders = _files.Select(Path.GetDirectoryName).OfType<string>().Append(_root).ToHashSet(PathComparer);
    }

    private SourceFiles()
    {
        _real = new RealPaths(null);
        _files = _folders = [];
    }

    /// <summary>Of a sort that has not looked for its files yet.</summary>
    public static SourceFiles None { get; } = new();

    /// <summary>Whether <paramref name="file"/> is a book's download, or lies in the source folder beside them.</summary>
    public bool Contains(string file)
    {
        var path = _real.File(file);
        return _files.Contains(path) || PathComparer.Equals(Path.GetDirectoryName(path), _root);
    }

    /// <summary>Whether <paramref name="folder"/> is the source folder, or one a book's download is in.</summary>
    public bool AreIn(string folder) => _folders.Contains(_real.Folder(folder));

    /// <summary>Whether <paramref name="folder"/> is the source folder, or one inside it.</summary>
    public bool Cover(string folder)
    {
        var path = _real.Folder(folder);
        return _root is not null && (PathComparer.Equals(path, _root) || PathSanitizer.IsWithin(_root, path));
    }

    /// <summary>Whether <paramref name="file"/> and <paramref name="other"/> are one file, reached in two ways.</summary>
    public bool AreOne(string file, string other) => PathComparer.Equals(_real.File(file), _real.File(other));
}
