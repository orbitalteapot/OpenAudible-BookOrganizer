using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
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

    /// <summary>What writes to the destination, for tests that stop a sort between any two steps, as a kill does.</summary>
    internal Func<LibraryManifest, DestinationFiles> NewFiles { get; init; } = manifest => new LiveFiles(manifest);

    /// <summary>How often the books sorted so far go on record while a sort is still going (see <see cref="Progress"/>).</summary>
    internal TimeSpan SaveEvery { get; init; } = TimeSpan.FromMinutes(1);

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
    /// <exception cref="SortPathException">
    /// The paths cannot be used; see <see cref="SortPathValidator"/>. Or the destination's drive went while
    /// sorting: the books sorted until then are on it.
    /// </exception>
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

        var run = new Run(source, destinationRoot, books, options, manifest, new RunTally(books.Count, options.MaxProblems, progress));
        var isPlanned = false;
        try
        {
            await SortBooksAsync(run, SaveAsPlanned, () => NewFiles(manifest), cancellationToken, new Progress(run, SaveEvery).Add);
        }
        finally
        {
            // Not in the empty folder a drive that went has left: a record there would make it the library.
            // Nor when it was canceled while planning: nothing was sorted, and the next sort may still need all there is on record.
            if (isPlanned && !manifest.IsGoneFromDisk())
            {
                // Only once every copy has finished: a folder one book moved out of can be the folder
                // another book is about to be copied into.
                RemoveEmptyFolders(run);

                // Whatever ended the run: the books sorted before a cancel or a failure are where they
                // are, and the next sort has to know they are theirs.
                manifest.FinishMoving();
                SaveManifest(run);
            }
        }

        // Here rather than above, as the drive may also go while the empty folders are removed, and what ended the run is not to be hidden.
        manifest.ThrowIfGoneFromDisk();
        return run.Tally.ToSummary();

        // Planning may have found a book's record under another id than it has now. Should this sort be killed, the next one looks
        // for the files it updated and moved under the id.
        void SaveAsPlanned(IReadOnlyList<PlannedCopy> planned)
        {
            manifest.ThrowIfGoneFromDisk();

            // Before the first file is moved. Not when none is to be: a sort that finds nothing to do leaves the record as it is.
            manifest.StartMoving(planned.SelectMany(MovesOf).Select(move => move.To));
            SaveBeforeSorting(manifest);
            isPlanned = true;
        }
    }

    /// <summary>
    /// Finds out what <see cref="SortAudioFiles"/> would do with the same arguments, without writing anything
    /// to the destination: no file, no folder, no record, no lock. The books are planned and compared
    /// by the same code, in full when <see cref="SortOptions.ComparisonMode"/> says so, which takes as long as
    /// a sort's checks do. What only shows on writing is not foreseen, such as a folder that cannot be written. Whether
    /// there is room for it all is for the caller to say (see <see cref="SortPreview.FreeBytes"/>).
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

        options ??= SortOptions.Default;
        var destinationRoot = Path.GetFullPath(destination);
        var run = new Run(
            source, destinationRoot, books, options,
            LibraryManifest.Load(destinationRoot), new RunTally(books.Count, options.MaxProblems, progress));

        var movedAway = new MovedAwayFiles();
        await SortBooksAsync(run, _ => { }, () => new PreviewFiles(movedAway), cancellationToken);
        foreach (var attempt in run.Attempts)
        {
            if (LeftBehindBy(run, attempt) is { } left && LeftBehindProblem(run.Manifest, attempt.Item, left) is { } problem)
            {
                run.Tally.AddProblem(problem);
            }
        }

        var items = run.Results.Select(result => ToPreviewItem(result, destinationRoot)).ToList();
        var summary = run.Tally.ToSummary();
        return new SortPreview(
            summary.TotalBooks, summary.Counts, items.Sum(item => item.Bytes), items, summary.Problems, summary.ProblemCount)
        {
            FreeBytes = run.Space.FreeBytes()
        };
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
            result.Files.BytesWritten,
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

        /// <summary>The files found to copy from, once the books are planned.</summary>
        public SourceFiles Sources { get; set; } = SourceFiles.None;

        /// <summary>Every file any book was found to have, once the run is complete.</summary>
        public HashSet<string> Proven => _proven ??= Attempts.SelectMany(attempt => attempt.Proven.Keys).ToHashSet(StringComparer.FromComparison(PathSanitizer.PathComparison));

        private HashSet<string>? _proven;

        /// <summary>Whether <paramref name="file"/> is one of those, also when the disk gives it for another spelling of its name.</summary>
        public bool IsProven(string file) =>
            Proven.Contains(file) ||
            ((_provenKeys ??= Proven.Select(PathSanitizer.AnyDisksKey).ToHashSet(StringComparer.Ordinal)).Contains(PathSanitizer.AnyDisksKey(file)) &&
             DestinationFiles.IsSpelledOtherwise(file));

        private HashSet<string>? _provenKeys;

        /// <summary>Whether there is room for what is copied.</summary>
        public DiskSpace Space { get; } = new(DestinationRoot);

        /// <summary>What came of each book, in the export's order. Complete once the run is.</summary>
        public BookResult[] Results { get; } = new BookResult[Books.Count];
    }

    /// <summary>What came of one book, and what was done to the destination for it.</summary>
    private sealed record BookResult(PlannedCopy Item, PreviewAction Outcome, SortProblem? Problem, DestinationFiles Files);

    /// <summary>
    /// Plans every book of <paramref name="run"/> and sorts each through a <see cref="DestinationFiles"/> of its own
    /// from <paramref name="newFiles"/>, which alone decides whether anything is written.
    /// </summary>
    /// <param name="onPlanned">Called before the first book is set to work on.</param>
    /// <param name="onSorted">Called with each book once it is done with, from any thread.</param>
    private static async Task SortBooksAsync(Run run, Action<IReadOnlyList<PlannedCopy>> onPlanned, Func<DestinationFiles> newFiles, CancellationToken cancellationToken, Action<Attempt>? onSorted = null)
    {
        var (tally, options) = (run.Tally, run.Options);
        if (run.Manifest.Problem is not null)
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, DestinationProblemSubject, run.Manifest.Problem) { IsAboutLibrary = true });
        }

        var planner = new SortPlanner(options);
        var planned = planner.Plan(run.Books, run.Source, run.DestinationRoot, run.Manifest, cancellationToken);
        run.Sources = planner.Sources;
        var ownership = new FileOwnership(run.Manifest, run.Sources);

        foreach (var item in planned.Where(item => item.HasWork && item.Warning is not null))
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, item.Title, item.Warning!));
        }

        cancellationToken.ThrowIfCancellationRequested();
        onPlanned(planned);
        tally.ReportStart();

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = options.MaxParallelism,
            CancellationToken = cancellationToken
        };

        // The books that wait for a folder after those they wait for, which have left it by then.
        var batches = planned.Select((item, index) => (Item: item, Index: index)).GroupBy(book => (book.Item.WaitsForFolder, book.Item.Turn)).OrderBy(batch => batch.Key);
        foreach (var batch in batches)
        {
            await Parallel.ForEachAsync(batch, parallelOptions, async (book, ct) =>
            {
                // Before its files move, whatever then comes of it: a book whose copy fails or is
                // cancelled once its files are in its new folder is in that folder, and the record
                // has to say so, or a later book of its title may be given it.
                var attempt = new Attempt(book.Item, newFiles());
                attempt.Files.Space = run.Space;
                if (book.Item.HasWork)
                {
                    run.Attempts.Add(attempt);
                }

                var (outcome, problem) = await SortBookAsync(run, attempt, ownership, ct);
                run.Results[book.Index] = new BookResult(book.Item, outcome, problem, attempt.Files);
                tally.Finish(book.Item.Title, outcome, problem);
                onSorted?.Invoke(attempt);
            });
        }

        if (run.Space.BooksRefused is > 0 and var refused)
        {
            tally.AddProblem(new SortProblem(
                SortProblemKind.Warning,
                DestinationProblemSubject,
                $"The disk with your library is full, so {(refused == 1 ? "1 book was" : $"{refused.ToString("N0", CultureInfo.InvariantCulture)} books were")} " +
                "not copied. Make room on it, or choose another destination, and sort again.") { IsAboutLibrary = true });
        }

        // After every book's outcome: the problems list keeps only a few hundred, and what is wrong with a
        // book comes before what lies loose.
        foreach (var warning in planner.Warnings)
        {
            tally.AddProblem(new SortProblem(SortProblemKind.Warning, DestinationProblemSubject, warning));
        }
    }

    /// <summary>Every file of the book that is to move inside the destination.</summary>
    private static IEnumerable<(string From, string To)> MovesOf(PlannedCopy item)
    {
        return new[]
            {
                (From: item.AudioMoveFrom, To: item.AudioDestination),
                (From: item.PdfMoveFrom, To: item.PdfDestination),
                (From: item.CoverMoveFrom, To: item.CoverDestination),
                (From: item.DetailsMoveFrom, To: item.DetailsDestination)
            }
            .Where(move => move.From is not null && move.To is not null)
            .Select(move => (move.From!, move.To!))
            .Concat(item.OtherMoves);
    }

    /// <summary>
    /// Writes the record as it was read, before any file is moved or written, and stops the run when
    /// that fails, as <see cref="LibraryManifest.Load"/> does when it cannot read it. Reading it left off
    /// what is no longer true: books deleted, files gone since they went on record. A sort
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
    /// Every file goes on record with what it held when it was proven, in this run or an earlier one, never with
    /// what it holds now: a run can take hours, and what a person changed since is not the book's.
    /// </summary>
    private static void SaveManifest(Run run)
    {
        var (manifest, tally) = (run.Manifest, run.Tally);
        foreach (var attempt in run.Attempts)
        {
            PutOnRecord(run, manifest, attempt, tally);
        }

        // Asked again right before it is written: removing the folders of a whole library takes a while on a slow disk.
        if (manifest.IsGoneFromDisk())
        {
            return;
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
                "The next sort finds the books in their folders again.") { IsAboutLibrary = true });
        }
    }

    /// <summary>Records in <paramref name="manifest"/> where the book of <paramref name="attempt"/> is, by what was proven of it (see <see cref="SaveManifest"/>).</summary>
    /// <param name="tally">
    /// Gets the problems there are to tell of. Null while the sort goes on: what a book left behind is only known at the end, so one that moved and seems
    /// to have left something, which may be the next book's by now, waits for that.
    /// </param>
    private static void PutOnRecord(Run run, LibraryManifest manifest, Attempt attempt, RunTally? tally)
    {
        var item = attempt.Item;
        if (item.BookId is null)
        {
            return;
        }

        var sameFile = StringComparer.FromComparison(PathSanitizer.PathComparison);
        var recorded = manifest.Get(item.BookId!);
        if (recorded is not null && attempt.Renewed.Count > 0)
        {
            recorded = recorded with
            {
                Stamps = recorded.Stamps.ToDictionary(
                    file => file.Key,
                    file => attempt.Renewed.TryGetValue(Path.Combine(recorded.Folder, file.Key), out var renewed) ? renewed : file.Value)
            };
            if (tally is null)
            {
                manifest.Set(item.BookId, recorded);
            }
            else
            {
                Record(manifest, item.BookId, recorded, tally);
            }
        }

        if (attempt.Proven.Count == 0)
        {
            return;
        }

        var moved = HasMovedFrom(recorded, item);
        var proven = attempt.Proven.Where(file => File.Exists(file.Key)).ToDictionary(file => Path.GetFileName(file.Key), file => file.Value, sameFile);
        var kept = recorded is not null && !moved
            ? recorded.Files
                .Where(name => !proven.ContainsKey(name) && recorded.Stamps.ContainsKey(name) && File.Exists(Path.Combine(recorded.Folder, name)))
                .ToList()
            : [];

        if (proven.Count == 0 && kept.Count == 0)
        {
            return;
        }

        // What was on record there apart from the book, as it had left it behind or moved it ahead, is with it again.
        var leftId = manifest.IdOfLeftBehind(item.BookId, item.TargetDirectory!);
        if (manifest.Get(leftId) is { } back)
        {
            foreach (var name in back.Files.Where(name => back.Stamps.ContainsKey(name) && File.Exists(Path.Combine(back.Folder, name))))
            {
                proven.TryAdd(name, back.Stamps[name]);
            }

            kept.RemoveAll(proven.ContainsKey);
        }

        var entry = new ManifestEntry(item.TargetDirectory!, [.. proven.Keys, .. kept], item.Title)
        {
            Stamps = proven.Concat(kept.Select(name => KeyValuePair.Create(name, recorded!.Stamps[name]))).ToDictionary(StringComparer.Ordinal)
        };

        if (tally is null)
        {
            if (!moved || !recorded!.Files.Any(name => File.Exists(Path.Combine(recorded.Folder, name))))
            {
                manifest.Remove(leftId);
                manifest.Set(item.BookId, entry);
            }

            return;
        }

        manifest.Remove(leftId);

        // Asked before the book's entry is replaced: it goes by what was recorded for it.
        var left = LeftBehindBy(run, attempt);
        Record(manifest, item.BookId!, entry, tally);
        if (left is not null)
        {
            KeepLeftBehind(manifest, item, left, tally);
        }
    }

    /// <summary>
    /// Puts the books sorted so far on record now and then while the sort goes on, which can take hours. A sort that is killed then only leaves the last
    /// ones off it: those are found again by their content, but only while their author, series and title stay the same.
    /// The record the sort goes by is left as it is, as every worker reads it.
    /// </summary>
    private sealed class Progress(Run run, TimeSpan every)
    {
        private readonly object _lock = new();
        private readonly ConcurrentQueue<Attempt> _sorted = new();
        private readonly Stopwatch _sinceSaved = Stopwatch.StartNew();
        private LibraryManifest? _record;

        public void Add(Attempt attempt)
        {
            _sorted.Enqueue(attempt);
            if (_sinceSaved.Elapsed < every || !Monitor.TryEnter(_lock))
            {
                return;
            }

            try
            {
                _record ??= run.Manifest.Copy();
                while (_sorted.TryDequeue(out var sorted))
                {
                    PutOnRecord(run, _record, sorted, tally: null);
                }

                if (!_record.IsGoneFromDisk())
                {
                    _record.Save();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again later. What is wrong is told of when the sort ends.
            }
            finally
            {
                _sinceSaved.Restart();
                Monitor.Exit(_lock);
            }
        }
    }

    /// <summary>One book this run set to work on, and what of it has been proven so far.</summary>
    private sealed class Attempt(PlannedCopy item, DestinationFiles files)
    {
        public PlannedCopy Item { get; } = item;
        public DestinationFiles Files { get; } = files;

        /// <summary>
        /// The files in the book's folder proven to be its own, by full path, each with what it held when it was
        /// proven. Added as each settles, so a run cancelled part way records what was proven before the cancel
        /// and nothing else: moved in under <see cref="FileOwnership.MayMoveAsync"/>, written by the copy, or found to be
        /// its download. Never a file the copier left alone (<see cref="FileOutcome.Refused"/>), but for the book's own
        /// copy, or one the quick check would take for it, once it was found changed: it goes on record as that (see
        /// <see cref="ContentStamp.Changed"/>), and is never replaced. Only the
        /// book's own worker adds to it, and it is read once every worker is done.
        /// </summary>
        public Dictionary<string, ContentStamp> Proven { get; } = new(StringComparer.FromComparison(PathSanitizer.PathComparison));

        /// <summary>
        /// The files brought up to date where they were on record, before the book was to move, each with what it holds since.
        /// Should they not get to move, that is what they are on record with there.
        /// </summary>
        public Dictionary<string, ContentStamp> Renewed { get; } = new(StringComparer.FromComparison(PathSanitizer.PathComparison));

        /// <summary>What to say of the book's audio in a format it was downloaded in before, once the new one is beside it. Null when there is none.</summary>
        public string? OlderFormat { get; set; }

        /// <summary>What the book's files were renamed to that a new download replaced, but that a person may have changed (see <see cref="FileOwnership.IsOnlyPresumed"/>).</summary>
        public List<string> KeptAside { get; } = [];
    }

    /// <summary>
    /// Whether the book's folder is another than the one <paramref name="recorded"/> for it. As the disk tells
    /// folders apart: on a case-sensitive one "Author/foo" is not the book's "Author/Foo", and the names
    /// recorded for the one must never be taken for files in the other.
    /// </summary>
    private static bool HasMovedFrom(ManifestEntry? recorded, PlannedCopy item) =>
        recorded is not null && !string.Equals(recorded.Folder, item.TargetDirectory, PathSanitizer.PathComparison);

    /// <summary>What a book that moved left in its old folder, as its new folder already had a file of the name, or null when nothing.</summary>
    private static ManifestEntry? LeftBehindBy(Run run, Attempt attempt)
    {
        if (attempt.Item.BookId is not { } bookId || attempt.Proven.Count == 0 ||
            run.Manifest.Get(bookId) is not { } recorded || !HasMovedFrom(recorded, attempt.Item))
        {
            return null;
        }

        var left = recorded.Files.Where(name => recorded.Stamps.ContainsKey(name) && IsLeft(Path.Combine(recorded.Folder, name))).ToList();
        return left.Count == 0 ? null : recorded with { Files = left };

        // Nor is what another book has put there since. A download itself is nothing the book left, nor is its file in its
        // folder when that is only the old one reached another way: a person told to delete either would lose the book.
        bool IsLeft(string file) =>
            attempt.Files.Exists(file) && !run.IsProven(file) && !run.Sources.Contains(file) && !attempt.Proven.Keys.Any(proven => run.Sources.AreOne(file, proven));
    }

    /// <summary>
    /// Keeps on record, apart from the book, the files a book that moved left in its old folder (its
    /// new folder already had a file of the name, which is never replaced), so that folder is still
    /// given to no other book, and names them in the problems for the person to sort out.
    /// </summary>
    private static void KeepLeftBehind(LibraryManifest manifest, PlannedCopy item, ManifestEntry left, RunTally tally)
    {
        Record(manifest, manifest.IdOfLeftBehind(item.BookId!, left.Folder), left, tally);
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
    /// Deletes the folders this run made for books that then could not be put there, and those that moving books left
    /// empty, such as an old "Book 1" folder or a standalone book's folder after the book joined a series, with any
    /// parent left empty as a result. A folder holding anything at all, a hidden file included, is left alone, and neither the
    /// destination folder itself nor the source folder is ever removed.
    /// </summary>
    private static void RemoveEmptyFolders(Run run)
    {
        var root = Path.TrimEndingDirectorySeparator(run.DestinationRoot);

        // The new ones first, as one may be all that is left in the folder a book moved out of.
        foreach (var folder in DeepestFirst(files => files.CreatedFolders))
        {
            TryRemove(folder);
        }

        foreach (var start in DeepestFirst(files => files.LeftFolders))
        {
            for (var folder = start; folder is not null && TryRemove(folder); folder = Path.GetDirectoryName(folder))
            {
            }
        }

        // So a parent is only looked at after the folders inside it are gone.
        IEnumerable<string> DeepestFirst(Func<DestinationFiles, List<string>> folders) =>
            run.Attempts.SelectMany(attempt => folders(attempt.Files)).Distinct(StringComparer.Ordinal).OrderByDescending(folder => folder.Length);

        bool TryRemove(string folder)
        {
            if (!PathSanitizer.IsWithin(root, folder) ||
                string.Equals(Path.TrimEndingDirectorySeparator(folder), root, StringComparison.Ordinal) || run.Sources.AreIn(folder))
            {
                return false;
            }

            try
            {
                if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    return false;
                }

                Directory.Delete(folder, recursive: false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tidying up is a courtesy; a folder that cannot go stays, empty and harmless.
                return false;
            }
        }
    }

    /// <summary>What one of a book's files is to hold: a download, or what the sort writes itself, which has no source.</summary>
    /// <param name="IfUpToDateAsync">What the file at the given path holds, when it is that, and null when it is not.</param>
    /// <param name="WriteAsync">As <see cref="DestinationFiles.CopyAsync"/>, to the given path.</param>
    private sealed record Wanted(
        string? Source,
        Func<string, CancellationToken, Task<ContentStamp?>> IfUpToDateAsync,
        Func<string, Func<bool>?, Task<ContentStamp?>> WriteAsync);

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
        catch (Exception ex) when (ex is OperationCanceledException or SortPathException)
        {
            // Not this book's trouble but the whole run's: the destination went away.
            throw;
        }
        catch (Exception ex)
        {
            var isFull = run.Space.Refuses(ex);
            var messages = new[] { isFull ? "There is not enough room for it on the disk with your library." : $"Could not copy the file: {ex.Message}", KeptAsideMessage(attempt.KeptAside), attempt.OlderFormat }.OfType<string>();
            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, string.Join(" ", messages)));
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

        if (item.WaitsForFiles.Any(files.Exists))
        {
            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, TakenMessage(item.TargetDirectory!)));
        }

        var wanted = new Dictionary<string, Wanted>(StringComparer.FromComparison(PathSanitizer.PathComparison));
        foreach (var (source, destination) in new[]
                 {
                     (item.AudioSource, item.AudioDestination), (item.PdfSource, item.PdfDestination), (item.CoverSource, item.CoverDestination)
                 })
        {
            if (source is not null && destination is not null)
            {
                wanted[destination] = new Wanted(
                    source,
                    (file, token) => IfUpToDateAsync(source, file, comparisonMode, token),
                    (file, mayReplace) => files.CopyAsync(source, file, mayReplace, cancellationToken));
            }
        }

        if (item is { Details: { } content, DetailsDestination: { } detailsDestination })
        {
            wanted[detailsDestination] = new Wanted(
                null,
                (file, _) => Task.FromResult(IfHolds(file, content)),
                (file, mayReplace) => files.WriteAsync(content, file, mayReplace, cancellationToken));
        }

        var moves = MovesOf(item)
            .Select(move => (move.From, move.To, Wanted: wanted.GetValueOrDefault(move.To), IsCourtesy: PlannedCopy.IsCourtesyFile(move.From)))
            .ToList();

        // Nothing of the book moves then, nor is it copied elsewhere: it stays whole where it is until all of it can be read.
        foreach (var from in moves.Where(move => !move.IsCourtesy).Select(move => move.From))
        {
            if (FileComparison.WhyUnreadable(files.Readable(from)) is { } reason)
            {
                return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, UnreadableMessage(from, reason)));
            }
        }

        files.CreateFolder(item.TargetDirectory!);

        // Brought up to date where they are on record, before any of them moves. Whenever a sort is killed, each file then is
        // what the record says or what was downloaded, and the next sort knows it by either. And a book whose
        // new download cannot be copied stays whole in its old folder.
        var settled = new Dictionary<string, (ContentStamp Stamp, FileOutcome? Outcome)>(StringComparer.FromComparison(PathSanitizer.PathComparison));
        foreach (var move in moves.Where(IsToMove))
        {
            try
            {
                await SettleAsync(move.From, move.Wanted);
            }
            catch (Exception ex) when (move.IsCourtesy && ex is IOException or UnauthorizedAccessException)
            {
                // Tried again once it has moved, and told of then.
            }

            if (move.From == item.AudioMoveFrom && !settled.ContainsKey(move.From))
            {
                // Not the sort's to replace, so the book fails, and nothing else of it is written either.
                break;
            }
        }

        // What each file moved into place held then, and what came of comparing it with the download, if it was.
        var movedHere = new Dictionary<string, (ContentStamp Stamp, FileOutcome? Outcome)>(StringComparer.FromComparison(PathSanitizer.PathComparison));
        var leftAlone = new List<string>();
        var courtesyProblems = new List<string>();
        var refusals = new Dictionary<string, string>(StringComparer.Ordinal);

        // A move to another disk is a copy and a delete, and a sort killed between them leaves the file in both places. Only when
        // there is nothing to replace: that the file in the new place is not a person's own copy of it, no record says.
        foreach (var (from, to, wants, _) in moves.Where(move => files.Exists(move.To) && files.Exists(move.From)))
        {
            if (await ownership.MayMoveAsync(item.BookId, from, IfTheBooks(wants, cancellationToken)) is var (stamp, _) &&
                await FileComparison.HashIfIdenticalAsync(files.Readable(from), files.Readable(to), cancellationToken) is { } hash &&
                (stamp.Hash ?? hash) == hash &&
                (wants is null || await wants.IfUpToDateAsync(files.Readable(to), cancellationToken) is not null) &&
                !FileComparison.AreHeldAsOne(files.Readable(from), files.Readable(to)) && files.FinishMove(from, to))
            {
                movedHere[to] = (stamp with { Hash = hash }, null);
                attempt.Proven[to] = movedHere[to].Stamp;
            }
        }

        // Not canceled any more once one of the book's files has moved: the book would be on record in its new folder, and
        // its PDF for good in the old one.
        var whileMoving = cancellationToken;

        // The audio last: a book without an ASIN is known by it, and until it has moved the record still has it.
        foreach (var move in moves.OrderBy(move => move.From == item.AudioMoveFrom).Where(IsToMove))
        {
            try
            {
                if (!settled.TryGetValue(move.From, out var known))
                {
                    if (await ownership.MayMoveAsync(item.BookId, move.From, IfTheBooks(move.Wanted, whileMoving)) is not (var stamp, var isDownload))
                    {
                        if (!move.IsCourtesy)
                        {
                            leftAlone.Add(move.From);
                        }

                        continue;
                    }

                    known = (stamp, isDownload ? FileOutcome.UpToDate : null);
                }

                if (await files.MoveAsync(move.From, move.To, move.Wanted?.Source, whileMoving))
                {
                    whileMoving = CancellationToken.None;
                    movedHere[move.To] = known;
                    attempt.Proven[move.To] = known.Stamp;
                }
            }
            catch (Exception ex) when (move.IsCourtesy && ex is IOException or UnauthorizedAccessException)
            {
                courtesyProblems.Add($"Could not move \"{Path.GetFileName(move.From)}\" along with the book: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // As when another program has the audio open on Windows. Half a book in each folder helps no one.
                foreach (var (from, to, _, _) in moves.Where(moved => movedHere.Remove(moved.To)))
                {
                    await files.MoveAsync(to, from, source: null, CancellationToken.None);
                    attempt.Proven.Remove(to);
                }

                throw;
            }
        }

        // A book is its audio: beside audio that is not the book's, its PDF would be filed with another book.
        var audio = await PutAsync(item.AudioDestination);
        if (audio == FileOutcome.Refused)
        {
            var message = refusals[item.AudioDestination!];
            if (comparisonMode == FileComparisonMode.Full && attempt.Proven.ContainsKey(item.AudioDestination!))
            {
                // It is the book's own, but changed. The full check is to find every change, so not only this one.
                await LookAtAsync(item.PdfDestination);
                await LookAtAsync(item.CoverDestination);
                if (item.PdfDestination is { } pdfFile && attempt.Proven.TryGetValue(pdfFile, out var found) && found.Hash == ContentStamp.Changed)
                {
                    message = $"{message} {refusals[pdfFile]}";
                }
            }

            return (PreviewAction.Failed, new SortProblem(SortProblemKind.Failed, item.Title, message));
        }

        if (OlderFormats() is { Count: > 0 } older)
        {
            attempt.OlderFormat = OlderFormatMessage(older.Select(file => Path.GetRelativePath(run.DestinationRoot, file)), Path.GetFileName(item.AudioDestination!));

            // From here on the record has both, and no later sort tells of it. So a canceled one still does the rest of the book.
            cancellationToken = CancellationToken.None;
        }

        var pdf = await PutAsync(item.PdfDestination);

        // One a person put there themselves is theirs to keep, so being refused is no problem to report.
        var cover = await TryCourtesyAsync("cover", () => PutAsync(item.CoverDestination));
        var details = await TryCourtesyAsync("details", () => PutAsync(item.DetailsDestination));

        var messages = new List<string>();
        if (pdf == FileOutcome.Refused)
        {
            messages.Add(refusals[item.PdfDestination!]);
        }

        if (leftAlone.Count > 0)
        {
            messages.Add(LeftAloneMessage(leftAlone));
        }

        if (KeptAsideMessage(attempt.KeptAside) is { } keptAside)
        {
            messages.Add(keptAside);
        }

        if (attempt.OlderFormat is not null)
        {
            messages.Add(attempt.OlderFormat);
        }

        messages.AddRange(courtesyProblems);
        var problem = messages.Count == 0 ? null : new SortProblem(SortProblemKind.Warning, item.Title, string.Join(" ", messages));

        // One bucket per book, in the order SortCounts documents: a moved file that then turned out
        // to be stale is Updated, and a book whose audio is new but whose PDF was already there is New.
        if (audio == FileOutcome.Replaced || pdf == FileOutcome.Replaced)
        {
            return (PreviewAction.Updated, problem);
        }

        if (audio == FileOutcome.Created)
        {
            return (PreviewAction.New, problem);
        }

        // A PDF, a cover or details added to a book that was there already, or brought up to date.
        if (new[] { pdf, cover, details }.Any(outcome => outcome is FileOutcome.Created or FileOutcome.Replaced))
        {
            return (PreviewAction.Updated, problem);
        }

        return (movedHere.Count > 0 ? PreviewAction.Moved : PreviewAction.UpToDate, problem);

        // Told of by the one sort that puts the new format beside it: from then on both are on record.
        List<string> OlderFormats()
        {
            var recorded = item.BookId is null ? null : run.Manifest.Get(item.BookId);
            if (recorded is null || recorded.Files.Any(IsInNewFormat))
            {
                return [];
            }

            var kept = HasMovedFrom(recorded, item) ? [] : recorded.Files.Select(name => Path.Combine(recorded.Folder, name));
            return movedHere.Keys.Union(kept, movedHere.Comparer)
                .Where(file => SourceFileLocator.IsAudioFile(file) && !IsInNewFormat(file) && files.Exists(file))
                .ToList();
        }

        bool IsInNewFormat(string file) =>
            string.Equals(Path.GetExtension(file), Path.GetExtension(item.AudioDestination), StringComparison.OrdinalIgnoreCase);

        bool IsToMove((string From, string To, Wanted? Wanted, bool IsCourtesy) move) => !files.Exists(move.To) && files.Exists(move.From);

        static Func<string, Task<ContentStamp?>>? IfTheBooks(Wanted? wanted, CancellationToken token) =>
            wanted is null ? null : file => wanted.IfUpToDateAsync(file, token);

        // Replaced only when it is on record and untouched; whatever else it is, the move and what follows deal with.
        async Task SettleAsync(string file, Wanted? wanted)
        {
            if (wanted is null || await ownership.MayMoveAsync(item.BookId, file, IfTheBooks(wanted, cancellationToken)) is not (var own, var isDownload))
            {
                return;
            }

            var current = files.Readable(file);
            if (isDownload)
            {
                settled[file] = (own, FileOutcome.UpToDate);
            }
            else if (await wanted.IfUpToDateAsync(current, cancellationToken) is { } same)
            {
                settled[file] = (same.Hash is null && own.LooksLike(same) ? own : same, FileOutcome.UpToDate);
            }
            else if (FileComparison.Stamp(current) is { } seen &&
                     await FileOwnership.IsUntouchedAsync(current, seen, own, StampOf(wanted.Source), cancellationToken) == true &&
                     await ReplaceAsync(file, seen, own, mayReplace => wanted.WriteAsync(file, mayReplace)) is { } written)
            {
                settled[file] = (written, FileOutcome.Replaced);
                attempt.Renewed[file] = written;
            }
        }

        // Asked again when the copy is made: by then the file may have been changed or replaced.
        async Task<ContentStamp?> ReplaceAsync(string file, ContentStamp seen, ContentStamp own, Func<Func<bool>, Task<ContentStamp?>> write)
        {
            var aside = FileOwnership.IsOnlyPresumed(file, own) ? files.NameToKeepAside(file) : null;
            // Null when it was not asked: a preview only says what would be done.
            bool? isAside = null;
            ContentStamp? written = null;
            try
            {
                written = await write(() =>
                {
                    isAside = false;
                    if (FileComparison.Stamp(file) != seen)
                    {
                        return false;
                    }

                    if (aside is not null)
                    {
                        files.KeepAside(file, aside);
                        isAside = true;
                    }

                    return true;
                });
            }
            finally
            {
                if (isAside == true && written is null)
                {
                    // The new one could not take its place after all. Without its own name back, the book would seem to be gone.
                    files.PutBack(aside!, file);
                }
            }

            if (written is not null && aside is not null && isAside != false)
            {
                attempt.KeptAside.Add(Path.GetRelativePath(run.DestinationRoot, aside));

                // No later sort tells of it. So a canceled one still does the rest of the book, and says so.
                cancellationToken = CancellationToken.None;
            }

            return written;
        }

        async Task<FileOutcome> PutAsync(string? destination)
        {
            return destination is not null && wanted.TryGetValue(destination, out var file)
                ? await PutInPlaceAsync(destination, file, mayReplace => file.WriteAsync(destination, mayReplace))
                : FileOutcome.UpToDate;
        }

        // Notes what the file already there is, as when it is put in place, and writes nothing.
        async Task LookAtAsync(string? destination)
        {
            if (destination is not null && wanted.TryGetValue(destination, out var file))
            {
                await PutInPlaceAsync(destination, file, _ => Task.FromResult<ContentStamp?>(null));
            }
        }

        async Task<FileOutcome> PutInPlaceAsync(string destination, Wanted wanted, Func<Func<bool>?, Task<ContentStamp?>> write)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!files.Exists(destination))
            {
                return Written(await write(null), FileOutcome.Created, RefusedMessage(destination));
            }

            // A file moved in above is provably this book's; anything else already there has to be on record as its.
            var current = files.Readable(destination);
            var isMoved = movedHere.TryGetValue(destination, out var moved);
            if (moved.Outcome is { } outcome)
            {
                return outcome;
            }

            ContentStamp? Own(ContentStamp? now) => isMoved ? moved.Stamp : ownership.Recorded(item.BookId, destination, now);
            if (await wanted.IfUpToDateAsync(current, cancellationToken) is { } same)
            {
                // What the record knows the file to have held whole says more than a quick check does.
                attempt.Proven[destination] = same.Hash is null && Own(same) is { } known && known.LooksLike(same) ? known : same;
                return FileOutcome.UpToDate;
            }

            if (FileComparison.Stamp(current) is not { } seen)
            {
                refusals[destination] = UnreadableMessage(destination, FileComparison.WhyUnreadable(current));
                return FileOutcome.Refused;
            }

            var own = Own(seen);
            bool? isUntouched = own is { } recorded
                ? await FileOwnership.IsUntouchedAsync(current, seen, recorded, StampOf(wanted.Source), cancellationToken)
                : null;
            if (isUntouched == true)
            {
                return Written(await ReplaceAsync(destination, seen, own!.Value, write), FileOutcome.Replaced, ChangedMessage(destination));
            }

            // Without a hash, and written when the record says: nothing speaks for a change, but nothing rules one out either.
            var isUnknown = isUntouched is null && own is { Hash: null, WrittenUtc: { } was } && seen.WrittenUtc is { } now && FileComparison.SameTime(was, now);

            // Remembered, also when no record of the file says so: a later sort may only check quickly, and see its own copy there.
            if (isUntouched == false || (own?.Hash is null && wanted.Source is { } source && await FileOwnership.IsChangedUnseenAsync(current, seen, source, cancellationToken)))
            {
                own = (own ?? seen) with { Hash = ContentStamp.Changed };
                attempt.Proven[destination] = own.Value;
            }

            refusals[destination] = own is null ? RefusedMessage(destination) : isUnknown ? UnknownMessage(destination) : ChangedMessage(destination);
            return FileOutcome.Refused;

            FileOutcome Written(ContentStamp? stamp, FileOutcome outcome, string refusal)
            {
                if (stamp is not { } written)
                {
                    refusals[destination] = refusal;
                    return FileOutcome.Refused;
                }

                attempt.Proven[destination] = written;
                return outcome;
            }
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

    private static string TakenMessage(string folder) =>
        $"Not sorted yet: its folder {folder} still holds files of another book, which could not be moved out of it. " +
        "Sort again once that book has been sorted.";

    private static ContentStamp? StampOf(string? source) => source is null ? null : FileComparison.Stamp(source);

    /// <param name="reason">Null when it could be read again by the time that was asked.</param>
    private static string UnreadableMessage(string file, string? reason) =>
        $"The copy at {file} could not be read, so it was left as it is: {reason ?? "it was in use."} Sort again once it can be read.";

    private static string RefusedMessage(string destination) =>
        $"A different file is already at {destination}, and it is not on record as this book's, so it was left alone. " +
        "If it is an old copy of this book, delete it and sort again.";

    private static string ChangedMessage(string destination) =>
        $"The copy at {destination} differs from the download, and may have been changed since it was put there, so it was left alone. " +
        "If you do not need it, delete it and sort again.";

    private static string UnknownMessage(string destination) =>
        $"The copy at {destination} differs from the download, and may have been changed since it was put there, so it was left alone: " +
        "what an earlier version put on record of it is too little to tell. If you have not changed it, delete it and sort again.";

    private static string OlderFormatMessage(IEnumerable<string> older, string current) =>
        $"The book's older copy in another format, {string.Join(", ", older.Select(file => $"\"{file}\""))}, stays beside the new " +
        $"\"{current}\", as a sort never deletes a book. Delete it if you do not want both.";

    private static string? KeptAsideMessage(List<string> files) => files.Count == 0
        ? null
        : $"Replaced by the new download, and kept as {string.Join(", ", files.Select(file => $"\"{file}\""))}: what an earlier version put on " +
        "record of it is too little to tell whether you had changed it. If you had not, delete it.";

    private static string LeftAloneMessage(IEnumerable<string> files) =>
        $"Left {string.Join(", ", files)} where it was: it is not on record as this book's and differs from the download. " +
        "If it is an old copy, delete it.";

    /// <summary>
    /// What the file already at the destination holds, when it still matches its source, and null when it does not.
    /// Null means "replace it", so every uncertain case has to answer that: a book the user
    /// re-downloaded must not stay stale because a check could not make up its mind.
    ///
    /// What it holds is looked at before the two are compared: a change made meanwhile then
    /// leaves a stamp the file no longer matches, and is not taken for the book's.
    /// </summary>
    private static async Task<ContentStamp?> IfUpToDateAsync(
        string sourceFile,
        string destinationFile,
        FileComparisonMode comparisonMode,
        CancellationToken cancellationToken)
    {
        if (FileComparison.Stamp(destinationFile) is not { } stamp)
        {
            return null;
        }

        if (comparisonMode == FileComparisonMode.Full)
        {
            return await FileComparison.HashIfIdenticalAsync(sourceFile, destinationFile, cancellationToken) is { } hash ? stamp with { Hash = hash } : null;
        }

        // As FileComparison.AreSameQuick, without reading the copy a second time: on a network share every read is waited for.
        return new FileInfo(sourceFile) is { Exists: true } source && source.Length == stamp.Size &&
               FileComparison.Stamp(sourceFile, storedAs: destinationFile) is { } wanted && wanted.LooksLike(stamp) ? stamp : null;
    }

    /// <summary>As <see cref="IfUpToDateAsync"/>, for a file that is to hold <paramref name="content"/>.</summary>
    private static ContentStamp? IfHolds(string file, byte[] content) =>
        FileComparison.Stamp(file) is { } stamp && FileComparison.Holds(file, content) ? stamp : null;

    /// <summary>
    /// The running totals of one sort. Workers finish books concurrently, so counting, recording
    /// the problem and reporting happen under one lock: each report is a consistent snapshot (the
    /// counts add up to the books finished), and reports arrive in the order the books finished,
    /// so a slow report can never overwrite a newer one.
    /// </summary>
    private sealed class RunTally(int totalBooks, int maxProblems, IProgress<SortProgressInfo>? progress)
    {
        private readonly object _lock = new();

        // Immutable, so every snapshot can share it instead of copying up to 500 problems per book.
        private ImmutableList<SortProblem> _problems = [];

        // Kept apart from the capped list above, which stops at the oldest few hundred: a page following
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
            if (_problems.Count < maxProblems)
            {
                _problems = _problems.Add(problem);
            }
            else if (_problems.Count > 0 && _problems.Max(Rank) is var least && least > Rank(problem))
            {
                // Hundreds of books never downloaded are usual, and done first. They must not crowd out why a book failed.
                _problems = _problems.RemoveAt(_problems.FindLastIndex(kept => Rank(kept) == least)).Add(problem);
            }

            _recentProblems = _recentProblems.Count < SortProgressInfo.RecentProblemLimit
                ? _recentProblems.Add(problem)
                : _recentProblems.RemoveAt(0).Add(problem);
        }

        /// <summary>What is wrong with the whole library comes before what is wrong with one of hundreds of books.</summary>
        private static int Rank(SortProblem problem) => problem.IsAboutLibrary ? -1 : (int)problem.Kind;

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
