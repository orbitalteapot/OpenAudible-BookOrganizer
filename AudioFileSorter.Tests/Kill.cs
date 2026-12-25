using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>
/// Kills a sort at a step, counted in what it does to the destination. What it leaves is what it had done by then: a file it
/// was writing is there in part, one it was moving to another disk is there twice, and the folders it had emptied are there
/// still. The record is as it last saved it.
/// </summary>
/// <param name="toAnotherDisk">Whether the sort moves files to another disk, which is a copy and then a delete.</param>
/// <param name="saveEvery">How often the sort saves its record on the way, a minute when null.</param>
internal sealed class Kill(int step, bool toAnotherDisk = false, TimeSpan? saveEvery = null)
{
    private int _steps;
    private byte[]? _record;
    private string[] _folders = [];

    public bool Happened => _steps >= step;

    public async Task SortAsync(TempWorkspace workspace, IReadOnlyList<OpenAudible> books, SortOptions options)
    {
        await Sorter().SortAudioFiles(workspace.Source, workspace.Destination, books, options);
        LeaveAsKilled(workspace.Destination);
    }

    /// <summary>A sorter to kill. Its sort still ends, so <see cref="LeaveAsKilled"/> then undoes what a killed one would not have done.</summary>
    public FileSorter Sorter() => new()
    {
        SaveEvery = saveEvery ?? TimeSpan.FromMinutes(1),
        NewFiles = manifest => new KilledFiles(manifest, inPart => Step(manifest.Root, inPart), toAnotherDisk)
    };

    public void LeaveAsKilled(string destination)
    {
        if (Happened)
        {
            File.WriteAllBytes(Path.Combine(destination, LibraryManifest.FileName), _record!);
            foreach (var folder in _folders)
            {
                Directory.CreateDirectory(folder);
            }
        }
    }

    private void Step(string destination, Action? inPart)
    {
        if (!Happened && ++_steps == step)
        {
            inPart?.Invoke();
            _record = File.ReadAllBytes(Path.Combine(destination, LibraryManifest.FileName));
            _folders = Directory.GetDirectories(destination, "*", SearchOption.AllDirectories);
        }

        if (Happened)
        {
            throw new IOException("Killed.");
        }
    }

    /// <summary>Does nothing any more from a certain step on.</summary>
    /// <param name="step">Called before each step with what is left when the sort is killed in the middle of it, if anything.</param>
    private sealed class KilledFiles(LibraryManifest manifest, Action<Action?> step, bool toAnotherDisk) : LiveFiles(manifest)
    {
        public override void CreateFolder(string folder)
        {
            step(null);
            base.CreateFolder(folder);
        }

        public override Task<bool> MoveAsync(string from, string to, string? source, CancellationToken cancellationToken)
        {
            step(toAnotherDisk ? () => File.Copy(from, to) : null);
            return base.MoveAsync(from, to, source, cancellationToken);
        }

        public override bool FinishMove(string from, string to)
        {
            step(null);
            return base.FinishMove(from, to);
        }

        public override Task<ContentStamp?> CopyAsync(string source, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
        {
            step(() => WriteInPart(destination));
            return base.CopyAsync(source, destination, mayReplace, cancellationToken);
        }

        public override Task<ContentStamp?> WriteAsync(byte[] content, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
        {
            step(() => WriteInPart(destination));
            return base.WriteAsync(content, destination, mayReplace, cancellationToken);
        }

        private static void WriteInPart(string destination) => File.WriteAllText(destination + PartialFileSuffix, "in part");
    }
}
