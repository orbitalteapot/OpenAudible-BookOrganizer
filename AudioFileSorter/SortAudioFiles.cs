using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Copies an OpenAudible library into an Author / Series / Book folder structure, one folder per book.
/// </summary>
public class FileSorter
{
    private const string NotFoundMessage = "No audio file for this book in the source folder";

    /// <summary>What problems about the destination as a whole, rather than one book, are listed under.</summary>
    private const string DestinationProblemSubject = "Destination folder";

    /// <summary>
    /// Sorts Open Audible books into the provided destination path, going by and then updating the
    /// record of which book is in which folder that sorts keep there (see <see cref="LibraryManifest"/>).
    /// </summary>
    /// <param name="source">Source folder containing audio files.</param>
    /// <param name="destination">Destination folder to sort files into.</param>
    /// <param name="books">List of audiobook metadata. Never modified.</param>
    /// <param name="options">Per-run settings. Defaults to <see cref="SortOptions.Default"/>.</param>
    /// <param name="progress">
    /// Optional progress reporter, called once after planning and once per finished book. Reports
    /// are made in order from the worker threads, so the handler should be quick.
    /// </param>
    /// <param name="cancellationToken">Token used to abort the run.</param>
    /// <exception cref="SortPathException">The paths cannot be used; see <see cref="SortPathValidator"/>.</exception>
    /// <exception cref="IOException">
    /// The destination's record of its books cannot be read right now (see <see cref="LibraryManifest.Load"/>),
    /// or cannot be brought up to date before sorting (see <see cref="SaveBeforeSorting"/>). Nothing was sorted.
    /// </exception>
    /// <exception cref="SortBusyException">Another sort is running for this destination. Nothing was sorted.</exception>
    public async Task<SortSummary> SortAudioFiles(
        string source,
        string destination,
        IReadOnlyList<OpenAudible> books,
        SortOptions? options = null,
        IProgress<SortProgressInfo>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(books);
        options ??= SortOptions.Default;

        // These used to be logged and swallowed, which left the UI waiting for a run that was
        // never going to report anything.
        var pathProblem = SortPathValidator.Validate(null, source, destination, options.CreateDestination);
        if (pathProblem is not null)
        {
            throw new SortPathException(pathProblem);
        }

        var destinationRoot = Path.GetFullPath(destination);

        // Before the record is read: what another sort is about to change must not be planned from.
        using var destinationLock = DestinationLock.Acquire(destinationRoot);
        var manifest = LibraryManifest.Load(destinationRoot);
        SaveBeforeSorting(manifest);

        var run = new Run(source, destinationRoot, books, options, manifest, new RunTally(books.Count, progress));
        try
        {
            await SortBooksAsync(run, () => new LiveFiles(), cancellationToken);
        }
        finally
        {
            // Only once every copy has finished: a folder one book moved out of can be the folder
            // another book is about to be copied into.
            RemoveEmptiedFolders(run.Attempts.SelectMany(attempt => attempt.Files.LeftFolders), destinationRoot);

            // Whatever ended the run: the books sorted before a cancel or a failure are where they
            // are, and the next sort has to know they are theirs.
            SaveManifest(run);
        }

        return run.Tally.ToSummary();
    }

