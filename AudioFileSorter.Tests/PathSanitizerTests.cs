using System.Text.Json;

namespace AudioFileSorter.Tests;

public class PathSanitizerTests
{
    /// <summary>
    /// Which names are one name: each with its key as an author or title, and as a series. The page follows the same rule, in
    /// JavaScript (nameKey and seriesKey in layout.js), and its tests go through the same list.
    /// </summary>
    public static IEnumerable<object[]> NameKeys =>
        JsonSerializer.Deserialize<string[][]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "name-keys.json")))!;

    [Theory]
    [MemberData(nameof(NameKeys))]
    public void The_keys_are_those_the_page_uses(string name, string key, string seriesKey)
    {
        Assert.Equal(key, PathSanitizer.NormalizeComparisonKey(name));
        Assert.Equal(seriesKey, PathSanitizer.NormalizeSeriesKey(name));
    }

    [Theory]
    [InlineData("Harry Potter", "Harry Potter")]
    [InlineData("  Harry   Potter  ", "Harry Potter")]
    [InlineData("Book: The Sequel", "Book The Sequel")]
    [InlineData("What?", "What")]
    [InlineData("A/B", "AB")]
    [InlineData("A\\B", "AB")]
    [InlineData("Star * Wars", "Star Wars")]
    [InlineData("Quote\"Test", "QuoteTest")]
    [InlineData("Pipe|Test", "PipeTest")]
    [InlineData("Trailing dots...", "Trailing dots")]
    [InlineData("Trailing space   ", "Trailing space")]
    [InlineData("...And Ladies of the Club", "And Ladies of the Club")]
    [InlineData(". . . Hidden", "Hidden")]
    public void SanitizeSegment_removes_characters_that_are_invalid_on_any_supported_platform(string input, string expected)
    {
        Assert.Equal(expected, PathSanitizer.SanitizeSegment(input));
    }

    [Theory]
    [InlineData("Line\nBreak", "Line Break")]
    [InlineData("Tab\tSeparated", "Tab Separated")]
    public void SanitizeSegment_turns_control_characters_into_a_single_space(string input, string expected)
    {
        Assert.Equal(expected, PathSanitizer.SanitizeSegment(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("Unknown")]
    [InlineData("N/A")]
    [InlineData("none")]
    [InlineData("null")]
    [InlineData("...")]
    [InlineData("///")]
    public void SanitizeSegment_returns_null_for_values_that_carry_no_information(string? input)
    {
        Assert.Null(PathSanitizer.SanitizeSegment(input));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("../..")]
    [InlineData("..\\..")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\System32")]
    public void SanitizeSegment_never_produces_a_traversal_segment(string input)
    {
        var sanitized = PathSanitizer.SanitizeSegment(input);

        Assert.True(sanitized is null || (sanitized != ".." && sanitized != "." && !sanitized.Contains('/') && !sanitized.Contains('\\')));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    [InlineData("aux.txt")]
    public void SanitizeSegment_escapes_reserved_windows_device_names(string input)
    {
        var sanitized = PathSanitizer.SanitizeSegment(input);

        Assert.NotNull(sanitized);
        Assert.StartsWith("_", sanitized);
    }

    [Fact]
    public void SanitizeSegment_keeps_ordinary_names_that_merely_start_with_a_device_name()
    {
        Assert.Equal("Conan the Barbarian", PathSanitizer.SanitizeSegment("Conan the Barbarian"));
    }

    [Fact]
    public void SanitizeSegment_truncates_a_name_that_would_be_rejected_by_the_filesystem()
    {
        var sanitized = PathSanitizer.SanitizeSegment(new string('a', 500));

        Assert.NotNull(sanitized);
        Assert.Equal(PathSanitizer.MaxSegmentLength, sanitized!.Length);
    }

    [Fact]
    public void SanitizeSegment_respects_the_byte_budget_for_multi_byte_names()
    {
        // Each of these characters is three bytes in UTF-8.
        var sanitized = PathSanitizer.SanitizeSegment(new string('あ', 300));

        Assert.NotNull(sanitized);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(sanitized!) <= PathSanitizer.MaxSegmentBytes);
    }

    [Fact]
    public void SanitizeSegment_does_not_split_a_surrogate_pair()
    {
        var emoji = string.Concat(Enumerable.Repeat("😀", 200));

        var sanitized = PathSanitizer.SanitizeSegment(emoji);

        Assert.NotNull(sanitized);
        Assert.False(char.IsHighSurrogate(sanitized![^1]));
    }

    [Theory]
    [InlineData("J.K. Rowling", "JK Rowling")]
    [InlineData("J K Rowling", "jkrowling")]
    [InlineData("Brandon  Sanderson", "brandonsanderson")]
    public void NormalizeComparisonKey_ignores_punctuation_and_case(string first, string second)
    {
        Assert.Equal(PathSanitizer.NormalizeComparisonKey(first), PathSanitizer.NormalizeComparisonKey(second));
    }

    [Fact]
    public void Comparison_keys_match_a_name_whatever_the_disk_does_with_its_accents()
    {
        // "é" as one character (as exports spell it) and as "e" + a combining accent (as HFS+ stores it).
        const string composed = "Caf\u00e9 Stories";
        const string decomposed = "Cafe\u0301 Stories";

        Assert.Equal(PathSanitizer.NormalizeComparisonKey(composed), PathSanitizer.NormalizeComparisonKey(decomposed));
        Assert.Equal(PathSanitizer.NormalizeSeriesKey(composed), PathSanitizer.NormalizeSeriesKey(decomposed));
        Assert.NotEqual(PathSanitizer.NormalizeComparisonKey("Cafe Stories"), PathSanitizer.NormalizeComparisonKey(composed));
    }

    [Theory]
    [InlineData("The Wheel of Time", "Wheel of Time")]
    [InlineData("The Wheel of Time", "Wheel of Time Series")]
    [InlineData("A Song of Ice and Fire", "Song of Ice and Fire Saga")]
    public void NormalizeSeriesKey_ignores_articles_and_decorators(string first, string second)
    {
        Assert.Equal(PathSanitizer.NormalizeSeriesKey(first), PathSanitizer.NormalizeSeriesKey(second));
    }

    [Theory]
    [InlineData("Slime, Vol. 1.5", "Slime, Vol. 15")]
    [InlineData("9-11", "911")]
    [InlineData("9\u201311", "911")]
    public void Keys_keep_the_mark_between_two_digits(string first, string second)
    {
        Assert.NotEqual(PathSanitizer.NormalizeComparisonKey(first), PathSanitizer.NormalizeComparisonKey(second));
        Assert.NotEqual(PathSanitizer.NormalizeSeriesKey(first), PathSanitizer.NormalizeSeriesKey(second));
    }

    [Theory]
    [InlineData("20,000 Leagues", "20000 Leagues")]
    [InlineData("9-11", "9\u201311")]
    [InlineData("Vol. 1", "Vol 1")]
    [InlineData("Book 1 - 1984.", "Book 1 1984")]
    public void Keys_still_ignore_every_other_mark(string first, string second)
    {
        Assert.Equal(PathSanitizer.NormalizeComparisonKey(first), PathSanitizer.NormalizeComparisonKey(second));
        Assert.Equal(PathSanitizer.NormalizeSeriesKey(first), PathSanitizer.NormalizeSeriesKey(second));
    }

    [Theory]
    [InlineData("\u0930\u093e\u092e", "\u0930\u092e\u093e")] // Hindi: Ram, Rama
    [InlineData("\u0b95\u0bb2\u0bcd", "\u0b95\u0bbe\u0bb2\u0bcd")] // Tamil: stone, leg
    [InlineData("\u0e21\u0e32", "\u0e21\u0e49\u0e32")] // Thai: come, horse
    [InlineData("Learn C++", "Learn C#")]
    [InlineData("Learn C++", "Learn C")]
    [InlineData("Learn C#", "Learn C")]
    public void Keys_keep_vowel_signs_and_the_sign_after_a_letter(string first, string second)
    {
        Assert.NotEqual(PathSanitizer.NormalizeComparisonKey(first), PathSanitizer.NormalizeComparisonKey(second));
        Assert.NotEqual(PathSanitizer.NormalizeSeriesKey(first), PathSanitizer.NormalizeSeriesKey(second));
        Assert.Equal(PathSanitizer.EarlierKey(PathSanitizer.NormalizeComparisonKey(first)), PathSanitizer.EarlierKey(PathSanitizer.NormalizeComparisonKey(second)));
    }

    [Theory]
    [InlineData("\u0645\u0650\u0635\u0652\u0631", "\u0645\u0635\u0631")] // Arabic: Egypt, with its vowels and without
    [InlineData("\u05e9\u05b8\u05c1\u05dc\u05d5\u05b9\u05dd", "\u05e9\u05dc\u05d5\u05dd")] // Hebrew: peace
    [InlineData("I \u2764\ufe0f Audio", "I \u2764 Audio")] // An emoji, in color and plain
    [InlineData("\u0930\u094d\u200d\u092f", "\u0930\u094d\u092f")] // Hindi, with a joiner that only chooses how it looks
    [InlineData("Series # 1", "Series 1")]
    [InlineData("Q + A", "Q A")]
    public void Keys_ignore_what_one_name_is_written_with_and_without(string first, string second)
    {
        Assert.Equal(PathSanitizer.NormalizeComparisonKey(first), PathSanitizer.NormalizeComparisonKey(second));
        Assert.Equal(PathSanitizer.NormalizeSeriesKey(first), PathSanitizer.NormalizeSeriesKey(second));
    }

    [Fact]
    public void NormalizeSeriesKey_keeps_distinct_series_distinct()
    {
        Assert.NotEqual(PathSanitizer.NormalizeSeriesKey("Mistborn"), PathSanitizer.NormalizeSeriesKey("Stormlight"));
    }

    [Fact]
    public void IsWithin_accepts_a_path_inside_the_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "oabo-root");

        Assert.True(PathSanitizer.IsWithin(root, Path.Combine(root, "Author", "Book.m4b")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../sibling")]
    public void IsWithin_rejects_a_path_that_escapes_the_root(string relative)
    {
        var root = Path.Combine(Path.GetTempPath(), "oabo-root");

        Assert.False(PathSanitizer.IsWithin(root, Path.Combine(root, relative)));
    }

    [Fact]
    public void IsWithin_rejects_the_root_itself()
    {
        var root = Path.Combine(Path.GetTempPath(), "oabo-root");

        Assert.False(PathSanitizer.IsWithin(root, root));
    }

    [Fact]
    public void IsWithin_rejects_a_sibling_with_the_same_prefix()
    {
        var root = Path.Combine(Path.GetTempPath(), "library");

        Assert.False(PathSanitizer.IsWithin(root, Path.Combine(Path.GetTempPath(), "library-backup", "book.m4b")));
    }
}
