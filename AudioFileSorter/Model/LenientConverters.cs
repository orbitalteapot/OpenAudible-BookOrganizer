using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using CsvHelper.TypeConversion;

namespace AudioFileSorter.Model;

/// <summary>
/// Reads values the way an import has to: an unparseable cell is "no value" rather than a reason to abandon
/// the import. OpenAudible exports routinely contain blank ratings, blank dates and localised date
/// formats, and losing a whole library to one odd cell is the single most common import failure.
/// Shared by both kinds of export (see <see cref="LibraryReader"/>), so the same book reads the same from either.
/// </summary>
internal static class LenientValues
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "MM/dd/yyyy", "M/d/yyyy", "dd/MM/yyyy", "d/M/yyyy",
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd.MM.yyyy"
    ];

    private static readonly string[] TruthyValues = ["true", "yes", "y", "1", "x"];

    public static DateTime? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();

        if (DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        // A time with a zone ("2020-05-01T00:00:00Z") keeps its own date: moved to this computer's zone, a book
        // would be released a day earlier in half the world.
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed.DateTime;
        }

        return DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out var localParsed)
            ? localParsed
            : null;
    }

    public static double ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0d;
        }

        var value = text.Trim();

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        {
            return double.IsFinite(parsed) ? parsed : 0d;
        }

        // A rating written the European way — "4,6". Neither parse above accepts it: NumberStyles
        // .Float does not allow a group separator, and the server's culture is whatever the
        // container happens to run with. Left alone, the whole Rating column of a European export
        // silently reads as zero, showing as "—" and sorting to the bottom.
        if (LooksLikeACommaDecimal(value) &&
            double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var commaDecimal))
        {
            return double.IsFinite(commaDecimal) ? commaDecimal : 0d;
        }

        return 0d;
    }

    /// <summary>
    /// One comma, no dot, a digit before it and one or two digits after — "4,6" and "4,65". Three
    /// trailing digits is the shape of a group separator ("1,234"), not of a decimal, and "1,2,3"
    /// is not a number at all; both read as no rating rather than as a wrong one.
    /// </summary>
    private static bool LooksLikeACommaDecimal(string value)
    {
        if (value.Contains('.') || value.Count(character => character == ',') != 1)
        {
            return false;
        }

        var comma = value.IndexOf(',');
        if (comma <= 0 || !char.IsAsciiDigit(value[comma - 1]))
        {
            return false;
        }

        var fraction = value[(comma + 1)..];
        return fraction.Length is 1 or 2 && fraction.All(char.IsAsciiDigit);
    }

    public static int ParseWholeNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var value = text.Trim().Replace(",", string.Empty).Replace(" ", string.Empty);

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var asDouble) &&
               asDouble is >= int.MinValue and <= int.MaxValue
            ? (int)asDouble
            : 0;
    }

    public static bool ParseBoolean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return Array.IndexOf(TruthyValues, text.Trim().ToLowerInvariant()) >= 0;
    }
}

internal sealed class LenientDateTimeConverter : DefaultTypeConverter
{
    public override object? ConvertFromString(string? text, IReaderRow row, MemberMapData memberMapData) => LenientValues.ParseDate(text);
}

internal sealed class LenientDoubleConverter : DefaultTypeConverter
{
    public override object ConvertFromString(string? text, IReaderRow row, MemberMapData memberMapData) => LenientValues.ParseNumber(text);
}

internal sealed class LenientInt32Converter : DefaultTypeConverter
{
    public override object ConvertFromString(string? text, IReaderRow row, MemberMapData memberMapData) => LenientValues.ParseWholeNumber(text);
}

internal sealed class LenientBooleanConverter : DefaultTypeConverter
{
    public override object ConvertFromString(string? text, IReaderRow row, MemberMapData memberMapData) => LenientValues.ParseBoolean(text);
}
