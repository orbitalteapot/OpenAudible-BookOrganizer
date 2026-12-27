using AudioFileSorter.Model;
using ManagerApi.Services;

namespace ManagerApi.Cli;

/// <summary>Puts a <see cref="SortReport"/> into words for a person.</summary>
internal sealed class SortReportPrinter(CliConsole console, bool isQuiet, bool isVerbose)
{
    /// <summary>Books and problems listed without --verbose: about a screenful, so the counters are still on it.</summary>
    private const int MaxListed = 20;

    private bool _hasPrinted;

    public void Print(SortReport report)
    {
        var run = report.Run;
        var isPreview = report.Command == CliCommands.Preview.Name;

        // One that never got to its books has nothing to count.
        if (run.Error is not null && run.CurrentBook == 0)
        {
            return;
        }

        if (run.IsCanceled && run.TotalBooks == 0)
        {
            PrintLine("Canceled before the first book.");
            return;
        }

        // By now a verbose sort has listed its books.
        _hasPrinted = isVerbose && !isPreview;
        if (!isQuiet || isPreview)
        {
            if (report.Preview is not null && !isQuiet)
            {
                PrintBooks(report.Preview);
            }

            StartPart();
            PrintLine(Headline(report));
            StartPart();
            PrintCounts(run.Counts);
        }

        PrintProblems(run);
        if (!isQuiet)
        {
            PrintAdvice(report);
        }
    }

    private static string Headline(SortReport report)
    {
        var run = report.Run;
        var took = CliText.Duration((run.FinishedUtc ?? run.StartedUtc)!.Value - run.StartedUtc!.Value);
        var progress = $"after {CliText.Number(run.CurrentBook)} of {CliText.Books(run.TotalBooks)}";
        if (run.IsCanceled)
        {
            return $"Canceled {progress}.";
        }

        if (run.Error is not null)
        {
            return $"Stopped {progress}.";
        }

        return report.Preview is { } preview
            ? $"Preview of {CliText.Books(run.TotalBooks)}: {(preview.BytesToCopy == 0 ? "nothing" : CliText.Bytes(preview.BytesToCopy))} to copy. Nothing has been changed."
            : $"Done in {took}: {CliText.Books(run.TotalBooks)} in the export.";
    }

    private void PrintCounts(SortCounts counts)
    {
        var rows = new (string Label, int Count, ConsoleColor? Color)[]
        {
            ("New", counts.New, ConsoleColor.Green),
            ("Updated", counts.Updated, ConsoleColor.Green),
            ("Moved", counts.Moved, ConsoleColor.Green),
            ("Up to date", counts.UpToDate, null),
            ("Not found", counts.NotFound, ConsoleColor.Yellow),
            ("Failed", counts.Failed, ConsoleColor.Red)
        };
        var width = Math.Max(5, rows.Max(row => CliText.Number(row.Count).Length));
        foreach (var row in rows)
        {
            console.Write($"  {row.Label,-12}");
            console.Write(CliText.Number(row.Count).PadLeft(width), row.Count > 0 ? row.Color : null);
            PrintLine();
        }
    }

    private void PrintBooks(SortPreview preview)
    {
        var changes = preview.Items
            .Where(item => item.Action is PreviewAction.New or PreviewAction.Updated or PreviewAction.Moved)
            .ToList();
        foreach (var item in changes.Take(isVerbose ? int.MaxValue : MaxListed))
        {
            PrintLine($"  {item.Action,-10}{item.Title}");
            var to = item.From is null || item.From == item.To ? item.To : $"{item.From} → {item.To}";
            PrintLine($"            {to}{(item.Bytes > 0 ? $" ({CliText.Bytes(item.Bytes)})" : "")}");
        }

        if (!isVerbose && changes.Count > MaxListed)
        {
            PrintLine($"  … and {CliText.Books(changes.Count - MaxListed)} more. Add --verbose to list them all.");
        }
    }

    /// <summary>
    /// The problems that need someone, the failed books first. Books that are not in the source folder are
    /// most often ones never downloaded, hundreds of them, so those are only listed when asked for.
    /// </summary>
    private void PrintProblems(RunStatus run)
    {
        var shown = run.Problems
            .Where(problem => isVerbose || problem.Kind != SortProblemKind.NotFound)
            .OrderByDescending(problem => problem.IsAboutLibrary)
            .ThenBy(problem => problem.Kind)
            .ToList();
        if (shown.Count > 0)
        {
            StartPart();
        }

        foreach (var problem in shown.Take(isVerbose ? int.MaxValue : MaxListed))
        {
            console.Write(
                $"  {problem.Kind switch { SortProblemKind.NotFound => "Not found", SortProblemKind.Failed => "Failed", _ => "Note" },-12}",
                problem.Kind == SortProblemKind.Failed ? ConsoleColor.Red : ConsoleColor.Yellow);
            PrintLine(problem.Book);
            if (problem.Kind != SortProblemKind.NotFound)
            {
                PrintLine($"              {problem.Message}");
            }
        }

        // Counted from the total, as only a verbose run keeps every problem.
        var unlisted = run.ProblemCount - run.Counts.NotFound - Math.Min(shown.Count, MaxListed);
        if (!isVerbose && unlisted > 0)
        {
            PrintLine($"  … and {CliText.Number(unlisted)} more. Add --verbose to list them.");
        }
    }

    private void PrintAdvice(SortReport report)
    {
        var (run, counts) = (report.Run, report.Run.Counts);
        var advice = new List<string>();
        if (run.IsCanceled && report.Command == CliCommands.Sort.Name)
        {
            advice.Add("What was sorted stays sorted. Sort again to go on from there.");
        }

        if (report.Preview is { FreeBytes: { } free } preview && preview.BytesToCopy > free)
        {
            advice.Add($"There may not be enough room: {CliText.Bytes(preview.BytesToCopy)} to copy, {CliText.Bytes(free)} free on the disk with your library.");
        }

        if (counts.NotFound > 0 && !isVerbose)
        {
            advice.Add(counts.NotFound == 1
                ? "1 book has no audio in the source folder, usually because it is not downloaded yet.\nAdd --verbose to see which."
                : $"{CliText.Books(counts.NotFound)} have no audio in the source folder, usually because they are not downloaded yet.\nAdd --verbose to list them.");
        }

        if (report is { Preview: not null, Request.IsNewLibrary: true })
        {
            advice.Add("No sort has used this destination yet. To start a library there, sort with --new-library.");
        }

        if (advice.Count > 0)
        {
            StartPart();
            console.Out.WriteLine(string.Join(Environment.NewLine, advice));
        }
    }

    /// <summary>Leaves a line between what was printed before and what comes next.</summary>
    private void StartPart()
    {
        if (_hasPrinted)
        {
            console.Out.WriteLine();
        }
    }

    private void PrintLine(string text = "")
    {
        console.Out.WriteLine(CliConsole.Clean(text));
        _hasPrinted = true;
    }
}
