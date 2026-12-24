using System.Globalization;
using System.Text;

namespace ManagerApi.Cli;

/// <summary>Numbers and titles, worded and cut for a terminal the way the web page words them.</summary>
internal static class CliText
{
    private static readonly string[] ByteUnits = ["bytes", "KB", "MB", "GB", "TB"];

    /// <summary>"1,234".</summary>
    public static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>"1 book", "1,234 books".</summary>
    public static string Books(int count) => $"{Number(count)} {(count == 1 ? "book" : "books")}";

    /// <summary>"410 MB", "4.2 GB": in thousands, as most systems and every disk's box count them.</summary>
    public static string Bytes(long bytes)
    {
        double value = bytes;
        var unit = 0;
        // From 999.5 on, a rounded value would read "1,000 MB".
        while (value >= 999.5 && unit < ByteUnits.Length - 1)
        {
            value /= 1000;
            unit++;
        }

        return $"{value.ToString(unit > 0 && value < 9.95 ? "#,0.#" : "N0", CultureInfo.InvariantCulture)} {ByteUnits[unit]}";
    }

    /// <summary>"less than a second", "42 seconds", "3 minutes", "2 hours 5 minutes".</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromSeconds(1))
        {
            return "less than a second";
        }

        if (duration < TimeSpan.FromMinutes(1))
        {
            return Count((int)duration.TotalSeconds, "second");
        }

        var minutes = (int)Math.Round(duration.TotalMinutes);
        return minutes < 60 ? Count(minutes, "minute")
            : minutes % 60 == 0 ? Count(minutes / 60, "hour")
            : $"{Count(minutes / 60, "hour")} {Count(minutes % 60, "minute")}";

        static string Count(int count, string unit) => $"{Number(count)} {unit}{(count == 1 ? "" : "s")}";
    }

    /// <summary>As much of <paramref name="text"/> as fits in <paramref name="columns"/>, ending in "…" when that is not all of it.</summary>
    public static string Fit(string text, int columns)
    {
        if (text.EnumerateRunes().Sum(Columns) <= columns)
        {
            return text;
        }

        var used = 1;
        var fitted = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            used += Columns(rune);
            if (used > columns)
            {
                break;
            }

            fitted.Append(rune);
        }

        return columns < 1 ? "" : $"{fitted}…";
    }

    /// <summary>
    /// How wide a letter is on the screen. From the Hangul letters on nearly everything in a title is two
    /// columns wide, Chinese and Japanese above all. The few guessed too wide leave a gap at the end of
    /// a line, where one guessed too narrow would break it.
    /// </summary>
    public static int Columns(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark ? 0
        : rune.Value >= 0x1100 && rune.Value is < 0x1E00 or > 0x2E7F ? 2
        : 1;
}
