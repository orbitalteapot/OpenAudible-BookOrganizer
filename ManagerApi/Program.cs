using ManagerApi.Cli;

return CommandLine.Run(args, Environment.GetEnvironmentVariable);

/// <summary>Exposed so the integration tests can drive the real application host.</summary>
public partial class Program;
