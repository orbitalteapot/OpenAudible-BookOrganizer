namespace ManagerApi.Cli;

/// <summary>What the program exits with, for the scripts and scheduled jobs that run it. Listed in the help, so changing one breaks promises.</summary>
internal static class ExitCodes
{
    public const int Done = 0;

    /// <summary>The run failed, or some of its books did.</summary>
    public const int Failed = 1;

    /// <summary>The command itself is wrong, so trying it again changes nothing.</summary>
    public const int WrongUsage = 2;

    /// <summary>A file or folder it was given cannot be used.</summary>
    public const int UnusablePath = 3;

    /// <summary>Another sort is running for this destination.</summary>
    public const int Busy = 4;

    /// <summary>"update" found a newer version.</summary>
    public const int UpdateAvailable = 10;

    /// <summary>What a shell reports for a program that Ctrl+C ended.</summary>
    public const int Canceled = 130;
}
