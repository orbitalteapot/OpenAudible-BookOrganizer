using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>The help, made from <see cref="CliCommands"/>.</summary>
internal static class CliHelp
{
    /// <summary>What every terminal has room for.</summary>
    private const int Width = 80;

    /// <summary>Where descriptions start. An option longer than this gets a line of its own.</summary>
    private const int DescriptionColumn = 27;

    public static string Overview()
    {
        var commands = CliCommands.All.Select(command => $"  {command.Name,-9}{command.Summary}");
        return
            $"""
            OpenAudible Book Organizer {AppInfo.Version}
            Sorts an OpenAudible library into author, series and book folders. The source
            folder is only ever read.

            Usage: book-organizer <command> [options]

            Commands:
            {string.Join('\n', commands)}

            "book-organizer help sort" says everything about "sort".
            https://github.com/{AppInfo.Repository}
            """;
    }

    public static string For(CliCommand command)
    {
        var usage = $"Usage: book-organizer {command.Name}{(command.Options.Count == 0 ? "" : " [options]")}{(command.Argument is null ? "" : $" {command.Argument}")}";
        var options = command.Options.Count == 0
            ? null
            : $"Options:\n{string.Join('\n', command.Options.Append(CliCommands.Help).Select(Describe))}";
        return string.Join("\n\n", new[] { $"{command.Summary}.", usage, options, command.Notes }.OfType<string>());
    }

    private static string Describe(CliOption option)
    {
        var indent = new string(' ', DescriptionColumn);
        var lines = Wrap(option.Description, Width - DescriptionColumn);
        var name = $"  {option.Usage}";
        return name.Length < DescriptionColumn - 1
            ? name.PadRight(DescriptionColumn) + string.Join($"\n{indent}", lines)
            : $"{name}\n{indent}{string.Join($"\n{indent}", lines)}";
    }

    private static List<string> Wrap(string text, int width)
    {
        var lines = new List<string> { "" };
        foreach (var word in text.Split(' '))
        {
            if (lines[^1].Length > 0 && lines[^1].Length + 1 + word.Length > width)
            {
                lines.Add("");
            }

            lines[^1] += lines[^1].Length == 0 ? word : $" {word}";
        }

        return lines;
    }
}
