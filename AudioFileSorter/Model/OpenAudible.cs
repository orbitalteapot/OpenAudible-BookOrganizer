namespace AudioFileSorter.Model;

public class OpenAudible
{
    public string? Key { get; set; }
    public string? Title { get; set; }
    public string? Author { get; set; }
    public string? NarratedBy { get; set; }
    public DateTime? PurchaseDate { get; set; }
    public string? Duration { get; set; }
    public DateTime? ReleaseDate { get; set; }
    public double AveRating { get; set; }
    public string? Genre { get; set; }
    public string? SeriesName { get; set; }
    public string? SeriesSequence { get; set; }
    public string? ProductID { get; set; }
    public string? ASIN { get; set; }
    public string? BookURL { get; set; }
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public int RatingCount { get; set; }
    public string? Publisher { get; set; }
    public string? ShortTitle { get; set; }
    public string? Copyright { get; set; }
    public string? AuthorURL { get; set; }
    public string? Filename { get; set; }
    public string? SeriesURL { get; set; }
    public string? Abridged { get; set; }
    public string? Language { get; set; }
    public string? PDFURL { get; set; }
    public string? ImageURL { get; set; }
    public string? Region { get; set; }
    public string? FilePaths { get; set; }
    public bool AYCE { get; set; }
    public string? ReadStatus { get; set; }
    public string? UserID { get; set; }
    public string? AudibleAAX { get; set; }
    public string? Image { get; set; }
    public string? M4B { get; set; }
    public string? MP3 { get; set; }
    public string? PDF { get; set; }

    /// <summary>
    /// The names as the export has them, where they are not what it means by them (see <see cref="LibraryReader.Tidy"/>): earlier versions
    /// named folders and files by these. Null when they are the same.
    /// </summary>
    internal OpenAudible? AsWritten { get; set; }
}