using System.Runtime.InteropServices;
using AudioFileSorter;
using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>
/// "sort" and "preview": one run, here and now, by the same code as the server's own. They share everything
/// up to the moment something would be written, so that a preview answers for the sort typed after it.
/// </summary>
internal sealed class SortCommand(CliArguments args, Func<string, string?> read, CliConsole console, TimeProvider time)
{
    private readonly bool _isPreview = args.Command == CliCommands.Preview;
    private readonly bool _isJson = args.Switch(CliCommands.Json) == true;
    private readonly bool _isQuiet = args.Switch(CliCommands.Quiet) == true;
    private readonly bool _isVerbose = args.Switch(CliCommands.Verbose) == true;

    /// <summary>Runs it until it is done, or until Ctrl+C or a request to stop, such as "docker stop", ends it early.</summary>
    public async Task<int> RunUntilStoppedAsync()
    {
        using var stop = new CancellationTokenSource();
        using var interrupt = CancelOn(PosixSignal.SIGINT, stop);
        using var terminate = CancelOn(PosixSignal.SIGTERM, stop);
        using var hangUp = CancelOn(PosixSignal.SIGHUP, stop);
        return await RunAsync(stop.Token);
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (_isQuiet && _isVerbose)
        {
            throw new CliUsageException("--quiet and --verbose cannot be used together.", args.Command);
        }

        var report = new SortReport { Command = args.Command.Name, Run = RunStatus.Starting(RunTrigger.Manual, UtcNow()) };
        int exitCode;
        SortRequest? request = null;

        // A person can follow on stderr while stdout is kept for the JSON document. A script that asked for that
        // is not told how far it is, unless it asked for that too.
        var isFollowed = !_isJson || console.ErrorIsTerminal || _isVerbose;
        var progress = new ProgressDisplay(
            _isQuiet || !isFollowed ? null : _isJson ? console.Error : console.Out,
            _isJson ? console.ErrorIsTerminal : console.OutIsTerminal,
            // A preview lists them with where they go, once it knows.
            listsChanges: _isVerbose && !_isPreview, console.Width, time);
        try
        {
            request = SortRequest.From(args, read, console.Error);
            report = report with { Request = request };
            progress.Prepare("Reading the library export and looking through the folders…");
            var library = await ReadLibraryAsync(request.CsvPath, cancellationToken);
            report = report with { Warnings = library.Warnings };

            var run = report.Run;
            var reports = new InlineProgress<SortProgressInfo>(info =>
            {
                run = run.With(info);
                progress.Report(info);
            });

            try
            {
                report = await RunAsync(request, library, report, reports, cancellationToken);
                exitCode = report.Run.Counts.Failed > 0 ? ExitCodes.Failed : ExitCodes.Done;
            }
            catch
            {
                // What it got through before it stopped.
                report = report with { Run = run };
                throw;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            report = report with { Run = report.Run.Canceled(null, UtcNow()) };
            exitCode = ExitCodes.Canceled;
        }
        catch (Exception ex) when (ex is not CliUsageException)
        {
            (var failure, exitCode) = ex switch
            {
                CliFailureException known => (known.Failure, known.ExitCode),
                SortPathException path => (RunFailure.From(path.Problem), ExitCodes.UnusablePath),
                SortBusyException => (new RunFailure(ex.Message, RunErrors.DestinationBusy, null), ExitCodes.Busy),
                _ => (new RunFailure(ex.Message, null, null), ExitCodes.Failed)
            };
            report = report with { Run = report.Run.Failed(failure, UtcNow()) };
        }

        progress.Clear();
        CliConsole.Try(() => Print(report));
        return exitCode;
    }

    private async Task<SortReport> RunAsync(
        SortRequest request, CsvParseResult library, SortReport report, IProgress<SortProgressInfo> progress, CancellationToken cancellationToken)
    {
        var sorter = new FileSorter();

        // Verbose lists every one. The JSON document has as many as the web API gives.
        var options = _isVerbose && !_isJson ? request.Options with { MaxProblems = int.MaxValue } : request.Options;
        if (!_isPreview)
        {
            var summary = await sorter.SortAudioFiles(
                request.SourcePath, request.DestinationPath, library.Books, options, progress, cancellationToken);
            return report with { Run = report.Run.Completed(summary, UtcNow()) };
        }

        var preview = await sorter.PreviewAsync(
            request.SourcePath, request.DestinationPath, library.Books, options, progress, cancellationToken);
        var totals = new SortSummary(preview.TotalBooks, preview.Counts, preview.Problems, preview.ProblemCount);
        return report with { Run = report.Run.Completed(totals, UtcNow()), Preview = preview };
    }

    /// <exception cref="CliFailureException">The export cannot be read, or is no export.</exception>
    private static async Task<CsvParseResult> ReadLibraryAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await LibraryReader.ParseAsync(path, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            throw new CliFailureException(
                new RunFailure($"{path} cannot be used. {ex.Message}", RunErrors.CsvInvalid, RunErrors.CsvPathField), ExitCodes.UnusablePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliFailureException(
                new RunFailure($"The library export cannot be read right now: {ex.Message}", null, RunErrors.CsvPathField), ExitCodes.UnusablePath);
        }
    }

    private void Print(SortReport report)
    {
        if (_isJson)
        {
            console.Out.WriteLine(report.ToJson());
            return;
        }

        foreach (var warning in report.Warnings)
        {
            console.Error.WriteLine($"Warning: {CliConsole.Clean(warning)}");
        }

        if (report.Run.Error is not null)
        {
            console.Error.WriteLine($"book-organizer: {CliConsole.Clean(report.Run.Error)}");
        }

        new SortReportPrinter(console, _isQuiet, _isVerbose).Print(report);
    }

    private DateTime UtcNow() => time.GetUtcNow().UtcDateTime;

    private static PosixSignalRegistration CancelOn(PosixSignal signal, CancellationTokenSource stop) =>
        PosixSignalRegistration.Create(signal, context =>
        {
            // The first asks the run to end tidily. A second, from someone who cannot wait for that, ends the
            // program the way it would have ended without this.
            context.Cancel = !stop.IsCancellationRequested;
            stop.Cancel();
        });
}
