using System.Globalization;
using System.Text;
using AudioFileSorter.Model;

namespace ManagerApi.Cli;

/// <summary>
/// Shows how far a sort or preview is: one line that keeps changing for someone who is watching, and a
/// line now and then for a log.
/// </summary>
/// <param name="writer">Where to, or null to show nothing.</param>
/// <param name="redraws">Whether a line there can be written over.</param>
/// <param name="listsChanges">Also list each book as it is sorted.</param>
internal sealed class ProgressDisplay(
    TextWriter? writer, bool redraws, bool listsChanges, Func<int> width, TimeProvider time)
{
    /// <summary>Drawn at most this often: a library with nothing to do gets through thousands of books a second.</summary>
    private static readonly TimeSpan RedrawEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>A log gets a line for each tenth of the books, and none for a sort that is over in no time.</summary>
    private const int LogEveryPercent = 10;

    private static readonly TimeSpan LogEvery = TimeSpan.FromSeconds(1);

    /// <summary>In the order they are counted in, so that the one that went up tells what came of a book.</summary>
    private static readonly (string Label, Func<SortCounts, int> Count)[] Changes =
    [
        ("New", counts => counts.New),
        ("Updated", counts => counts.Updated),
        ("Moved", counts => counts.Moved),
        ("Failed", counts => counts.Failed)
    ];

    private DateTimeOffset _shownAt = time.GetUtcNow();
    private double _shownPercentage;
    private SortCounts _counts = SortCounts.Empty;

    /// <summary>The columns the line on the screen takes up.</summary>
    private int _lineColumns;

    private bool _isShown = writer is not null;

    /// <summary>What is going on before the first book.</summary>
    public void Prepare(string text)
    {
        Show(() =>
        {
            if (redraws)
            {
                Draw(text);
            }
            else
            {
                writer!.WriteLine(text);
            }
        });
    }

    /// <summary>Called for one report at a time, by whichever thread finished the book.</summary>
    public void Report(SortProgressInfo info) => Show(() => Update(info));

    /// <summary>Wipes the line, for something else to be written in its place.</summary>
    public void Clear() => Show(WipeLine);

    private void Show(Action write) => _isShown = _isShown && CliConsole.Try(write);

    private void Update(SortProgressInfo info)
    {
        if (listsChanges && info.CurrentTitle is not null)
        {
            foreach (var change in Changes.Where(change => change.Count(info.Counts) > change.Count(_counts)))
            {
                WipeLine();
                writer!.WriteLine($"  {change.Label,-12}{CliConsole.Clean(info.CurrentTitle)}");
            }
        }

        _counts = info.Counts;
        var now = time.GetUtcNow();
        var sinceShown = now - _shownAt;
        if (redraws)
        {
            if (sinceShown >= RedrawEvery || _lineColumns == 0)
            {
                Draw($"{Percentage(info)} {Position(info)}  {CliConsole.Clean(info.CurrentTitle ?? "")}".TrimEnd());
                _shownAt = now;
            }
        }
        else if (sinceShown >= LogEvery && info.Percentage >= _shownPercentage + LogEveryPercent && info.CurrentBook < info.TotalBooks)
        {
            writer!.WriteLine($"{Percentage(info)} {Position(info)}");
            (_shownAt, _shownPercentage) = (now, info.Percentage);
        }
    }

    private void WipeLine()
    {
        if (_lineColumns > 0)
        {
            // With spaces rather than an escape sequence, which not every Windows console understands.
            writer!.Write($"\r{new string(' ', _lineColumns)}\r");
            _lineColumns = 0;
        }
    }

    private static string Percentage(SortProgressInfo info) =>
        $"{Math.Floor(info.Percentage).ToString(CultureInfo.InvariantCulture),3}%";

    private static string Position(SortProgressInfo info) =>
        $"{CliText.Number(info.CurrentBook)} of {CliText.Books(info.TotalBooks)}";

    private void Draw(string text)
    {
        // One column short of the edge, where some terminals already go to the next line.
        var line = CliText.Fit(text, width() - 1);
        var columns = line.EnumerateRunes().Sum(CliText.Columns);
        writer!.Write($"\r{line}{new string(' ', Math.Max(0, _lineColumns - columns))}");
        _lineColumns = columns;
    }
}
