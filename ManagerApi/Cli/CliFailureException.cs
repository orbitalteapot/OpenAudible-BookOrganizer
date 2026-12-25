using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>A command that cannot be carried out, with the reason for a person and the exit code for a script.</summary>
internal sealed class CliFailureException(RunFailure failure, int exitCode) : Exception(failure.Error)
{
    public RunFailure Failure { get; } = failure;
    public int ExitCode { get; } = exitCode;
}
