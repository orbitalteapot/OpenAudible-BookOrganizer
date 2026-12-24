using System.Globalization;
using System.Text;
using System.Xml;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Writes what the export says about a book as an OPF 2.0 package document, the file Calibre keeps beside
/// each of its books and Audiobookshelf reads: title, authors, narrators, series and number, publisher,
/// language, description, release date, genres and ASIN.
///
/// The same book always gives the same bytes. Whether the file in the library is current is told by
/// comparing the two, so a time stamp or an id made up on the way would have it written again on every sort.
/// </summary>
public static class DetailsFile
{
    public const string Extension = ".opf";

    private const string PackageNamespace = "http://www.idpf.org/2007/opf";
    private const string DublinCoreNamespace = "http://purl.org/dc/elements/1.1/";
    private const string IdentifierId = "asin";

    /// <summary>What genres are told apart by. Not a comma: "Mystery, Thriller &amp; Suspense" is one genre.</summary>
    private static readonly char[] GenreSeparators = [':', ';', '|', '>', '\n'];

    /// <summary>What follows a comma in one person's name rather than being the next person.</summary>
    private static readonly string[] NameSuffixes = ["jr", "sr", "ii", "iii", "iv", "phd", "md", "esq"];

    /// <summary>The file's content, in UTF-8.</summary>
    public static byte[] Build(OpenAudible book)
    {
        ArgumentNullException.ThrowIfNull(book);

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,

            // The same on every system, so a library sorted from two of them is not written back and forth.
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace
        };

        var naming = BookNaming.BuildPlan(book);
        var asin = Clean(book.ASIN);
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, settings))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("package", PackageNamespace);
            xml.WriteAttributeString("version", "2.0");
            if (asin is not null)
            {
                xml.WriteAttributeString("unique-identifier", IdentifierId);
            }

            xml.WriteStartElement("metadata", PackageNamespace);
            xml.WriteAttributeString("xmlns", "dc", null, DublinCoreNamespace);
            xml.WriteAttributeString("xmlns", "opf", null, PackageNamespace);

            Write(xml, "title", Clean(book.Title) ?? Clean(book.ShortTitle) ?? Clean(naming.FileStem) ?? BookNaming.UnknownTitle);
            foreach (var author in People(string.Join(", ", BookNaming.SplitAuthors(Clean(book.Author) ?? string.Empty))))
            {
                Write(xml, "creator", author, ("role", "aut"));
            }

            foreach (var narrator in People(Clean(book.NarratedBy)))
            {
                Write(xml, "creator", narrator, ("role", "nrt"));
            }

            Write(xml, "publisher", Clean(book.Publisher));
            Write(xml, "date", book.ReleaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Write(xml, "language", Clean(book.Language));
            Write(xml, "description", Clean(book.Description) ?? Clean(book.Summary));
            foreach (var genre in Split(Clean(book.Genre), GenreSeparators))
            {
                Write(xml, "subject", genre);
            }

            WriteIdentifier(xml, asin);
            if (Clean(book.SeriesName) is { } series && naming.SeriesName is not null)
            {
                WriteMeta(xml, "calibre:series", series);
                WriteMeta(xml, "calibre:series_index", SeriesIndex(naming.SeriesSequence));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }

    private static void Write(XmlWriter xml, string name, string? value, (string Name, string Value)? attribute = null)
    {
        if (value is null)
        {
            return;
        }

        xml.WriteStartElement("dc", name, DublinCoreNamespace);
        if (attribute is var (attributeName, attributeValue))
        {
            xml.WriteAttributeString("opf", attributeName, PackageNamespace, attributeValue);
        }

        xml.WriteString(value);
        xml.WriteEndElement();
    }

    private static void WriteIdentifier(XmlWriter xml, string? asin)
    {
        if (asin is null)
        {
            return;
        }

        xml.WriteStartElement("dc", "identifier", DublinCoreNamespace);
        xml.WriteAttributeString("id", IdentifierId);
        xml.WriteAttributeString("opf", "scheme", PackageNamespace, "ASIN");
        xml.WriteString(asin);
        xml.WriteEndElement();
    }

    private static void WriteMeta(XmlWriter xml, string name, string? content)
    {
        if (content is null)
        {
            return;
        }

        // Without a prefix, though it has one here: library tools look for "meta" and pass over "opf:meta".
        xml.WriteStartElement(string.Empty, "meta", PackageNamespace);
        xml.WriteAttributeString("name", name);
        xml.WriteAttributeString("content", content);
        xml.WriteEndElement();
    }

    /// <summary>The number library tools order a series by. They take one number, so a book that is "2-3" goes by the first.</summary>
    private static string? SeriesIndex(string? sequence) => sequence?.Split('-')[0];

    private static IEnumerable<string> People(string? names)
    {
        var people = new List<string>();
        foreach (var name in Split(names, [',']))
        {
            if (people.Count > 0 && NameSuffixes.Contains(name.Replace(".", string.Empty).ToLowerInvariant()))
            {
                people[^1] += $", {name}";
            }
            else
            {
                people.Add(name);
            }
        }

        return people;
    }

    private static IEnumerable<string> Split(string? value, char[] separators)
    {
        return (value ?? string.Empty)
            .Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <paramref name="value"/> without the characters XML has no way to hold, which an export can carry over
    /// from anywhere, or null when nothing is left of it or it only says there is none ("Unknown").
    /// </summary>
    private static string? Clean(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (XmlConvert.IsXmlChar(value[i]))
            {
                builder.Append(value[i]);
            }
            else if (i + 1 < value.Length && XmlConvert.IsXmlSurrogatePair(value[i + 1], value[i]))
            {
                builder.Append(value[i]).Append(value[++i]);
            }
        }

        var text = builder.ToString().Trim();
        return text.Length == 0 || PathSanitizer.IsPlaceholder(text) ? null : text;
    }
}
