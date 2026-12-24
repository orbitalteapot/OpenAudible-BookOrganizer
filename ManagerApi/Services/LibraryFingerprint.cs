namespace ManagerApi.Services;

/// <summary>
/// What the library export and the source folder hold, small enough to keep in the settings file:
/// a digest of the names, sizes and dates of the files, never of what is in them.
/// </summary>
/// <param name="ExportPath">The export <paramref name="Export"/> is about.</param>
/// <param name="Export">Its size and date.</param>
/// <param name="SourcePath">The source folder the rest is about.</param>
/// <param name="Files">A digest of the audio and PDF files with something in them. Empty when there are none.</param>
/// <param name="Images">The same for the images a cover can be. Null while covers are not copied, so they do not matter.</param>
/// <param name="EmptyFiles">
/// The audio and PDF files with nothing in them, by path: downloads that have only just started, or that
/// failed long ago. Kept by name to tell the one from the other (see <see cref="LibraryWatch"/>).
/// </param>
public sealed record LibraryFingerprint(
    string ExportPath,
    string Export,
    string SourcePath,
    string Files,
    string? Images,
    IReadOnlyList<string> EmptyFiles)
{
    /// <summary>Whether both hold the same export and files.</summary>
    public bool HoldsSameAs(LibraryFingerprint other) =>
        Export == other.Export && Files == other.Files && Images == other.Images;

    /// <summary>
    /// This one, with the parts that <paramref name="current"/> is not about the same thing for taken from it.
    /// Choosing another export or source folder, or turning covers on, is a choice and not new books: what
    /// is there at that moment is where watching starts from. The other parts are kept, so new books that
    /// had already arrived in them still count.
    /// </summary>
    public LibraryFingerprint StartingOver(LibraryFingerprint current)
    {
        var next = this;
        if (ExportPath != current.ExportPath)
        {
            next = next with { ExportPath = current.ExportPath, Export = current.Export };
        }

        if (SourcePath != current.SourcePath)
        {
            return next with { SourcePath = current.SourcePath, Files = current.Files, Images = current.Images, EmptyFiles = current.EmptyFiles };
        }

        return Images is null != current.Images is null ? next with { Images = current.Images } : next;
    }
}
