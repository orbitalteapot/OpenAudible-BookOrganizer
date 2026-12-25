namespace ManagerApi.Cli;

/// <summary>The command was typed wrongly. The message is for the person who typed it.</summary>
internal sealed class CliUsageException(string message, CliCommand? command = null) : Exception(message)
{
    /// <summary>The command whose help has the answer, or null when even that is not known.</summary>
    public CliCommand? Command { get; } = command;
}
