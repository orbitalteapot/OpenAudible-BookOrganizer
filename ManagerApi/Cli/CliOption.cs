namespace ManagerApi.Cli;

/// <summary>One option of a command. The parser and the help both go by it, so neither can know one the other does not.</summary>
/// <param name="Name">As it is typed: "--layout".</param>
/// <param name="Description">For the help.</param>
internal sealed record CliOption(string Name, string Description)
{
    /// <summary>What its value is called in the help, or null for a switch, which takes none.</summary>
    public string? ValueName { get; init; }

    /// <summary>The values it takes, or empty when it takes any.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Another name for the same thing.</summary>
    public string? Alias { get; init; }

    /// <summary>The switch that turns it off: "--no-covers".</summary>
    public string? Negation { get; init; }

    public IEnumerable<string> Names => new[] { Name, Alias, Negation }.OfType<string>();

    /// <summary>As the help lists it: "--csv, --export &lt;file&gt;".</summary>
    public string Usage => string.Join(", ", Names) + (ValueName is null ? "" : $" <{ValueName}>");
}

/// <summary>Something the program can be asked to do.</summary>
/// <param name="Name">What is typed after the program's name.</param>
/// <param name="Summary">One line, for the list of commands.</param>
internal sealed record CliCommand(string Name, string Summary)
{
    public IReadOnlyList<CliOption> Options { get; init; } = [];

    /// <summary>What it takes besides options: "[command]" for the help.</summary>
    public string? Argument { get; init; }

    /// <summary>What the help says after the options.</summary>
    public string? Notes { get; init; }
}