    /// <summary>
    /// Finds out what <see cref="SortAudioFiles"/> would do with the same arguments, without writing anything
    /// to the destination: no file, no folder, no record, no lock. The books are planned and compared
    /// by the same code, in full when <see cref="SortOptions.ComparisonMode"/> says so, which takes as long as
    /// a sort's checks do. What only shows on writing is not foreseen: a full disk, a folder that cannot be written.
    ///
    /// A destination that does not exist is previewed as an empty one: whether to create it is asked when sorting.
    /// </summary>
    /// <inheritdoc cref="SortAudioFiles" path="/param"/>
    /// <exception cref="SortPathException">The paths cannot be used; see <see cref="SortPathValidator"/>.</exception>
    /// <exception cref="IOException">The destination's record of its books cannot be read right now.</exception>
    public async Task<SortPreview> PreviewAsync(
        string source,
        string destination,
        IReadOnlyList<OpenAudible> books,
        SortOptions? options = null,
        IProgress<SortProgressInfo>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(books);

        var pathProblem = SortPathValidator.ValidateSource(source) ?? SortPathValidator.InspectDestination(source, destination);
        if (pathProblem is not null and not { Code: SortPathProblemCode.DestinationMissing })
        {
            throw new SortPathException(pathProblem);
        }

        var destinationRoot = Path.GetFullPath(destination);
        var run = new Run(
            source, destinationRoot, books, options ?? SortOptions.Default,
            LibraryManifest.Load(destinationRoot), new RunTally(books.Count, progress));

        var movedAway = PreviewFiles.NothingMoved();
        await SortBooksAsync(run, () => new PreviewFiles(movedAway), cancellationToken);
        foreach (var attempt in run.Attempts)
        {
            if (LeftBehindBy(run.Manifest, attempt) is { } left && LeftBehindProblem(run.Manifest, attempt.Item, left) is { } problem)
            {
                run.Tally.AddProblem(problem);
            }
        }

        var items = run.Results.Select(result => ToPreviewItem(result, destinationRoot)).ToList();
        var summary = run.Tally.ToSummary();
        return new SortPreview(
            summary.TotalBooks, summary.Counts, items.Sum(item => item.Bytes), items, summary.Problems, summary.ProblemCount);
    }

    private static PreviewItem ToPreviewItem(BookResult result, string destinationRoot)
    {
        var item = result.Item;
        var to = item.TargetDirectory is null ? null : RelativeFolder(destinationRoot, item.TargetDirectory);
        var from = result.Files.LeftFolders.Count == 0 ? null : RelativeFolder(destinationRoot, result.Files.LeftFolders[0]);
        var messages = new[] { item.HasWork ? item.Warning : null, result.Problem?.Message }.OfType<string>().ToList();

        // A book that failed has left nothing that is worth telling where from: the message says what is wrong.
        return new PreviewItem(
            item.Title,
            result.Outcome,
            result.Outcome == PreviewAction.Moved || (from != to && result.Outcome != PreviewAction.Failed) ? from : null,
            to,
            result.Outcome == PreviewAction.Failed ? 0 : result.Files.BytesWritten,
            messages.Count == 0 ? null : string.Join(" ", messages));
    }

    private static string RelativeFolder(string root, string folder) =>
        Path.GetRelativePath(root, folder).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>One sort, or one preview: what it was given, and what has come of it so far.</summary>
    private sealed record Run(
        string Source,
        string DestinationRoot,
        IReadOnlyList<OpenAudible> Books,
        SortOptions Options,
        LibraryManifest Manifest,
        RunTally Tally)
    {
        /// <summary>The books set to work on, whatever then came of each.</summary>
        public ConcurrentBag<Attempt> Attempts { get; } = [];

        /// <summary>What came of each book, in the export's order. Complete once the run is.</summary>
        public BookResult[] Results { get; } = new BookResult[Books.Count];
    }

    /// <summary>What came of one book, and what was done to the destination for it.</summary>
    private sealed record BookResult(PlannedCopy Item, PreviewAction Outcome, SortProblem? Problem, DestinationFiles Files);

