using System.Text;
using System.Xml.Linq;
using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

public class DetailsFileTests
{
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    [Fact]
    public async Task A_name_XML_cannot_hold_does_not_stop_the_sort()
    {
        using var workspace = new TempWorkspace();
        workspace.WriteSourceFile("\uffffx.m4b", "a-book");
        workspace.WriteSourceFile("good.m4b", "good-book");

        var summary = await new FileSorter().SortAudioFiles(
            workspace.Source, workspace.Destination,
            [TempWorkspace.Book(title: null, filename: "\uffffx"), TempWorkspace.Book("Good", filename: "good")],
            new SortOptions { WriteDetails = true });

        Assert.Equal(SortCounts.Empty with { New = 2 }, summary.Counts);
        var titles = Directory.GetFiles(workspace.Destination, "*.opf", SearchOption.AllDirectories)
            .Select(file => XDocument.Parse(File.ReadAllText(file)).Descendants(Dc + "title").Single().Value);
        Assert.Equal(["Good", "x"], titles.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Everything_the_export_says_is_in_it()
    {
        var text = Encoding.UTF8.GetString(DetailsFile.Build(new OpenAudible
        {
            Title = "We Are Legion (We Are Bob)",
            Author = "Dennis E. Taylor, Jane Doe - translator",
            NarratedBy = "Ray Porter, Robert Petkoff, Jr.",
            Publisher = "Audible Studios",
            Language = "english",
            Summary = "Short.",
            Description = "Bob & <b>Bob</b>.",
            ReleaseDate = new DateTime(2016, 9, 20),
            ASIN = "B01L082SCI",
            Genre = "Science Fiction & Fantasy:Science Fiction",
            SeriesName = "Bobiverse",
            SeriesSequence = "Book 1"
        }));

        Assert.Equal(
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package version="2.0" unique-identifier="asin" xmlns="http://www.idpf.org/2007/opf">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">
                <dc:title>We Are Legion (We Are Bob)</dc:title>
                <dc:creator opf:role="aut">Dennis E. Taylor</dc:creator>
                <dc:creator opf:role="nrt">Ray Porter</dc:creator>
                <dc:creator opf:role="nrt">Robert Petkoff, Jr.</dc:creator>
                <dc:publisher>Audible Studios</dc:publisher>
                <dc:date>2016-09-20</dc:date>
                <dc:language>english</dc:language>
                <dc:description>Bob &amp; &lt;b&gt;Bob&lt;/b&gt;.</dc:description>
                <dc:subject>Science Fiction &amp; Fantasy</dc:subject>
                <dc:subject>Science Fiction</dc:subject>
                <dc:identifier id="asin" opf:scheme="ASIN">B01L082SCI</dc:identifier>
                <meta name="calibre:series" content="Bobiverse" />
                <meta name="calibre:series_index" content="1" />
              </metadata>
            </package>
            """.ReplaceLineEndings("\n"),
            text);
    }

    [Fact]
    public void What_the_export_does_not_say_is_left_out()
    {
        var metadata = Parse(new OpenAudible { Filename = "a-file", Author = "Unknown", SeriesSequence = "3", Genre = " : " });

        Assert.Equal(["title"], metadata.Elements().Select(element => element.Name.LocalName));
        Assert.Equal("a-file", metadata.Element(Dc + "title")!.Value);
        Assert.Null(metadata.Parent!.Attribute("unique-identifier"));
    }

    [Fact]
    public void Text_no_XML_can_hold_never_breaks_it()
    {
        var metadata = Parse(new OpenAudible
        {
            Title = "Bell\u0007, half \ud83d a pair, \ud83d\ude00 whole\u0000",
            Description = "]]> <!-- \uffff & line one\r\nline two",
            ASIN = "\"><x/>"
        });

        Assert.Equal("Bell, half  a pair, \ud83d\ude00 whole", metadata.Element(Dc + "title")!.Value);
        Assert.Equal("]]> <!--  & line one\nline two", metadata.Element(Dc + "description")!.Value);
        Assert.Equal("\"><x/>", metadata.Element(Dc + "identifier")!.Value);
    }

    [Theory]
    [InlineData("2-3", "2")]
    [InlineData("1.5", "1.5")]
    [InlineData(null, null)]
    public void A_series_number_is_one_number(string? sequence, string? index)
    {
        var metadata = Parse(new OpenAudible { Title = "x", SeriesName = "Saga", SeriesSequence = sequence });

        Assert.Equal(index, metadata.Elements(Opf + "meta").SingleOrDefault(meta => (string?)meta.Attribute("name") == "calibre:series_index")?.Attribute("content")?.Value);
    }

    [Fact]
    public void The_same_book_gives_the_same_bytes_without_a_byte_order_mark()
    {
        var book = new OpenAudible { Title = "Ä", ReleaseDate = new DateTime(2020, 1, 2) };

        Assert.Equal(DetailsFile.Build(book), DetailsFile.Build(book));
        Assert.Equal((byte)'<', DetailsFile.Build(book)[0]);
    }

    private static XElement Parse(OpenAudible book)
    {
        using var stream = new MemoryStream(DetailsFile.Build(book));
        return XDocument.Load(stream).Root!.Element(Opf + "metadata")!;
    }
}
