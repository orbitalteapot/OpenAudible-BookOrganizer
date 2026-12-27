using System.Text.Json.Serialization;

namespace ManagerApi.Services;

/// <summary>
/// What the library export and the source folder hold, small enough to keep in the settings file:
/// a digest of the names, sizes and dates of the files, never of what is in them.
/// </summary>
/// <param name="ExportPath">The export <paramref name="Export"/> is about.</param>
/// <param name="Export">Its size and date. See also <see cref="Books"/>.</param>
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
    /// <summary>
    /// The files one by one. They would make the settings file, which is written often, a hundred times as
    /// large, so they are kept beside it (see <see cref="SettingsStore"/>). Null when that has been lost, or
    /// has never been: until the files are next found unchanged, any that are gone then count as a change.
    /// </summary>
    [JsonIgnore]
    public FileMarks? Marks { get; init; }

    /// <summary>
    /// A digest of what the export says of its books that a sort uses. The export's size and date tell quickly that it is the same; when they
    /// are not, this tells whether anything in it is. Null when it could not be read, or was seen by version 4.0.0.
    /// </summary>
    public string? Books { get; init; }

    /// <summary>The same for what only goes in the details files. Null while those are not written, so it does not matter.</summary>
    public string? Details { get; init; }

    /// <summary>
    /// A person has canceled an automatic sort, and with it the books that came while it ran: whatever the next
    /// look finds takes the place of this, and only what comes after that is new.
    /// </summary>
    public bool HoldsUntilNextLook { get; init; }

    /// <summary>
    /// Whether the source folder had books in it <paramref name="earlier"/> and has none now, or there are none
    /// left anywhere. Without the marks of both, books in another folder pass for the source's.
    /// </summary>
    public bool HasEmptySourceSince(LibraryFingerprint earlier) =>
        (Files.Length == 0 && earlier.Files.Length > 0) ||
        (Marks is not null && !Marks.Files.ContainsKey(SourcePath) && earlier.Marks?.Files.ContainsKey(SourcePath) == true);

    /// <summary>Whether both hold the same export and files.</summary>
    public bool HoldsSameAs(LibraryFingerprint other) =>
        HasSameExportAs(other) && Files == other.Files && Images == other.Images;

    private bool HasSameExportAs(LibraryFingerprint other) => Export == other.Export || (Books is not null && Books == other.Books && Details == other.Details);

    /// <summary>Whether nothing was added or changed since <paramref name="earlier"/>. Files that are gone are nothing to sort.</summary>
    public bool HasNothingNewSince(LibraryFingerprint earlier) =>
        HoldsSameAs(earlier) ||
        (HasSameExportAs(earlier) && Marks is not null && earlier.Marks is not null && Marks.AreAllIn(earlier.Marks));

    /// <summary>
    /// This one, still knowing what <paramref name="earlier"/> had in the folders besides the source in which
    /// nothing is found now. That is where the export says a book once was, often on another drive. While that
    /// is away its books are not gone, and when it is back they are not new.
    /// </summary>
    public LibraryFingerprint Remembering(LibraryFingerprint? earlier) =>
        Marks is not null && earlier?.Marks is not null && SourcePath == earlier.SourcePath
            ? this with { Marks = Marks.FilledFrom(earlier.Marks, SourcePath) }
            : this;

    /// <summary>
    /// This one, with the parts that <paramref name="current"/> is not about the same thing for taken from it.
    /// Choosing another export or source folder, or turning covers or details on, is a choice and not new books: what
    /// is there at that moment is where watching starts from. The other parts are kept, so new books that
    /// had already arrived in them still count.
    /// </summary>
    public LibraryFingerprint StartingOver(LibraryFingerprint current)
    {
        var next = this;
        if (ExportPath != current.ExportPath)
        {
            // The other export may name books in other folders, which are then looked in from now on.
            next = next with
            {
                ExportPath = current.ExportPath,
                Export = current.Export,
                Books = current.Books,
                Details = current.Details,
                Marks = Marks is null || current.Marks is null ? Marks : Marks.FilledFrom(current.Marks, SourcePath)
            };
        }

        if (Details is null != current.Details is null)
        {
            next = next with { Details = current.Details };
        }

        if (SourcePath != current.SourcePath)
        {
            return next with
            {
                SourcePath = current.SourcePath,
                Files = current.Files,
                Images = current.Images,
                EmptyFiles = current.EmptyFiles,
                Marks = current.Marks
            };
        }

        return Images is null != current.Images is null
            ? next with { Images = current.Images, Marks = next.Marks is null || current.Marks is null ? null : next.Marks with { Images = current.Marks.Images } }
            : next;
    }
}