    /// <summary>
    /// Plans every book of <paramref name="run"/> and sorts each through a <see cref="DestinationFiles"/> of its own
    /// from <paramref name="newFiles"/>, which alone decides whether anything is written.
    /// </summary>
    private static async Task SortBooksAsync(Run run, Func<DestinationFiles> newFiles, CancellationToken cancellationToken)
    {
        var (tally, options) = (run.Tally, run.Options);
        if (run.Manifest.Problem is not null)
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, DestinationProblemSubject, run.Manifest.Problem));
        }

        var ownership = new FileOwnership(run.Manifest);
        var planner = new SortPlanner(options);
        var planned = planner.Plan(run.Books, run.Source, run.DestinationRoot, run.Manifest, cancellationToken);

        foreach (var item in planned.Where(item => item.HasWork && item.Warning is not null))
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, item.Title, item.Warning!));
        }

        cancellationToken.ThrowIfCancellationRequested();
        tally.ReportStart();

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = options.MaxParallelism,
            CancellationToken = cancellationToken
        };

        // The books that wait for a folder last, once the books they wait for have left it.
        var numbered = planned.Select((item, index) => (Item: item, Index: index)).ToLookup(book => book.Item.WaitsForFolder);
        foreach (var batch in new[] { numbered[false], numbered[true] })
        {
            await Parallel.ForEachAsync(batch, parallelOptions, async (book, ct) =>
            {
                // Before its files move, whatever then comes of it: a book whose copy fails or is
                // cancelled once its files are in its new folder is in that folder, and the record
                // has to say so, or a later book of its title may be given it.
                var attempt = new Attempt(book.Item, newFiles());
                if (book.Item.HasWork)
                {
                    run.Attempts.Add(attempt);
                }

                var (outcome, problem) = await SortBookAsync(run, attempt, ownership, ct);
                run.Results[book.Index] = new BookResult(book.Item, outcome, problem, attempt.Files);
                tally.Finish(book.Item.Title, outcome, problem);
            });
        }

        // After every book's outcome: the problems list keeps only the first few hundred, and a
        // library with hundreds of loose files must not crowd out why a book failed.
        foreach (var warning in planner.Warnings)
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, DestinationProblemSubject, warning));
        }
    }

    /// <summary>
    /// Writes the record as it was read, before any file is moved or written, and stops the run when
    /// that fails, as <see cref="LibraryManifest.Load"/> does when it cannot read it. Reading it left off
    /// what is no longer true: books deleted, files gone or changed since they went on record. A sort
    /// that went on anyway would move and write books under a record on disk that still says otherwise,
    /// and one failed save after another is how a record ends up naming another book's file. Nothing is
    /// written when nothing changed, as every quarter of an hour a sort may find.
    /// </summary>
    /// <exception cref="IOException">It cannot be written. The message is worded for the person sorting.</exception>
    private static void SaveBeforeSorting(LibraryManifest manifest)
    {
        try
        {
            manifest.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"Could not update its record of which book is in which folder (the {LibraryManifest.FileName} file), so nothing " +
                $"was sorted: {ex.Message} Sort again once the file can be written.",
                ex);
        }
    }

    /// <summary>
    /// Records where each book this run worked on is, beside what earlier runs recorded, and writes
    /// the manifest. By now files have moved, so not being able to write it is reported rather than
    /// allowed to fail the run. It costs no book anything: a file the record on disk names vouches for
    /// its book only while it holds what it held when it went on record (see <see cref="LibraryManifest.IsRecorded"/>),
    /// and the next sort finds the books in their folders again.
    ///
    /// Only what is provably the book's goes on record (see <see cref="Attempt.Proven"/>), never merely
    /// what is at its destination: the record is what later lets a sort replace or move a file, so a
    /// file the copier left alone as not the book's, maybe another book's only copy, must never get on it.
    ///
    /// A book keeps on record every file of its own that is still there beside the ones proven this
    /// run: a PDF no longer in the source, or the audio in a format it has since changed from, is still
    /// its own, and must not look like a stray file another book may take. That holds for a file a
    /// book that moved could not take along too (see <see cref="KeepLeftBehind"/>).
    ///
    /// Where the book's files are is what counts, not whether its copy succeeded: one that failed or was
    /// cancelled after its files moved is in its new folder. A book with nothing proven in its folder
    /// keeps what was recorded for it.
    ///
    /// A file proven this run goes on record with what it holds now; one kept from before with what it
    /// held when it first went on record, never what it holds now (see <see cref="LibraryManifest.Set"/>).
    /// </summary>
    private static void SaveManifest(Run run)
    {
        var (manifest, tally) = (run.Manifest, run.Tally);
        var sameFile = StringComparer.FromComparison(PathSanitizer.PathComparison);
        foreach (var attempt in run.Attempts.Where(attempt => attempt.Item.BookId is not null && attempt.Proven.Count > 0))
        {
            var item = attempt.Item;
            var recorded = manifest.Get(item.BookId!);

            var moved = HasMovedFrom(recorded, item);
            var proven = attempt.Proven
                .Where(File.Exists)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Distinct(sameFile)
                .ToList();
            var kept = recorded is not null && !moved
                ? recorded.Files
                    .Where(name => !proven.Contains(name, sameFile) && recorded.Stamps.ContainsKey(name) && File.Exists(Path.Combine(recorded.Folder, name)))
                    .ToList()
                : [];

            if (proven.Count == 0 && kept.Count == 0)
            {
                continue;
            }

            var entry = new ManifestEntry(item.TargetDirectory!, [.. proven, .. kept], item.Title)
            {
                Stamps = kept.ToDictionary(name => name, name => recorded!.Stamps[name], StringComparer.Ordinal)
            };

            // Asked before the book's entry is replaced: it goes by what was recorded for it.
            var left = LeftBehindBy(manifest, attempt);
            Record(manifest, item.BookId!, entry, tally);
            if (left is not null)
            {
                KeepLeftBehind(manifest, item, left, tally);
            }
        }

        try
        {
            manifest.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            tally.AddProblem(new SortProblem(
                SortProblemKind.Warning,
                DestinationProblemSubject,
                $"Could not save its record of which book is in which folder (the {LibraryManifest.FileName} file): {ex.Message} " +
                "The next sort finds the books in their folders again."));
        }
    }

    /// <summary>One book this run set to work on, and what of it has been proven so far.</summary>
    private sealed class Attempt(PlannedCopy item, DestinationFiles files)
    {
        public PlannedCopy Item { get; } = item;
        public DestinationFiles Files { get; } = files;

        /// <summary>
        /// The files in the book's folder proven to be its own, added as each settles, so a run cancelled
        /// part way records what was proven before the cancel and nothing else: moved in under
        /// <see cref="FileOwnership.MayMove"/>, written by the copy, or found to be its download. Never a
        /// file the copier left alone (<see cref="FileOutcome.Refused"/>). Only the book's own worker adds
        /// to it, and it is read once every worker is done.
        /// </summary>
        public List<string> Proven { get; } = [];
    }

    /// <summary>
    /// Whether the book's folder is another than the one <paramref name="recorded"/> for it. As the disk tells
    /// folders apart: on a case-sensitive one "Author/foo" is not the book's "Author/Foo", and the names
    /// recorded for the one must never be taken for files in the other.
    /// </summary>
    private static bool HasMovedFrom(ManifestEntry? recorded, PlannedCopy item) =>
        recorded is not null && !string.Equals(recorded.Folder, item.TargetDirectory, PathSanitizer.PathComparison);

    /// <summary>What a book that moved left in its old folder, as its new folder already had a file of the name, or null when nothing.</summary>
    private static ManifestEntry? LeftBehindBy(LibraryManifest manifest, Attempt attempt)
    {
        if (attempt.Item.BookId is not { } bookId || attempt.Proven.Count == 0 ||
            manifest.Get(bookId) is not { } recorded || !HasMovedFrom(recorded, attempt.Item))
        {
            return null;
        }

        var left = recorded.Files.Where(name => recorded.Stamps.ContainsKey(name) && attempt.Files.Exists(Path.Combine(recorded.Folder, name))).ToList();
        return left.Count == 0 ? null : recorded with { Files = left };
    }

    /// <summary>
    /// Keeps on record, apart from the book, the files a book that moved left in its old folder (its
    /// new folder already had a file of the name, which is never replaced), so that folder is still
    /// given to no other book, and names them in the problems for the person to sort out.
    /// </summary>
    private static void KeepLeftBehind(LibraryManifest manifest, PlannedCopy item, ManifestEntry left, RunTally tally)
    {
        Record(manifest, $"{item.BookId} left in {RelativeFolder(manifest.Root, left.Folder)}", left, tally);
        if (LeftBehindProblem(manifest, item, left) is { } problem)
        {
            tally.AddProblem(problem);
        }
    }

    /// <summary>What to say about the files a book left behind. Null for only a cover or details, which are in no one's way.</summary>
    private static SortProblem? LeftBehindProblem(LibraryManifest manifest, PlannedCopy item, ManifestEntry left)
    {
        var files = left.Files.Where(name => !PlannedCopy.IsCourtesyFile(name)).ToList();
        if (files.Count == 0)
        {
            return null;
        }

        var relativeFolder = Path.GetRelativePath(manifest.Root, left.Folder);
        return new SortProblem(
            SortProblemKind.Warning,
            item.Title,
            $"Left {string.Join(", ", files.Select(name => $"\"{Path.Combine(relativeFolder, name)}\""))} in the folder the book moved out of, " +
            "as its new folder already has a file of that name. No other book is filed in that folder; if it is an old copy, delete it.");
    }

    /// <summary>Records a book's entry, and says so when it cannot be: then nothing keeps another book out of its folder.</summary>
    private static void Record(LibraryManifest manifest, string bookId, ManifestEntry entry, RunTally tally)
    {
        if (!manifest.Set(bookId, entry))
        {
            tally.AddProblem(new SortProblem(
                SortProblemKind.Warning,
                entry.Title,
                $"Could not record that the book is in \"{Path.GetRelativePath(manifest.Root, entry.Folder)}\", so a later book of " +
                "the same title could be filed in that folder."));
        }
    }

    /// <summary>
    /// Deletes the folders that moving books left empty, such as an old "Book 1" folder or a
    /// standalone book's folder after the book joined a series, and any parent left empty as a
    /// result. A folder holding anything at all, a hidden file included, is left alone, and the
    /// destination folder itself is never removed.
    /// </summary>
    private static void RemoveEmptiedFolders(IEnumerable<string> folders, string destinationRoot)
    {
        var root = Path.TrimEndingDirectorySeparator(destinationRoot);

        // Deepest first, so a parent is only looked at after the folders inside it are gone.
        foreach (var start in folders.Distinct(StringComparer.Ordinal).OrderByDescending(folder => folder.Length))
        {
            for (var folder = start;
                 folder is not null && PathSanitizer.IsWithin(root, folder) &&
                 !string.Equals(Path.TrimEndingDirectorySeparator(folder), root, StringComparison.Ordinal);
                 folder = Path.GetDirectoryName(folder))
            {
                try
                {
                    if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any())
                    {
                        break;
                    }

                    Directory.Delete(folder, recursive: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Tidying up is a courtesy; a folder that cannot go stays, empty and harmless.
                    break;
                }
            }
        }
    }

    /// <summary>What one file needed.</summary>
    private enum FileOutcome
    {
        /// <summary>Already up to date, so nothing was written.</summary>
        UpToDate,

        /// <summary>Written where nothing was before.</summary>
        Created,

        /// <summary>An existing, out-of-date file was replaced.</summary>
        Replaced,

        /// <summary>
        /// A different file is already there that is not provably this book's, so it was left alone
        /// (see <see cref="FileOwnership"/>).
        /// </summary>
        Refused
    }

    /// <summary>
    /// The last line of defence against one book overwriting another. Whatever the planner decided,
    /// a file already in the destination is only replaced, or moved into a book's folder, when it is
    /// provably that book's: the record says so (see <see cref="LibraryManifest"/>), or its content is
    /// the book's own download. A wrong guess about which folder belongs to which book then costs a
    /// book being skipped with a message, never someone's only copy.
    /// </summary>
    private sealed class FileOwnership(LibraryManifest manifest)
    {
        /// <summary>
        /// Whether the record says <paramref name="path"/> is the book's: on record for it, and still holding
        /// what it held when it went on record, never by its name alone (see <see cref="LibraryManifest.IsRecorded"/>).
        /// The record in memory is only changed once every book is done.
        /// </summary>
        public bool IsRecordedFor(string? bookId, string path) => bookId is not null && manifest.IsRecorded(bookId, path);

        /// <summary>
        /// Whether <paramref name="file"/> may be moved into place for the book, whose download
        /// <paramref name="isTheBooks"/> compares it with when there is one. Never by its name or where it
        /// lies alone, not even a PDF named like the book beside the book's own audio: older versions numbered each type of file on its
        /// own, so beside one book's "Title.m4b" lies the "Title.pdf" of a same-titled book that had only
        /// its PDF then, and that may be its only copy. Moved in, it would go on record as the book's,
        /// and the book's next download of its PDF would replace it.
        /// </summary>
        public bool MayMove(string? bookId, string file, Func<string, bool>? isTheBooks)
        {
            return IsRecordedFor(bookId, file) || (isTheBooks is not null && isTheBooks(file));
        }
    }

    /// <summary>Sorts one book, turning anything that goes wrong into a problem for the report.</summary>
    private static async Task<(PreviewAction Outcome, SortProblem? Problem)> SortBookAsync(
        Run run,
        Attempt attempt,
        FileOwnership ownership,
        CancellationToken cancellationToken)
    {
        var item = attempt.Item;

        // Nothing to copy is not the same as nothing to do. A book listed in the export whose file
        // is not in the source folder has to be reported as missing, not as up to date — telling
        // someone their un-downloaded books are already organized is worse than saying nothing.
        if (item.IsMissingFromSource)
        {
            // The warning says why, when there is a file but it cannot be the book yet.
            return (PreviewAction.NotFound, new SortProblem(SortProblemKind.NotFound, item.Title, item.Warning ?? NotFoundMessage));
        }

        if (!item.HasWork)
        {
            // No warning means the same file was listed twice, and the first listing copies it.
            return item.Warning is null
                ? (PreviewAction.UpToDate, null)
                : (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, item.Warning));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await ProcessPlannedCopy(run, attempt, ownership, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, $"Could not copy the file: {ex.Message}"));
        }
    }

    private static async Task<(PreviewAction Outcome, SortProblem? Problem)> ProcessPlannedCopy(
        Run run,
        Attempt attempt,
        FileOwnership ownership,
        CancellationToken cancellationToken)
    {
        var (item, files, comparisonMode) = (attempt.Item, attempt.Files, run.Options.ComparisonMode);
        if (item.WaitsForFolder && files.HoldsBookFolders(item.TargetDirectory!, except: run.Manifest.Get(item.BookId!)?.Folder))
        {
            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, OccupiedMessage(item.TargetDirectory!)));
        }

        files.CreateFolder(item.TargetDirectory!);

        var movedHere = new List<string>();
        var leftAlone = new List<string>();
        var courtesyProblems = new List<string>();

        Func<string, bool>? Same(string? source) => source is null ? null : file => FileComparison.AreSameQuick(source, file);
        var moves = new List<(string? From, string? To, Func<string, bool>? IsTheBooks)>
        {
            (item.AudioMoveFrom, item.AudioDestination, Same(item.AudioSource)),
            (item.PdfMoveFrom, item.PdfDestination, Same(item.PdfSource)),
            (item.CoverMoveFrom, item.CoverDestination, Same(item.CoverSource)),
            (item.DetailsMoveFrom, item.DetailsDestination, file => FileComparison.Holds(file, item.Details!))
        };
        moves.AddRange(item.OtherMoves.Select(move => ((string?)move.From, (string?)move.To, (Func<string, bool>?)null)));

        foreach (var (from, to, isTheBooks) in moves)
        {
            if (from is null || to is null || files.Exists(to) || !files.Exists(from))
            {
                continue;
            }

            var isCourtesy = PlannedCopy.IsCourtesyFile(from);
            if (!ownership.MayMove(item.BookId, from, isTheBooks))
            {
                if (!isCourtesy)
                {
                    leftAlone.Add(from);
                }

                continue;
            }

            try
            {
                files.Move(from, to);
                movedHere.Add(to);
                attempt.Proven.Add(to);
            }
            catch (Exception ex) when (isCourtesy && ex is IOException or UnauthorizedAccessException)
            {
                courtesyProblems.Add($"Could not move \"{Path.GetFileName(from)}\" along with the book: {ex.Message}");
            }
        }

        // A file moved in above is provably this book's; anything else already there has to be on record as its.
        bool MayReplace(string destination) =>
            ownership.IsRecordedFor(item.BookId, destination) ||
            movedHere.Contains(destination, StringComparer.FromComparison(PathSanitizer.PathComparison));

        // A book is its audio: beside audio that is not the book's, its PDF would be filed with another book.
        var audio = await CopyIfNeededAsync(item.AudioSource, item.AudioDestination);
        if (audio == FileOutcome.Refused)
        {
            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, RefusedMessage(item.AudioDestination!)));
        }

        var pdf = await CopyIfNeededAsync(item.PdfSource, item.PdfDestination);

        // One a person put there themselves is theirs to keep, so being refused is no problem to report.
        var cover = await TryCourtesyAsync("cover", () => CopyIfNeededAsync(item.CoverSource, item.CoverDestination));
        var details = await TryCourtesyAsync("details", WriteDetailsIfNeededAsync);

        var messages = pdf == FileOutcome.Refused ? [RefusedMessage(item.PdfDestination!)]
            : leftAlone.Count > 0 ? new List<string> { LeftAloneMessage(leftAlone) }
            : [];
        messages.AddRange(courtesyProblems);
        var problem = messages.Count == 0 ? null : new SortProblem(SortProblemKind.Warning, item.Title, string.Join(" ", messages));

        // One bucket per book, in the order SortCounts documents: a moved file that then turned out
        // to be stale is Updated, and a book whose audio is new but whose PDF was already there is New.
        if (audio == FileOutcome.Replaced || pdf == FileOutcome.Replaced)
        {
            return (PreviewAction.Updated, problem);
        }

        if (audio == FileOutcome.Created || pdf == FileOutcome.Created)
        {
            return (PreviewAction.New, problem);
        }

        // A cover or details added to a book that was there already, or brought up to date.
        if (new[] { cover, details }.Any(outcome => outcome is FileOutcome.Created or FileOutcome.Replaced))
        {
            return (PreviewAction.Updated, problem);
        }

        return (movedHere.Count > 0 ? PreviewAction.Moved : PreviewAction.UpToDate, problem);

        async Task<FileOutcome> CopyIfNeededAsync(string? source, string? destination)
        {
            return source is null || destination is null
                ? FileOutcome.UpToDate
                : await PutInPlaceAsync(
                    destination,
                    current => IsUpToDateAsync(source, current, comparisonMode, cancellationToken),
                    () => files.CopyAsync(source, destination, cancellationToken));
        }

        async Task<FileOutcome> WriteDetailsIfNeededAsync()
        {
            return item.Details is not { } content || item.DetailsDestination is not { } destination
                ? FileOutcome.UpToDate
                : await PutInPlaceAsync(
                    destination,
                    current => Task.FromResult(FileComparison.Holds(current, content)),
                    () => files.WriteAsync(content, destination, cancellationToken));
        }

        async Task<FileOutcome> PutInPlaceAsync(string destination, Func<string, Task<bool>> isUpToDate, Func<Task> write)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var outcome = !files.Exists(destination) ? FileOutcome.Created
                : await isUpToDate(files.Readable(destination)) ? FileOutcome.UpToDate
                : MayReplace(destination) ? FileOutcome.Replaced
                : FileOutcome.Refused;
            if (outcome is FileOutcome.Created or FileOutcome.Replaced)
            {
                await write();
            }

            // Written now, or found to be the download: either way the file there is the book's.
            if (outcome != FileOutcome.Refused)
            {
                attempt.Proven.Add(destination);
            }

            return outcome;
        }

        async Task<FileOutcome> TryCourtesyAsync(string what, Func<Task<FileOutcome>> put)
        {
            try
            {
                return await put();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                courtesyProblems.Add($"The book is sorted, but its {what} could not be written: {ex.Message}");
                return FileOutcome.Refused;
            }
        }
    }

    private static string OccupiedMessage(string folder) =>
        $"Left where it is for now: its folder {folder} still holds the folders of other books. " +
        "Sort again once those have been sorted.";

    private static string RefusedMessage(string destination) =>
        $"A different file is already at {destination}, and it is not on record as this book's, so it was left alone. " +
        "If it is an old copy of this book, delete it and sort again.";

    private static string LeftAloneMessage(IEnumerable<string> files) =>
        $"Left {string.Join(", ", files)} where it was: it is not on record as this book's and differs from the download. " +
        "If it is an old copy, delete it.";

    /// <summary>
    /// Decides whether the file already at the destination still matches its source. Returning
    /// false means "replace it", so every uncertain case has to answer false: a book the user
    /// re-downloaded must not stay stale because a check could not make up its mind.
    /// </summary>
    private static Task<bool> IsUpToDateAsync(
        string sourceFile,
        string destinationFile,
        FileComparisonMode comparisonMode,
        CancellationToken cancellationToken)
    {
        return comparisonMode == FileComparisonMode.Full
            ? FileComparison.AreIdenticalAsync(sourceFile, destinationFile, cancellationToken)
            : Task.FromResult(FileComparison.AreSameQuick(sourceFile, destinationFile));
    }

    /// <summary>
    /// The running totals of one sort. Workers finish books concurrently, so counting, recording
    /// the problem and reporting happen under one lock: each report is a consistent snapshot (the
    /// counts add up to the books finished), and reports arrive in the order the books finished,
    /// so a slow report can never overwrite a newer one.
    /// </summary>
    private sealed class RunTally(int totalBooks, IProgress<SortProgressInfo>? progress)
    {
        private readonly object _lock = new();

        // Immutable, so every snapshot can share it instead of copying up to 500 problems per book.
        private ImmutableList<SortProblem> _problems = [];

        // Kept apart from the capped list above, which stops at the oldest 500: a page following
        // the run wants the latest ones.
        private ImmutableList<SortProblem> _recentProblems = [];
        private int _problemCount;
        private SortCounts _counts = SortCounts.Empty;

        public void AddProblem(SortProblem problem)
        {
            lock (_lock)
            {
                RecordProblem(problem);
            }
        }

        /// <summary>Reports the run as started, so the total and any planning problems show at once.</summary>
        public void ReportStart()
        {
            lock (_lock)
            {
                progress?.Report(Snapshot(currentTitle: null));
            }
        }

        public void Finish(string title, PreviewAction outcome, SortProblem? problem)
        {
            lock (_lock)
            {
                _counts = Add(_counts, outcome);
                if (problem is not null)
                {
                    RecordProblem(problem);
                }

                progress?.Report(Snapshot(title));
            }
        }

        public SortSummary ToSummary()
        {
            lock (_lock)
            {
                return new SortSummary(totalBooks, _counts, _problems, _problemCount);
            }
        }

        private void RecordProblem(SortProblem problem)
        {
            _problemCount++;
            if (_problems.Count < SortSummary.MaxReportedProblems)
            {
                _problems = _problems.Add(problem);
            }

            _recentProblems = _recentProblems.Count < SortProgressInfo.RecentProblemLimit
                ? _recentProblems.Add(problem)
                : _recentProblems.RemoveAt(0).Add(problem);
        }

        private SortProgressInfo Snapshot(string? currentTitle)
        {
            return new SortProgressInfo(
                totalBooks, _counts.Total, currentTitle, _counts, _problems, _recentProblems, _problemCount);
        }

        private static SortCounts Add(SortCounts counts, PreviewAction outcome)
        {
            return outcome switch
            {
                PreviewAction.New => counts with { New = counts.New + 1 },
                PreviewAction.Updated => counts with { Updated = counts.Updated + 1 },
                PreviewAction.Moved => counts with { Moved = counts.Moved + 1 },
                PreviewAction.UpToDate => counts with { UpToDate = counts.UpToDate + 1 },
                PreviewAction.NotFound => counts with { NotFound = counts.NotFound + 1 },
                PreviewAction.Failed => counts with { Failed = counts.Failed + 1 },
                _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
            };
        }
    }
}
