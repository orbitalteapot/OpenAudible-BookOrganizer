namespace ManagerApi.Cli;

/// <summary>
/// The command line, taken apart and checked against what the command takes. Anything it does not know
/// is refused: a mistyped option that was passed over would sort with other settings than were asked for.
/// </summary>
internal sealed class CliArguments
{
    /// <summary>What .NET's own test host starts the server with. They are its business, not a person's, so the help is silent about them.</summary>
    private static readonly string[] HostOptions = ["--applicationName", "--contentRoot", "--environment"];

    private readonly Dictionary<string, string> _values = [];
    private readonly List<string> _hostArguments = [];

    private CliArguments(CliCommand command) => Command = command;

    public CliCommand Command { get; }

    /// <summary>"--help" was among the options, or "help" was the command and named this one.</summary>
    public bool WantsHelp { get; private set; }

    /// <summary>For the web host rather than for this program.</summary>
    public string[] HostArguments => [.. _hostArguments];

    public string? Value(CliOption option) => _values.GetValueOrDefault(option.Name);

    /// <summary>
    /// The full path of the file or folder given for <paramref name="option"/>, or null when it was not given.
    /// A "~" at its start is the home folder, as in the shell, which leaves the one in "--data=~/books" alone:
    /// taken for a name, it would make a folder that is really called that. "./~" still means one.
    /// </summary>
    /// <exception cref="CliUsageException">It starts in the home folder, and there is none.</exception>
    public string? FullPath(CliOption option)
    {
        if (Value(option) is not { } path)
        {
            return null;
        }

        if (path[0] != '~' || (path.Length > 1 && path[1] != Path.DirectorySeparatorChar && path[1] != Path.AltDirectorySeparatorChar))
        {
            return Path.GetFullPath(path);
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0
            ? Path.GetFullPath(home + path[1..])
            : throw Wrong($"{option.Name} cannot be \"{path}\": there is no home folder for \"~\" to stand for. Give the whole path.");
    }

    /// <summary>Whether a switch was given, or null when neither it nor its negation was.</summary>
    public bool? Switch(CliOption option) => Value(option) is { } name ? name != option.Negation : null;

    /// <exception cref="CliUsageException">Something in it is wrong.</exception>
    public static CliArguments Parse(IReadOnlyList<string> args)
    {
        // With options but no command it is the server, as with nothing at all: that is how the program was
        // started before there were commands.
        var isNamed = args.Count > 0 && !args[0].StartsWith('-');
        if (!isNamed && args.Count > 0 && CliCommands.Help.Names.Contains(args[0]))
        {
            return new CliArguments(CliCommands.HelpCommand);
        }

        if (!isNamed && args.Count > 0 && args[0] == "--version")
        {
            return new CliArguments(CliCommands.Version);
        }

        var command = isNamed ? FindCommand(args[0]) : CliCommands.Serve;
        var rest = args.Skip(isNamed ? 1 : 0).ToList();
        if (command == CliCommands.HelpCommand)
        {
            var topics = rest.Where(arg => !CliCommands.Help.Names.Contains(arg)).ToList();
            return topics.Count switch
            {
                0 => new CliArguments(command),
                1 => new CliArguments(FindCommand(topics[0])) { WantsHelp = true },
                _ => throw new CliUsageException("Ask for help with one command at a time.")
            };
        }

        var parsed = new CliArguments(command);
        parsed.Read(rest);
        return parsed;
    }

    private void Read(List<string> args)
    {
        // Before anything else in it is judged: someone who asks for help may well have got the rest wrong.
        if (args.Any(CliCommands.Help.Names.Contains))
        {
            WantsHelp = true;
            return;
        }

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith('-') || arg == "-")
            {
                throw Wrong($"\"{arg}\" is not an option. A path with spaces in it needs quotes around it.");
            }

            var equals = arg.IndexOf('=');
            var name = equals < 0 ? arg : arg[..equals];
            if (Command == CliCommands.Serve && HostOptions.Contains(name))
            {
                _hostArguments.Add(arg);
                continue;
            }

            var option = FindOption(name);
            var value = equals < 0 ? null : arg[(equals + 1)..];
            if (option.ValueName is null)
            {
                if (value is not null)
                {
                    throw Wrong($"{name} does not take a value.");
                }

                value = name;
            }
            else
            {
                // An option in the place of a value means the value was forgotten. One that really starts
                // with two dashes can be given as "--source=--name".
                if (value is null && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    value = args[++i];
                }

                value = CheckValue(option, name, value);
            }

            if (_values.TryGetValue(option.Name, out var earlier) && earlier != value)
            {
                throw Wrong(option.ValueName is null
                    ? $"{earlier} and {value} cannot be used together."
                    : $"{name} is given twice, with different values.");
            }

            _values[option.Name] = value;
        }
    }

    private string CheckValue(CliOption option, string name, string? value)
    {
        // Empty is what a script passes for a variable that is not set.
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Wrong($"{name} needs a value: {name} <{option.ValueName}>{Known(option)}.");
        }

        if (option.Choices.Count == 0)
        {
            return value;
        }

        return option.Choices.FirstOrDefault(choice => string.Equals(choice, value, StringComparison.OrdinalIgnoreCase))
               ?? throw Wrong($"{name} cannot be \"{value}\"{Known(option)}.{DidYouMean(value, option.Choices)}");

        static string Known(CliOption option) =>
            option.Choices.Count == 0 ? "" : $". Use {string.Join(", ", option.Choices.SkipLast(1))} or {option.Choices[^1]}";
    }

    private CliOption FindOption(string name)
    {
        if (Command.Options.FirstOrDefault(option => option.Names.Contains(name)) is { } found)
        {
            return found;
        }

        var elsewhere = CliCommands.All.Where(command => command.Options.Any(option => option.Names.Contains(name))).ToList();
        throw Wrong(elsewhere.Count > 0
            ? $"\"{Command.Name}\" has no option {name}. It belongs to {string.Join(" and ", elsewhere.Select(command => $"\"{command.Name}\""))}."
            : $"There is no option {name}.{DidYouMean(name, Command.Options.SelectMany(option => option.Names).Append(CliCommands.Help.Name))}");
    }

    private static CliCommand FindCommand(string name)
    {
        return CliCommands.Find(name) ?? throw new CliUsageException(
            $"There is no command \"{name}\".{DidYouMean(name, CliCommands.All.Select(command => command.Name))}");
    }

    private CliUsageException Wrong(string message) => new(message, Command);

    /// <summary>" Did you mean ...?" for the closest of <paramref name="known"/>, or nothing when none is close.</summary>
    private static string DidYouMean(string typed, IEnumerable<string> known)
    {
        var closest = known
            .Select(name => (Name: name, Distance: Distance(typed.ToLowerInvariant(), name.ToLowerInvariant())))
            .MinBy(candidate => candidate.Distance);
        return closest.Name is not null && closest.Distance <= Math.Max(1, typed.TrimStart('-').Length / 3)
            ? $" Did you mean {closest.Name}?"
            : "";
    }

    /// <summary>How many letters have to be added, left out, changed or swapped with the next to make one text the other.</summary>
    private static int Distance(string a, string b)
    {
        var distance = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            for (var j = 0; j <= b.Length; j++)
            {
                if (i == 0 || j == 0)
                {
                    distance[i, j] = i + j;
                    continue;
                }

                var changed = distance[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                distance[i, j] = Math.Min(changed, Math.Min(distance[i - 1, j], distance[i, j - 1]) + 1);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    distance[i, j] = Math.Min(distance[i, j], distance[i - 2, j - 2] + 1);
                }
            }
        }

        return distance[a.Length, b.Length];
    }
}
