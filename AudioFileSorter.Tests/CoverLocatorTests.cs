namespace AudioFileSorter.Tests;

public class CoverLocatorTests
{
    [Theory]
    [InlineData("source/a-book.jpg")]
    [InlineData("source/a-book.jpeg")]
    [InlineData("source/A-Book.PNG")]
    [InlineData("source/a-book.webp")]
    [InlineData("source/art/a-book.jpg")]
    [InlineData("source/Images/a-book.jpg")]
    [InlineData("source/covers/a-book.jpg")]
    [InlineData("art/a-book.jpg")]
    [InlineData("images/a-book.jpg")]
    [InlineData("covers/a-book.jpg")]
    public void A_cover_named_like_the_audio_is_found_wherever_OpenAudible_may_keep_it(string cover)
    {
        using var workspace = new TempWorkspace();
        var path = Write(workspace, cover);

        Assert.Equal(path, new CoverLocator(workspace.Source).Find(TempWorkspace.Book()));
    }

    [Fact]
    public void The_image_the_export_names_comes_first_and_only_its_file_name_counts()
    {
        using var workspace = new TempWorkspace();
        Write(workspace, "source/a-book.jpg");
        var named = Write(workspace, "art/1234.png");
        var book = TempWorkspace.Book();
        book.Image = @"C:\Users\someone\OpenAudible\art\1234.png";

        Assert.Equal(named, new CoverLocator(workspace.Source).Find(book));

        book.Image = "1234";
        Assert.Equal(named, new CoverLocator(workspace.Source).Find(book));
    }

    [Theory]
    [InlineData("../secret.jpg")]
    [InlineData("/etc/passwd")]
    [InlineData("notes.txt")]
    [InlineData("..")]
    [InlineData("a\0b.jpg")]
    public void An_image_the_export_names_elsewhere_or_that_is_none_is_never_returned(string image)
    {
        using var workspace = new TempWorkspace();
        Write(workspace, "secret.jpg");
        Write(workspace, "source/notes.txt");
        var book = TempWorkspace.Book();
        book.Image = image;

        Assert.Null(new CoverLocator(workspace.Source).Find(book));
    }

    [Fact]
    public void A_cover_beside_audio_in_a_folder_of_its_own_is_found()
    {
        using var workspace = new TempWorkspace();
        var audio = Write(workspace, "elsewhere/The Book.m4b");
        var cover = Write(workspace, "elsewhere/The Book.jpg");

        var locator = new CoverLocator(workspace.Source);

        Assert.Equal(cover, locator.Find(TempWorkspace.Book(), audio));
        Assert.Null(locator.Find(TempWorkspace.Book()));
    }

    [Fact]
    public void An_empty_image_is_passed_over()
    {
        using var workspace = new TempWorkspace();
        Write(workspace, "source/a-book.jpg", string.Empty);
        var whole = Write(workspace, "source/a-book.png");

        Assert.Equal(whole, new CoverLocator(workspace.Source).Find(TempWorkspace.Book()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/no/such/folder")]
    [InlineData("bad\0path")]
    public void A_source_that_cannot_be_looked_into_has_no_covers(string? source)
    {
        Assert.Null(new CoverLocator(source).Find(TempWorkspace.Book(filename: "Mr. Fox", title: null)));
        Assert.Null(new CoverLocator(source).Find(new AudioFileSorter.Model.OpenAudible(), "bad\0path"));
    }

    private static string Write(TempWorkspace workspace, string relative, string content = "image")
    {
        var path = Path.Combine([workspace.Root, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
