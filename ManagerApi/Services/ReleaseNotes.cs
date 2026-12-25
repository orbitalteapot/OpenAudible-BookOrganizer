using System.Text;
using System.Text.RegularExpressions;

namespace ManagerApi.Services;

/// <summary>Turns a release's description, written in Markdown for GitHub's page, into text to show as it is.</summary>
public static partial class ReleaseNotes
{
    /// <summary>How much of a description is read at all, as it comes from outside.</summary>
    private const int MaxInput = 50_000;

    public static string ToPlainText(string? markdown, int maxLength)
    {
        var text = (markdown ?? "").ReplaceLineEndings("\n");
        text = text.Length > MaxInput ? text[..MaxInput] : text;
        text = Comments().Replace(text, "");
        text = Images().Replace(text, "");
        text = Links().Replace(text, "$1");
        text = CodeOrTag().Replace(text, "$1");
        text = Headings().Replace(text, "");
        text = Bullets().Replace(text, "$1• ");
        text = Fences().Replace(text, "");
        text = Code().Replace(text, "$1");
        text = Bold().Replace(text, "$1");
        text = Italic().Replace(text, "$1");
        text = new string(text.Where(character => character == '\n' || !char.IsControl(character)).ToArray());
        text = BlankLines().Replace(text, "\n\n").Trim();
        return text.Length <= maxLength ? text : Shorten(text, maxLength);
    }

    /// <summary>Cut at the end of a line where there is one, and never through a character that takes two.</summary>
    private static string Shorten(string text, int maxLength)
    {
        var end = maxLength - 2;
        var line = text.LastIndexOf('\n', end);
        end = line > maxLength / 2 ? line : char.IsHighSurrogate(text[end - 1]) ? end - 1 : end;
        return new StringBuilder(text, 0, end, maxLength).Append("\n…").ToString();
    }

    // Every pattern is one that takes no longer than its input is long, whatever that holds.
    private const RegexOptions Safe = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"<!--[^>]*-->", Safe)]
    private static partial Regex Comments();

    [GeneratedRegex(@"!\[[^\]\n]*\]\([^)\n]*\)", Safe)]
    private static partial Regex Images();

    [GeneratedRegex(@"\[([^\]\n]*)\]\([^)\n]*\)", Safe)]
    private static partial Regex Links();

    // What stands in code is no tag, such as "<version>" in a command, and GitHub shows it too.
    [GeneratedRegex(@"(^[ \t]*```[^`]*```|`[^`\n]+`)|</?[A-Za-z][^>\n]*>", Safe | RegexOptions.Multiline)]
    private static partial Regex CodeOrTag();

    [GeneratedRegex(@"^#{1,6}[ \t]+", Safe | RegexOptions.Multiline)]
    private static partial Regex Headings();

    [GeneratedRegex(@"^[ \t]*```.*$", Safe | RegexOptions.Multiline)]
    private static partial Regex Fences();

    [GeneratedRegex(@"`([^`\n]+)`", Safe)]
    private static partial Regex Code();

    [GeneratedRegex(@"\*\*([^*\n]+)\*\*", Safe)]
    private static partial Regex Bold();

    [GeneratedRegex(@"\*([^*\s]|[^*\s][^*\n]*[^*\s])\*", Safe)]
    private static partial Regex Italic();

    [GeneratedRegex(@"^([ \t]*)[*+-][ \t]+", Safe | RegexOptions.Multiline)]
    private static partial Regex Bullets();

    [GeneratedRegex(@"\n[ \t]*\n[ \t\n]*", Safe)]
    private static partial Regex BlankLines();
}
