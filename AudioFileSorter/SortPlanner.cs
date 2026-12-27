using System.Text;
using System.Text.RegularExpressions;
using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// Works out, up front, exactly which file is copied where, and which file already in the
/// destination is moved where.
///
/// Planning is deliberately single threaded and separate from copying. Deciding folder names
/// while dozens of workers race to create them is how a library ends up with both
/// "J.K. Rowling" and "JK Rowling", or with two books quietly overwriting each other; doing it
/// once, in order, makes the outcome of a sort deterministic and repeatable. Folders are only
/// named here, never created, so a book whose files turn out to be unreadable leaves none behind.
///
/// Every book gets a folder of its own: Audiobookshelf, Plex and friends treat a folder as one book,
/// and an audio file loose in an author or series folder makes them read that whole folder as one
/// book, hiding every series under it. Whose a folder is comes from the <see cref="LibraryManifest"/>,
/// not from names; names only decide for books it does not know: new books, and every book the first
/// time a library laid out by an older version is sorted. The passes, in order:
/// <list type="number">
/// <item>series folders are reserved, so no book is ever filed loose among a series' book folders;</item>
/// <item>
/// each book gets its folder (see <see cref="ClaimFolder"/>): first the books on record, which keep
/// their folders, or move when their author, series, number or title changed, or when what their "(2)" was
/// for is gone; then the new books, in export order, each claiming the first free "Title", "Title (2)"...;
/// </item>
/// <item>
/// files not on record that an older version left where library tools trip over them, or a sort with
/// another layout left in its folders, move to the book they belong to, and every audio or PDF file
/// still loose beside book folders is named in the problems.
/// </item>
/// </list>
///
/// How folders are named (see <see cref="FolderLayout"/>) only decides the names a book is given to choose
/// from. A library sorted with another layout is one whose books on record all have a new folder to
/// move to, and books not on record are looked for in the folders of every layout.
/// </summary>
/// <param name="options">The layout, and whether covers and details are wanted. Defaults to <see cref="SortOptions.Default"/>.</param>
public sealed class SortPlanner(SortOptions? options = null)
{
    private const int MaxDisambiguationAttempts = 100;

    /// <summary>What a book's id is when it is its audio file's name (see <see cref="PlannedCopy.BookId"/>).</summary>
    private const string FileIdPrefix = "file:";

    private const string EmptySourceMessage =
        "The book's file in the source folder is empty, as it is while OpenAudible is still downloading or " +
        "converting it. It is copied once it is complete.";

    /// <summary>The " (2)", " (3)"... that <see cref="Suffix"/> adds. " (1)" is none: "Heroes (1)" is a title.</summary>
    private static readonly Regex SuffixPattern = new(@"^(?<name>.+) \((?:[2-9]|[1-9][0-9]+)\)$", RegexOptions.CultureInvariant);

    /// <summary>"Book 1", "Book 1.5 - Title": the folder of a numbered book.</summary>
    private static readonly Regex NumberFolderPattern = new("^Book [0-9]", RegexOptions.CultureInvariant);

    /// <summary>
    /// As the file system compares paths: on Linux "It.m4b" and "IT.m4b" are two books, not one listed twice,
    /// and "Author/foo" is not the folder "Author/Foo".
    /// </summary>
    private static readonly StringComparer PathComparer = StringComparer.FromComparison(PathSanitizer.PathComparison);

    /// <summary>As <see cref="DestinationListing"/> compares folders.</summary>
    private static readonly StringComparer FolderComparer = StringComparer.OrdinalIgnoreCase;

    private readonly SortOptions _options = options ?? SortOptions.Default;
    private readonly DestinationListing _disk = new();
    private readonly Dictionary<string, string> _resolvedDirectoryNames = new(StringComparer.Ordinal);

    /// <summary>See <see cref="NewDirectoryName"/>.</summary>
    private readonly Dictionary<string, string> _newDirectoryNames = new(StringComparer.Ordinal);

    /// <summary>The folders given out in this run, to series and to books.</summary>
    private readonly HashSet<string> _claimedFolders = new(FolderComparer);

    /// <summary>The folders on record (see <see cref="LibraryManifest"/>), and whose each is.</summary>
    private Dictionary<string, string> _folderOwners = new(FolderComparer);

    /// <summary>
    /// The folders on record for books this run does not sort (gone from the export or from the
    /// source, or recorded by a file name another book now has; see <see cref="SetAsideRecordOfAnother"/>),
    /// which therefore stay where they are, in the way of anything else.
    /// </summary>
    private readonly HashSet<string> _heldFolders = new(FolderComparer);

    /// <summary>By each folder, before any "(2)", that several books would have: the only one of them that may take it from another book (see <see cref="FirstInLine"/>).</summary>
    private Dictionary<string, Book> _firstInLine = new(FolderComparer);

    /// <summary>The books on record this run sorts, by the folder they are in, but for those that <see cref="WantsFolderOfASeries"/>.</summary>
    private Dictionary<string, Book> _occupants = new(FolderComparer);

    /// <summary>See <see cref="EarlierAuthorFolders"/>.</summary>
    private ILookup<string, string>? _authorsByEarlierKey;

    private readonly List<string> _warnings = [];

    private string _root = string.Empty;
    private CancellationToken _cancellationToken;

    /// <summary>See <see cref="LibraryManifest.WasToMoveTo"/>.</summary>
    private Func<string, bool> _wasToMoveTo = _ => false;

    /// <summary>See <see cref="LibraryManifest.WasOnRecord"/>.</summary>
    private Func<string, bool> _wasOnRecord = _ => false;

    /// <summary>What the last <see cref="Plan"/> found wrong with the destination as a whole rather than with one book.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>The files the last <see cref="Plan"/> found to copy from, none of which is the sort's to move.</summary>
    internal SourceFiles Sources { get; private set; } = SourceFiles.None;

    /// <summary>Builds the copy plan for every book in <paramref name="books"/>.</summary>
    /// <param name="manifest">What earlier sorts recorded about this destination (see <see cref="LibraryManifest.Load"/>). Only
    /// which id a book is on record by may change (see <see cref="SetAsideRecordOfAnother"/>, <see cref="TakeBackRecord"/>
    /// and <see cref="TakeOverRecord"/>), and files a sort did not get to record be put back (see
    /// <see cref="PutUpdatedFilesBackOnRecord"/>).</param>
    /// <param name="cancellationToken">
    /// Checked once per book in every pass: planning a large library on a slow network drive can
    /// take minutes, and Cancel has to work during that time too.
    /// </param>
    public List<PlannedCopy> Plan(
        IReadOnlyList<OpenAudible> books,
        string sourceRoot,
        string destinationRoot,
        LibraryManifest manifest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(books);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRoot);
        ArgumentNullException.ThrowIfNull(manifest);

        _root = Path.GetFullPath(destinationRoot);
        _cancellationToken = cancellationToken;
        _wasToMoveTo = manifest.WasToMoveTo;
        _wasOnRecord = manifest.WasOnRecord;
        _folderOwners = manifest.Books
            .DistinctBy(pair => pair.Value.Folder, FolderComparer)
            .ToDictionary(pair => pair.Value.Folder, pair => pair.Key, FolderComparer);
        var rows = ResolveBooks(books, sourceRoot, manifest, cancellationToken);
        var unique = rows.Where(book => !book.IsRepeat).ToList();
        var inSource = unique.Where(book => book.AudioSource is not null).ToList();
        foreach (var book in inSource.Where(book => book.Lost.Count > 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FindMovedRecord(book, manifest);
        }

        // Reserved first, so a standalone book titled like a series ("Bobiverse") gets a
        // "Bobiverse (2)" folder of its own instead of lying loose in the series, wherever it is listed.
        _claimedFolders.UnionWith(unique.Where(book => book.SeriesFolder is not null).Select(book => book.SeriesFolder!));

        // The books on record first, whatever the export's order: their files are provably theirs, so
        // a new book listed before one that moved must not take the folder it moves to.
        // Those that would like the folder of a series that is going away come last: only then is it known
        // that every book in it has a folder elsewhere.
        var claims = inSource.OrderBy(book => book.Record is null).ToList();
        var waiting = claims.Where(WantsFolderOfASeries).ToList();
        _firstInLine = unique.GroupBy(PlainFolder, FolderComparer).Where(group => group.Count() > 1).ToDictionary(group => group.Key, FirstInLine, FolderComparer);
        _occupants = claims.Except(waiting)
            .Where(book => book.Record is not null)
            .DistinctBy(book => book.Record!.Folder, FolderComparer)
            .ToDictionary(book => book.Record!.Folder, FolderComparer);
        foreach (var book in claims.Except(waiting))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClaimFolder(book);
        }

        foreach (var book in waiting)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Not one that a sort was moving to a "(2)" when it was killed: what is there already would stay behind.
            if (FolderBeingMovedTo(book) is not null || !ClaimFolderBeingEmptied(book, inSource))
            {
                ClaimFolder(book);
            }
        }

        foreach (var book in inSource.Where(book => book.Folder is not null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecordFilesMovedAhead(book, manifest);
            PlanFiles(book);
        }

        // Only now is every destination known, so an old file is never taken from where another
        // book is about to be written.
        var offered = AdoptOldFiles(unique, manifest, cancellationToken);
        offered.UnionWith(WarnAboutPassedOverFolders(inSource, manifest));
        offered.UnionWith(WarnAboutFilesLeftWithOthers(unique, manifest, cancellationToken));
        WarnAboutLooseFiles(unique, manifest, offered);

        return rows.Select(ToPlannedCopy).ToList();
    }

    /// <summary>One row of the export as the planner sees it, filled in pass by pass.</summary>
    private sealed class Book(OpenAudible row, BookSortPlan naming, string title)
    {
        public OpenAudible Row { get; } = row;
        public BookSortPlan Naming { get; set; } = naming;
        public string Title { get; } = title;

        /// <summary>Every name a layout may give the book: its folder and files may still have another one's (see <see cref="NameByFullTitles"/>).</summary>
        public List<string> Stems { get; } = [naming.FileStem];

        /// <summary>What earlier versions named the book by, where the export has "&amp;amp;" for "&amp;" (see <see cref="OpenAudible.AsWritten"/>).</summary>
        public BookSortPlan? NamingAsWritten { get; set; }

        public string? Id { get; set; }

        /// <summary>
        /// Every id the book is listed under: each of its rows' ASIN, Key, ProductID and audio file name
        /// (see <see cref="BookIdsFor"/>), the rows repeating it included.
        /// </summary>
        public List<string> Ids { get; init; } = [];

        public string? AudioSource { get; init; }

        /// <summary>The row this one repeats, or null when it is the book itself (see <see cref="MarkRepeats"/>).</summary>
        public Book? RepeatOf { get; set; }

        public bool IsRepeat => RepeatOf is not null;
        public string? PdfSource { get; set; }

        public string AuthorFolder { get; set; } = string.Empty;

        /// <summary>Null when the book is in no series, or the layout has no series folders.</summary>
        public string? SeriesFolder { get; set; }

        /// <summary>The series folder, or else the author folder; <see cref="BaseName"/> is the book's folder in it before any "(2)".</summary>
        public string Parent => SeriesFolder ?? AuthorFolder;

        public string BaseName { get; set; } = string.Empty;

        /// <summary>Where the manifest says the book is; null when it does not know the book.</summary>
        public ManifestEntry? Record { get; set; }

        /// <summary>What the files held that were on record for the book and are no longer where it says (see <see cref="LibraryManifest.LostFiles"/>).</summary>
        public List<KeyValuePair<string, ContentStamp>> Lost { get; } = [];

        /// <summary>The files on record as left behind by the book in the folders it moved out of.</summary>
        public HashSet<string> LeftFiles { get; } = new(PathComparer);

        /// <summary>
        /// Whether the folder on record is the book's by its audio or PDF. Only its cover or details may be
        /// left there: the person deleted or changed the rest, or a sort was cut short while moving it.
        /// They are still the book's to move, but a folder with only those is nowhere the book has to stay.
        /// </summary>
        public bool IsOnRecord => Record is { } record && !record.Files.All(PlannedCopy.IsCourtesyFile);

        /// <summary>Whether the audio is on record. If not, it may still be somewhere in the destination.</summary>
        public bool HasRecordedAudio => Record is { } record && record.Files.Any(SourceFileLocator.IsAudioFile);

        /// <summary>As <see cref="HasRecordedAudio"/>, in the format it is downloaded in now.</summary>
        public bool HasRecordedDownload => Record is { } record && record.Files.Any(name =>
            string.Equals(Path.GetExtension(name), Path.GetExtension(AudioSource), StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether <see cref="ClaimFolder"/> has begun with the book. It has no <see cref="Folder"/> until that is done.</summary>
        public bool HasClaimed { get; set; }
        public string? Folder { get; set; }

        /// <summary>The book on record in <see cref="Folder"/>, which this run moves out of it before this one (see <see cref="VacatedFolder"/>).</summary>
        public Book? Predecessor { get; set; }

        /// <summary>See <see cref="PlannedCopy.Turn"/>.</summary>
        public int Turn { get; set; }

        /// <summary>The folders of the book's name that were free but not fit for it, for something in them.</summary>
        public List<string> PassedOver { get; } = [];

        /// <summary>See <see cref="PlannedCopy.WaitsForFolder"/>.</summary>
        public bool WaitsForFolder { get; set; }

        /// <summary>Set the first time <see cref="OldFileFolders"/> is asked for them: every loose file asks for every book's.</summary>
        public List<string>? OldFolders { get; set; }
        public string? AudioDestination { get; set; }
        public string? AudioMoveFrom { get; set; }
        public string? PdfDestination { get; set; }
        public string? PdfMoveFrom { get; set; }
        public string? CoverSource { get; set; }
        public string? CoverDestination { get; set; }
        public string? CoverMoveFrom { get; set; }
        public byte[]? Details { get; set; }
        public string? DetailsDestination { get; set; }
        public string? DetailsMoveFrom { get; set; }
        public List<(string From, string To)> OtherMoves { get; } = [];
        public List<string> Warnings { get; } = [];
    }

    /// <summary>Whether <paramref name="file"/> is the audio on record under an id of the row's own, or null when there is none on record.</summary>
    private static bool? IsOnRecord(OpenAudible row, string file, LibraryManifest manifest)
    {
        var entries = BookIdsFor(row, null, string.Empty).Select(manifest.Get).OfType<ManifestEntry>().Where(entry => entry.Files.Any(SourceFileLocator.IsAudioFile)).ToList();
        return entries.Count == 0 || FileComparison.Stamp(file) is not { } stamp ? null : entries.Any(entry => HoldsAudio(entry, stamp));
    }

    private static bool HoldsAudio(ManifestEntry entry, ContentStamp audio) =>
        entry.Files.Where(SourceFileLocator.IsAudioFile).Any(name => entry.Stamps.TryGetValue(name, out var held) && held.LooksLike(audio));

    /// <summary>Works out every row's identity, files and wanted folder, and which rows repeat a book listed before.</summary>
    private List<Book> ResolveBooks(IReadOnlyList<OpenAudible> rows, string sourceRoot, LibraryManifest manifest, CancellationToken cancellationToken)
    {
        var books = new List<Book>(rows.Count);
        var audioSources = SourceFileLocator.FindAudioFiles(rows, sourceRoot, isOnRecord: (index, file) => IsOnRecord(rows[index], file, manifest), cancellationToken: cancellationToken);
        foreach (var (row, audioSource) in rows.Zip(audioSources))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var naming = BookNaming.BuildPlan(row);
            var ids = BookIdsFor(row, audioSource, sourceRoot);
            var book = new Book(row, naming, BuildTitle(row, naming)) { Id = ids.FirstOrDefault(), Ids = ids, AudioSource = audioSource };
            if (row.AsWritten is { } written)
            {
                book.NamingAsWritten = BookNaming.BuildPlan(written);
                book.Stems.Add(book.NamingAsWritten.FileStem);
            }

            books.Add(book);
        }

        MarkRepeats(books, manifest);
        NameByFullTitles(books.Where(book => !book.IsRepeat).ToList());
        Sources = new SourceFiles(sourceRoot, books.Select(book => book.AudioSource).OfType<string>());
        var covers = new CoverLocator(sourceRoot);
        foreach (var book in books.Where(book => !book.IsRepeat && book.AudioSource is not null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            book.PdfSource = SourceFileLocator.FindPdfFile(book.Row, sourceRoot, book.AudioSource);
            book.CoverSource = _options.CopyCovers ? covers.Find(book.Row, book.AudioSource) : null;
            PutUpdatedFilesBackOnRecord(book, manifest);
            book.Lost.AddRange(book.Ids.Distinct().SelectMany(id => manifest.LostFiles(id)));
        }

        manifest.ForgetChangedFiles();

        var recordsTaken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var book in books.Where(book => !book.IsRepeat))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Under whichever of its ids it was recorded: which row of a book listed twice comes first,
            // and which ids a row has (an ASIN filled in since), can change from one export to the next.
            var recordedId = book.Ids.FirstOrDefault(id => manifest.Get(id) is { } entry && !recordsTaken.Contains(id) && MayBeRecordedAs(book, id, entry));
            if (recordedId is not null)
            {
                // Under its own id from now on, no longer the file name it was known by before it had one, or without its folder: that finds it only until its
                // next download. Not while more is on record under the name, as of a folder it left something in.
                if (recordedId.StartsWith(FileIdPrefix, StringComparison.Ordinal) && recordedId != book.Ids[0] &&
                    manifest.Get(book.Ids[0]) is null && !manifest.LeftBehindBy(recordedId).Any())
                {
                    manifest.Rename(recordedId, book.Ids[0]);
                    recordedId = book.Ids[0];
                    _folderOwners[manifest.Get(recordedId)!.Folder] = recordedId;
                }

                recordsTaken.Add(recordedId);
                book.Id = recordedId;
                book.Record = WithoutSources(manifest.Get(recordedId)!);
            }
        }

        // Its audio may be on record apart from the rest of it: one sort was cut off while it moved the book, and so was the next (see
        // RecordFilesMovedAhead). Where the audio is, is where the book is, and the rest is what it left behind.
        foreach (var book in books.Where(book => !book.IsRepeat && book.AudioSource is not null && book is { Record: not null, HasRecordedAudio: false }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            TakeBackRecord(book, [book.Id!], manifest);
        }

        var idsInExport = books.SelectMany(book => book.Ids).ToHashSet(StringComparer.Ordinal);
        var idsGone = manifest.Books
            .Where(record => !idsInExport.Contains(record.Key))
            .SelectMany(record => record.Value.Stamps.Values.Select(stamp => (Held: (stamp.Size, stamp.Sample), Id: record.Key)))
            .ToLookup(record => record.Held, record => record.Id);
        foreach (var book in books.Where(book => !book.IsRepeat && book.AudioSource is not null && book.Record is null))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (TakeBackRecord(book, book.Ids.Where(id => !recordsTaken.Contains(id)), manifest) is { } id)
            {
                recordsTaken.Add(id);
            }
            else if (!recordsTaken.Contains(book.Id!))
            {
                if (TakeOverRecord(book, idsGone, manifest))
                {
                    recordsTaken.Add(book.Id!);
                }
                else
                {
                    SetAsideRecordOfAnother(book, manifest);
                }
            }
        }

        foreach (var book in books.Where(book => !book.IsRepeat && book.Record is not null))
        {
            book.LeftFiles.UnionWith(manifest.LeftBehindBy(book.Id!)
                .Where(left => MayBeRecordedAs(book, book.Id!, left.Value))
                .SelectMany(left => left.Value.Files.Select(name => Path.Combine(left.Value.Folder, name))));
        }

        // Before any folder is named: a series must not be filed in the folder of a book that stays.
        var sortedIds = books.Where(book => !book.IsRepeat && book.AudioSource is not null && book.Record is not null).Select(book => book.Id!).ToHashSet(StringComparer.Ordinal);
        _heldFolders.UnionWith(_folderOwners.Where(pair => !sortedIds.Contains(pair.Value)).Select(pair => pair.Key));

        foreach (var book in books.Where(book => !book.IsRepeat))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (book.AudioSource is null && SourceFileLocator.HasEmptyAudioFile(book.Row, sourceRoot))
            {
                book.Warnings.Add(EmptySourceMessage);
            }

            NameFolders(book);
        }

        return books;
    }

    /// <summary>
    /// A sort brings the files of a book up to date before it moves them, and only saves its record at the end. If it was
    /// killed, they are not what went on record, but the book's new download, and without this the book would be a new one.
    /// Read whole, once the quick check says so: it may as well be a copy that a person changed and put there.
    /// </summary>
    private void PutUpdatedFilesBackOnRecord(Book book, LibraryManifest manifest)
    {
        foreach (var id in book.Ids.Where(id => manifest.ChangedFiles(id).Count > 0))
        {
            var folder = Path.GetDirectoryName(manifest.ChangedFiles(id)[0])!;
            var updated = manifest.ChangedFiles(id).Where(file => !Sources.Contains(file) && IsUpToDate(book, file, FileComparison.AreSameQuick) && IsUpToDate(book, file, AreIdentical)).ToList();
            if (updated.Count > 0 && _folderOwners.GetValueOrDefault(folder, id) == id && manifest.PutBack(id, updated, book.Title))
            {
                _folderOwners[folder] = id;
            }
        }
    }

    /// <summary>
    /// Puts a book on record where a sort that was killed before it saved its record moved it. The audio would be found there by the
    /// download, but not what this run has no download for: an older format, a cover or details since turned off.
    /// </summary>
    private void FindMovedRecord(Book book, LibraryManifest manifest)
    {
        // The rest of what an earlier killed sort had moved ahead (see RecordFilesMovedAhead), or what is where it was on record.
        if (book.Record is { } record)
        {
            var rest = LostFilesIn(book, record.Folder).Where(file => !record.Files.Contains(file.Key, PathComparer)).ToDictionary();
            if (rest.Count > 0 && Record(manifest, book.Id!, book, record.Folder, record.Stamps.Concat(rest).ToDictionary(StringComparer.Ordinal)))
            {
                book.Record = WithoutSources(manifest.Get(book.Id!)!);
            }

            return;
        }

        var folder = FreeFolders(book).Concat(FormerFolders(book))
            .Where(folder => _disk.Files(folder).Length > 0 && !_folderOwners.ContainsKey(folder) && !HoldsBookFolders(folder) && !Sources.Cover(folder))
            .FirstOrDefault(folder => LostFilesIn(book, folder).Any(file => SourceFileLocator.IsAudioFile(file.Key)) || HoldsCopyOf(book, folder));
        if (folder is not null && LostFilesIn(book, folder) is { Count: > 0 } found && Record(manifest, book.Id!, book, folder, found))
        {
            book.Record = manifest.Get(book.Id!);
        }
    }

    /// <summary>
    /// The same for a book the sort was killed in the middle of: what it had moved ahead of the rest goes on record apart from the
    /// book until that is in the folder too (see <see cref="LibraryManifest.IdOfLeftBehind"/>).
    /// </summary>
    private void RecordFilesMovedAhead(Book book, LibraryManifest manifest)
    {
        if (book.Lost.Count == 0 || book.Record is not { } record || PathComparer.Equals(record.Folder, book.Folder))
        {
            return;
        }

        var id = manifest.IdOfLeftBehind(book.Id!, book.Folder!);
        if (_folderOwners.GetValueOrDefault(book.Folder!, id) == id && LostFilesIn(book, book.Folder!) is { Count: > 0 } found)
        {
            foreach (var (name, stamp) in manifest.Get(id)?.Stamps ?? found)
            {
                found[name] = stamp;
            }

            Record(manifest, id, book, book.Folder!, found);
        }
    }

    private bool Record(LibraryManifest manifest, string id, Book book, string folder, Dictionary<string, ContentStamp> files)
    {
        if (!manifest.Set(id, new ManifestEntry(folder, [.. files.Keys], book.Title) { Stamps = files }))
        {
            return false;
        }

        _folderOwners[folder] = id;
        return true;
    }

    /// <summary>The files in <paramref name="folder"/> that hold what one of the book's lost files of the kind did, by name.</summary>
    private Dictionary<string, ContentStamp> LostFilesIn(Book book, string folder)
    {
        var found = new Dictionary<string, ContentStamp>(StringComparer.Ordinal);
        foreach (var name in _disk.Files(folder).Where(name => !Sources.Contains(Path.Combine(folder, name))))
        {
            if (LostStamp(book, Path.Combine(folder, name)) is { } stamp)
            {
                found[name] = stamp;
            }
        }

        return found;
    }

    /// <summary>What the book's lost file of the kind held that <paramref name="file"/> now holds, to the quick check or in whole; null when it is none. Nor when
    /// the record, one of an earlier version, has too little of it to show later that a person changed it, nor where no sort was to move it: found off the record, it is left alone.</summary>
    private ContentStamp? LostStamp(Book book, string file, bool inWhole = false)
    {
        if (!_wasToMoveTo(file))
        {
            return null;
        }

        var ofKind = book.Lost.Where(lost => string.Equals(Path.GetExtension(lost.Key), Path.GetExtension(file), StringComparison.OrdinalIgnoreCase)).ToList();
        return ofKind.Count > 0 && FileComparison.Stamp(file) is { } now && ofKind.FirstOrDefault(lost => lost.Value.LooksLike(now)) is { Key: not null, Value: var held } &&
               (held.Hash is not null || FileComparison.IsSampledWhole(file, held.Size)) &&
               (!inWhole || held.Hash is null || FileComparison.HashAsync(file, _cancellationToken).GetAwaiter().GetResult() == held.Hash)
            ? held
            : null;
    }

    /// <summary>Whether <paramref name="file"/> holds what the book's file of its kind is to hold now, by <paramref name="areSame"/> for all but its details.</summary>
    private static bool IsUpToDate(Book book, string file, Func<string, string, bool> areSame)
    {
        var source = SourceFileLocator.IsAudioFile(file) ? book.AudioSource
            : string.Equals(Path.GetExtension(file), ".pdf", StringComparison.OrdinalIgnoreCase) ? book.PdfSource
            : book.CoverSource;
        return string.Equals(Path.GetExtension(file), DetailsFile.Extension, StringComparison.OrdinalIgnoreCase)
            ? FileComparison.Holds(file, DetailsFile.Build(book.Row))
            : source is not null && areSame(source, file);
    }

    /// <summary>
    /// The entry less any file that is a book's download itself, as when the source folder is a book's folder in the
    /// destination: whatever the record says, that is not the sort's to move. Null when nothing else is left.
    /// </summary>
    private ManifestEntry? WithoutSources(ManifestEntry entry)
    {
        var files = entry.Files.Where(name => !Sources.Contains(Path.Combine(entry.Folder, name))).ToList();
        return files.Count == entry.Files.Count ? entry : files.Count == 0 ? null : entry with { Files = files };
    }

    /// <summary>
    /// Names the books by their full titles where the short ones do not tell them apart: "Star Wars: Thrawn" and "Star
    /// Wars: Treason" both have the short title "Star Wars", and would be "Star Wars" and "Star Wars (2)" in one folder.
    /// Not in a layout whose folder has the book's number, which tells them apart already. Told from the export
    /// alone, books missing from the source included, so that no name changes with what is on a disk.
    /// </summary>
    private void NameByFullTitles(List<Book> books)
    {
        foreach (var layout in Enum.GetValues<FolderLayout>())
        {
            var namesakes = books
                .Where(book => layout is FolderLayout.SeriesTitle or FolderLayout.AuthorTitle || book.Naming.SeriesSequence is null)
                .GroupBy(book => (
                    PathSanitizer.NormalizeComparisonKey(book.Naming.Author),
                    layout == FolderLayout.AuthorTitle ? null : PathSanitizer.NormalizeSeriesKey(book.Naming.SeriesName),
                    NameKey(BookNaming.ResolveFileStem(book.Row))))
                .Select(group => group.Select(book => (Book: book, FullTitle: PathSanitizer.SanitizeSegment(book.Row.Title))).ToList())
                .Where(group => group.Select(book => book.FullTitle).OfType<string>().Select(NameKey).Distinct().Count() > 1);
            foreach (var (book, fullTitle) in namesakes.SelectMany(group => group).Where(book => book.FullTitle is not null))
            {
                if (!book.Stems.Contains(fullTitle!))
                {
                    book.Stems.Add(fullTitle!);
                }

                if (PathSanitizer.SanitizeSegment(book.Row.AsWritten?.Title) is { } asWritten && !book.Stems.Contains(asWritten))
                {
                    book.Stems.Add(asWritten);
                }

                if (layout == _options.Layout)
                {
                    book.Naming = book.Naming with { FileStem = fullTitle! };
                }
            }
        }
    }

    /// <summary>
    /// Whether the record under <paramref name="id"/>, one of the book's ids, may be the book's. An ASIN, Key
    /// or ProductID is the book's own. A file name is not: another book can be downloaded under the one
    /// a book that has left the export was recorded under. A record found by it is only the book's when it is of the
    /// same title and author, and the book is known by nothing else, or when it holds the book's own audio, as it
    /// does for a book whose ASIN was filled in or whose title was corrected since. Otherwise the book is a new
    /// one, and the folder, maybe the other book's only copy, stays that book's.
    /// </summary>
    private bool MayBeRecordedAs(Book book, string id, ManifestEntry entry)
    {
        return !id.StartsWith(FileIdPrefix, StringComparison.Ordinal) ||
               (NameKey(entry.Title) == NameKey(book.Title) && (id == book.Ids[0] || IsAsVersion400KnewIt())) ||
               HoldsAudioOf(book, entry);

        // By the file name without its folder, which another book may have too: so then the author has to be the same as well.
        bool IsAsVersion400KnewIt() =>
            book.Ids[0].StartsWith(FileIdPrefix, StringComparison.Ordinal) &&
            NameKey(Path.GetRelativePath(_root, entry.Folder).Split(Path.DirectorySeparatorChar)[0]) == NameKey(book.Naming.Author);
    }

    /// <summary>
    /// Whether the entry has the book's download on record. Not looked up in the file, which was, when the record was read: one that
    /// cannot be read right now is still the book's, and it must not be copied a second time beside it.
    /// </summary>
    private static bool HoldsAudioOf(Book book, ManifestEntry entry) =>
        book.AudioSource is not null && FileComparison.Stamp(book.AudioSource) is { } download && HoldsAudio(entry, download);

    /// <summary>
    /// Keeps the record of a book whose file name <paramref name="book"/> has now apart from it (see <see cref="MayBeRecordedAs"/>).
    /// Under one id, the folder would be this book's to use, and what is in it would be its old copy. It may
    /// be: when a new download came with a new title. So the person is told.
    /// </summary>
    private void SetAsideRecordOfAnother(Book book, LibraryManifest manifest)
    {
        if (manifest.Get(book.Id!) is not { } entry)
        {
            return;
        }

        _folderOwners[entry.Folder] = manifest.SetAside(book.Id!);
        var folder = Path.GetRelativePath(_root, entry.Folder);
        var files = entry.Files.Where(name => !PlannedCopy.IsCourtesyFile(name)).Select(name => $"\"{Path.Combine(folder, name)}\"").ToList();
        if (files.Count > 0)
        {
            book.Warnings.Add(
                $"Left {string.Join(", ", files)} where it is: it came from a file of the same name, but as \"{entry.Title}\", " +
                "so it is taken for another book. If it is an old copy of this one, delete it.");
        }
    }

    /// <summary>
    /// Gives a book back the record that was set aside when another book had its file name (see <see cref="SetAsideRecordOfAnother"/>), or
    /// of a copy it left behind when it moved, when it is on record as nothing else: its folder is no other book's, and
    /// the book would be copied again beside it. Or when only a cover or details are, and that has its audio. The one with its own audio, if there are more. The other
    /// book's record is set aside in turn, and nothing has to be said of it: which is which is known now.
    /// </summary>
    /// <returns>The id it is on record by, or null when there is no such record.</returns>
    private string? TakeBackRecord(Book book, IEnumerable<string> ids, LibraryManifest manifest)
    {
        var found = ids
            .SelectMany(id => manifest.LeftBehindBy(id).Select(record => (Id: id, LeftBehindId: record.Key, Entry: record.Value)))
            .Where(record => book.Record is null ? MayBeRecordedAs(book, record.Id, record.Entry) : HoldsAudioOf(book, record.Entry))
            .OrderByDescending(record => HoldsAudioOf(book, record.Entry))
            .ThenBy(record => record.LeftBehindId, StringComparer.Ordinal)
            .FirstOrDefault();
        if (found.Id is null)
        {
            return null;
        }

        if (manifest.Get(found.Id) is { } another)
        {
            _folderOwners[another.Folder] = manifest.SetAside(found.Id);
        }

        manifest.Rename(found.LeftBehindId, found.Id);
        _folderOwners[found.Entry.Folder] = found.Id;
        book.Id = found.Id;
        book.Record = WithoutSources(found.Entry);
        return found.Id;
    }

    /// <summary>
    /// Gives a book the record of one whose id has left the export, when that holds the very audio of this one: it is the same
    /// book under another ASIN, or one listed twice of which the other listing has gone. Without it, it would be
    /// copied a second time beside itself. A record set aside from an id (see <see cref="SetAsideRecordOfAnother"/>) counts too.
    /// Never by the title or the file name, which another book can have.
    /// </summary>
    /// <param name="idsGone">Those ids, by the size and sample of each file on record for them.</param>
    private bool TakeOverRecord(Book book, ILookup<(long Size, string Sample), string> idsGone, LibraryManifest manifest)
    {
        if (idsGone.Count == 0 || FileComparison.Stamp(book.AudioSource!) is not { } download ||
            idsGone[(download.Size, download.Sample)].FirstOrDefault(id => manifest.Get(id) is { } entry && HoldsAudioOf(book, entry)) is not { } id)
        {
            return false;
        }

        if (manifest.Get(book.Id!) is { } another)
        {
            _folderOwners[another.Folder] = manifest.SetAside(book.Id!);
        }

        var entry = manifest.Get(id)!;
        manifest.Rename(id, book.Id!);
        _folderOwners[entry.Folder] = book.Id!;
        book.Record = WithoutSources(entry);
        return true;
    }

    /// <summary>
    /// A book listed again (in two accounts or regions, say) is the same book whatever title the
    /// other listing gives it: planning it again would give it a second folder and a second copy.
    /// Of the rows listing one book, the first with its audio in the source is the book, and one
    /// without only when no row has it, so a book is never reported both sorted and missing. Only a
    /// row with neither an id nor a file is a book of its own whatever else is listed.
    ///
    /// Listed with a file each, the one of which the library has a copy is the book, or each new order of the export would replace the one
    /// by the other. An export that gives two books one ASIN looks the same but for the titles, so then the person is told.
    /// </summary>
    private static void MarkRepeats(List<Book> books, LibraryManifest manifest)
    {
        var byId = new Dictionary<string, Book>(StringComparer.Ordinal);
        var bySource = new Dictionary<string, Book>(PathComparer);

        // The rows with the file first, so a row without it repeats one with it wherever it is listed.
        var withFile = books.Where(book => book.AudioSource is not null).ToList();
        var listedTwice = withFile
            .GroupBy(book => book.Id!, StringComparer.Ordinal)
            .Where(rows => rows.Select(book => book.AudioSource!).Distinct(PathComparer).Count() > 1)
            .SelectMany(rows => rows)
            .ToHashSet();
        withFile = withFile
            .OrderByDescending(book => listedTwice.Contains(book) && manifest.Get(book.Id!) is { } entry && HoldsAudioOf(book, entry))
            .ThenByDescending(book => listedTwice.Contains(book) && manifest.Get(book.Id!) is { } entry && NameKey(entry.Title) == NameKey(book.Title))
            .ToList();
        foreach (var book in withFile.Concat(books.Where(book => book.AudioSource is null && book.Id is not null)))
        {
            var first = (book.AudioSource is null ? null : bySource.GetValueOrDefault(book.AudioSource)) ?? byId.GetValueOrDefault(book.Id!) ?? book;
            if (book.AudioSource is not null)
            {
                bySource.TryAdd(book.AudioSource, first);
            }

            byId.TryAdd(book.Id!, first);
            if (first != book)
            {
                book.RepeatOf = first;
                if (book.AudioSource is { } file && first.AudioSource is { } sorted && !PathComparer.Equals(file, sorted) && NameKey(book.Title) != NameKey(first.Title))
                {
                    first.Warnings.Add(
                        $"The export lists \"{book.Title}\" under the same ASIN or key, so the two are taken for one book, and {Path.GetFileName(file)} is not " +
                        "copied. If they are two books, correct that in OpenAudible and export again.");
                }

                first.Ids.AddRange(book.Ids);
            }
        }
    }

    /// <summary>
    /// Every id of a row, the one it is known by (see <see cref="PlannedCopy.BookId"/>) first. The file
    /// name keeps its case: on a case-sensitive disk "It.m4b" and "IT.m4b" are two books, and an export
    /// spells a file the same on every platform. In a subfolder of the source, the folder is part of it, as each may have an "audio.m4b".
    /// Version 4.0.0 only had the name.
    /// </summary>
    private static List<string> BookIdsFor(OpenAudible row, string? audioSource, string sourceRoot)
    {
        var ids = new[] { row.ASIN, row.Key, row.ProductID }
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!.Trim().ToLowerInvariant())
            .ToList();
        if (audioSource is not null)
        {
            var place = Path.GetRelativePath(sourceRoot, audioSource).Replace('\\', '/');
            if (place.Contains('/') && !place.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(place))
            {
                ids.Add(FileIdPrefix + place);
            }

            ids.Add(FileIdPrefix + Path.GetFileName(audioSource));
        }

        return ids;
    }

    /// <summary>
    /// Gives a book one of "Name", "Name (2)"... that no book has in this run and the manifest records
    /// for no other book, so a folder on record is never another book's while its files are there.
    /// <list type="number">
    /// <item>
    /// Pass B: the folder the manifest records for the book, while it still belongs there (same author
    /// or series, same title or number, no series now in it). Kept even when it is a "(2)", so
    /// same-titled books never swap folders, unless there is no such book any more (see
    /// <see cref="VacatedFolder"/>). Otherwise the book moves, with its recorded files.
    /// </item>
    /// <item>
    /// Pass C: the folder holding a copy of this book, found by its audio: which "(n)" a book was given
    /// depended on an export order that may have changed since, and on books that may have left it.
    /// Otherwise the first that <see cref="MayTake"/> allows.
    /// </item>
    /// </list>
    /// </summary>
    private void ClaimFolder(Book book)
    {
        // One that another book wanted the folder of has had its turn already.
        if (book.HasClaimed)
        {
            return;
        }

        book.HasClaimed = true;
        if ((FolderBeingMovedTo(book) ?? VacatedFolder(book)) is { } better)
        {
            _claimedFolders.Add(better);
            book.Folder = better;
            return;
        }

        var free = FreeFolders(book).ToList();

        // Other books' recorded folders are not free, so a recorded one left is this book's own.
        var folder = free.FirstOrDefault(folder => KeepsFolder(book, folder))
                     ?? free.FirstOrDefault(folder => _disk.HasFolder(book.Parent, Path.GetFileName(folder)) && HoldsCopyOf(book, folder))
                     ?? free.FirstOrDefault(folder => MayTake(book, folder));
        if (folder is null)
        {
            book.Warnings.Add($"Could not find a free folder name for \"{book.Naming.FileStem}\"");
            return;
        }

        book.PassedOver.AddRange(free.TakeWhile(candidate => candidate != folder));
        _claimedFolders.Add(folder);
        book.Folder = folder;
    }

    /// <summary>
    /// The folder a sort was moving the book to when it was killed, a "(2)" or not. In any other, what it moved there would stay behind,
    /// a second time when that is on another disk. Or one it has moved out of before and left a file in, of which it needs no other copy.
    /// </summary>
    private string? FolderBeingMovedTo(Book book)
    {
        return book.Record is not { } record || KeepsItsFolder(book)
            ? null
            : FreeFolders(book, orLeftBehind: true).FirstOrDefault(folder =>
                !FolderComparer.Equals(folder, record.Folder) && _disk.HasFolder(book.Parent, Path.GetFileName(folder)) &&
                _disk.Files(folder).Length > 0 && IsFreeFor(book, folder));
    }

    /// <summary>
    /// The folder the book would have but for its "(2)", when it can have that now, though it is not free or the book has one
    /// it could keep:
    /// <list type="bullet">
    /// <item>It is on record for another book, which this run moves elsewhere first. A series that is numbered anew would
    /// otherwise end up in "Book 2 (2)", "Book 3 (2)"... for good. Of books that swap numbers, one has to step aside.</item>
    /// <item>Nothing is there any more, and the book has a "(2)" for no reason. It gives that up only when
    /// everything there is its own: it is not worth parting a book from what a person put beside it.</item>
    /// </list>
    /// Of several books that would have it, only the <see cref="FirstInLine"/>, and when none of them has it.
    /// </summary>
    private string? VacatedFolder(Book book)
    {
        var plain = PlainFolder(book);
        if (FolderComparer.Equals(plain, book.Record?.Folder) || _claimedFolders.Contains(plain) ||
            _firstInLine.GetValueOrDefault(plain, book) != book || IsOfTheSource(book, plain))
        {
            return null;
        }

        var keepsFolder = KeepsItsFolder(book);
        if (keepsFolder && !HoldsOnlyItsOwn(book))
        {
            return null;
        }

        if (!_folderOwners.ContainsKey(plain))
        {
            return keepsFolder && IsFreeFor(book, plain) ? plain : null;
        }

        if (!_occupants.TryGetValue(plain, out var occupant) || !HoldsOnlyItsOwn(occupant))
        {
            return null;
        }

        // Where it goes has to be known first. When that is up to this book, the two are to swap, and it has no folder yet.
        ClaimFolder(occupant);
        if (occupant.Folder is not { } target || FolderComparer.Equals(target, plain) || (occupant.Predecessor is null && !IsFreeFor(occupant, target)))
        {
            return null;
        }

        book.Predecessor = occupant;
        book.Turn = occupant.Turn + 1;
        return plain;
    }

    /// <summary>
    /// Which of the books that would all have one folder may take it when none of them has it, so that there is not a "Book 3 (2)" and a "Book 3 (3)"
    /// without a "Book 3": one that is to get another folder anyway, now or once it is downloaded, or else the one with the lowest number.
    /// </summary>
    private Book FirstInLine(IEnumerable<Book> books)
    {
        return books
            .OrderBy(book => (book.AudioSource, book.Record) switch
            {
                (null, null) => 1,
                (null, _) => 3,
                _ => !KeepsItsFolder(book) ? 0 : HoldsOnlyItsOwn(book) ? 2 : 3
            })
            .ThenBy(book => book.Record is null)
            .ThenBy(book => book.Record?.Folder.Length)
            .ThenBy(book => book.Record?.Folder, StringComparer.Ordinal)
            .First();
    }

    /// <summary>
    /// Whether nothing in <paramref name="folder"/> would be in the way of the book, which is on record elsewhere: it is vacant, or
    /// holds only what the book moved there in a sort that was killed before it was through. That is up to date, as every
    /// file is before it moves, and the same as what the book still has of the kind, when it was on its way to another disk.
    /// Read whole, once the quick check sees nothing else there: what a person made of a copy of their own is in the way.
    /// </summary>
    private bool IsFreeFor(Book book, string folder)
    {
        var record = book.Record!;
        var there = _disk.Files(folder);
        return DestinationListing.IsVacant(folder) ||
               (there.Length > 0 && _disk.Folders(folder).Length == 0 &&
                there.All(name => WasMovedThere(name, inWhole: false)) && there.All(name => WasMovedThere(name, inWhole: true)));

        bool WasMovedThere(string name, bool inWhole)
        {
            Func<string, string, bool> areSame = inWhole ? AreIdentical : FileComparison.AreSameQuick;
            var file = Path.Combine(folder, name);
            var left = record.Files.Where(recorded => string.Equals(Path.GetExtension(recorded), Path.GetExtension(name), StringComparison.OrdinalIgnoreCase)).ToList();
            return left.All(recorded => areSame(Path.Combine(record.Folder, recorded), file)) &&
                   (PlannedCopy.IsCourtesyFile(name) || book.LeftFiles.Contains(file) ||
                    IsUpToDate(book, file, left.Count > 0 ? FileComparison.AreSameQuick : areSame) ||
                    (HasNoDownload(name) && (left.Count > 0 || LostStamp(book, file, inWhole) is not null)));
        }

        // An older format, or a PDF no longer in the source: only what the record says of it can tell.
        bool HasNoDownload(string name) => SourceFileLocator.IsAudioFile(name)
            ? !string.Equals(Path.GetExtension(name), Path.GetExtension(book.AudioSource), StringComparison.OrdinalIgnoreCase)
            : book.PdfSource is null;
    }

    /// <summary>Planning runs on one thread, so it waits for the two files to be read.</summary>
    private bool AreIdentical(string file, string other) => FileComparison.AreIdenticalAsync(file, other, _cancellationToken).GetAwaiter().GetResult();

    /// <summary>Whether what is in the folder on record for the book is just what is on record.</summary>
    private bool HoldsOnlyItsOwn(Book book)
    {
        var folder = book.Record!.Folder;
        return _disk.Folders(folder).Length == 0 &&
               FilesOnRecordIn(book, folder).SetEquals(_disk.Files(folder).Select(name => Path.Combine(folder, name)));
    }

    /// <summary>The folders the book can be given by its name, in order: none that another book has been given or is on record in.</summary>
    /// <param name="orLeftBehind">Also those the book itself left a file behind in.</param>
    private IEnumerable<string> FreeFolders(Book book, bool orLeftBehind = false)
    {
        return Enumerable.Range(1, MaxDisambiguationAttempts)
            .Select(attempt => AsRecorded(book, _disk.Spelled(book.Parent, book.BaseName + Suffix(attempt))))
            .Where(folder => !_claimedFolders.Contains(folder) && (!IsOfAnother(book, folder) || (orLeftBehind && book.LeftFiles.Any(file => PathComparer.Equals(Path.GetDirectoryName(file), folder)))) && !IsOfTheSource(book, folder));
    }

    /// <summary>
    /// Whether <paramref name="folder"/>, which has the book's name, is one of the source: that can lie in the destination. Its files
    /// are no one's to file a book among, unless the download already lies just where it belongs. Only folders that are there are
    /// looked into: of the hundred names asked about for every book, on a disk that may be slow, hardly any are.
    /// </summary>
    private bool IsOfTheSource(Book book, string folder) =>
        _disk.HasFolder(book.Parent, Path.GetFileName(folder)) && Sources.AreIn(folder) && !Sources.AreOne(book.AudioSource!, Path.Combine(folder, Path.GetFileName(book.AudioSource!)));

    private bool KeepsItsFolder(Book book) => FreeFolders(book).Any(folder => KeepsFolder(book, folder));

    /// <summary>
    /// Whether <paramref name="folder"/>, one of the <see cref="FreeFolders"/>, is the one on record for the book and still fit for
    /// it. Not when a person changed the audio there: the sort leaves theirs in its place, and a PDF still on
    /// record would tie the book to a folder its download can never be copied into. Nor once another book is on record
    /// inside it, as its audio would lie loose beside that book's folder. A folder in it with audio
    /// that is on record for no book, "Extras" or "CD1", is the person's own, and no reason to move away from it.
    /// </summary>
    private bool KeepsFolder(Book book, string folder)
    {
        return book.IsOnRecord && _folderOwners.ContainsKey(folder) &&
               !HoldsBookFolders(folder) &&
               (book.HasRecordedDownload || NamedAudioFiles(book, folder).All(FilesOnRecordIn(book, folder).Contains) || HoldsCopyOf(book, folder));
    }

    /// <summary>
    /// Whether the folder the book would have but for its name, "Author/Dune", is that of a series which has
    /// none now: this layout gives it none, or no book in the export is in it any more. The first book of a series
    /// often shares its name, and changing to <see cref="FolderLayout.AuthorTitle"/> would leave every one of them in a "Dune (2)" for good.
    /// Not a book that already has a folder it keeps: that never changes for another book's sake.
    /// </summary>
    private bool WantsFolderOfASeries(Book book)
    {
        return !_claimedFolders.Contains(PlainFolder(book)) &&
               HoldsBookFolders(PlainFolder(book)) &&
               !KeepsItsFolder(book);
    }

    /// <summary>The book's folder before any "(2)".</summary>
    private string PlainFolder(Book book) => AsRecorded(book, _disk.Spelled(book.Parent, book.BaseName));

    /// <summary>
    /// Gives the book the folder of the series named like it (see <see cref="WantsFolderOfASeries"/>), when
    /// this run is sure to move every book out of it. Its own download may lie there already, as a sort that is killed while it
    /// moves the book to another disk leaves it. The sorter looks again before it puts the book there
    /// (see <see cref="PlannedCopy.WaitsForFolder"/>), so its audio never lies loose beside book folders.
    /// </summary>
    private bool ClaimFolderBeingEmptied(Book book, List<Book> inSource)
    {
        var folder = PlainFolder(book);
        var recordedHere = FilesOnRecordIn(book, folder);
        if (FreeFolders(book).FirstOrDefault() != folder || !_disk.AudioFiles(folder).All(file => recordedHere.Contains(file) || IsDownload(book, book.AudioSource!, file)) ||
            !_disk.Folders(folder).Select(name => Path.Combine(folder, name)).Where(inner => _disk.AudioFiles(inner).Count > 0).All(IsLeft))
        {
            return false;
        }

        _claimedFolders.Add(folder);
        book.Folder = folder;
        book.WaitsForFolder = true;
        return true;

        // Every audio file in it is on record for one book, which this run moves elsewhere, with nothing in its
        // way there: a file of its name is never replaced by a move, and would leave this one where it is.
        bool IsLeft(string inner)
        {
            var occupant = _folderOwners.TryGetValue(inner, out var owner) ? inSource.FirstOrDefault(other => other.Id == owner) : null;
            if (occupant is null)
            {
                return false;
            }

            var onRecord = FilesOnRecordIn(occupant, inner);
            var audio = _disk.AudioFiles(inner);
            return audio.All(onRecord.Contains) &&
                   audio.DistinctBy(Path.GetExtension, StringComparer.OrdinalIgnoreCase).Count() == audio.Count &&
                   ((occupant == book && (_disk.AudioFiles(folder).Count == 0 || audio.All(file => IsDownload(book, book.AudioSource!, file)))) ||
                    (occupant is { WaitsForFolder: false, Folder: { } target } &&
                     !FolderComparer.Equals(target, folder) && !PathSanitizer.IsWithin(folder, target) &&
                     _disk.AudioFiles(target).Count == 0));
        }
    }

    /// <summary>The full paths of the files on record for the book, when it is on record in <paramref name="folder"/>.</summary>
    private static HashSet<string> FilesOnRecordIn(Book book, string folder)
    {
        return book.Record is { } record && PathComparer.Equals(record.Folder, folder)
            ? record.Files.Select(name => Path.Combine(folder, name)).ToHashSet(PathComparer)
            : [];
    }

    /// <summary>
    /// The folder the manifest records for the book, spelled exactly as recorded, where <paramref name="folder"/>
    /// names it spelled otherwise. On a case-sensitive disk "Author/foo" beside the book's "Author/Foo" is another
    /// folder, maybe another book's, and the book must neither move into it nor take the names on record there.
    /// </summary>
    private static string AsRecorded(Book book, string folder) =>
        book.Record is { } record && FolderComparer.Equals(folder, record.Folder) ? record.Folder : folder;

    /// <summary>
    /// Whether <paramref name="folder"/>, which no other book has, may be this book's: it holds no audio,
    /// or it holds this book's own audio, as a sort that stopped before saving its record left it, or an
    /// older version's "Book N" folder. A recording merely named like the book is not enough: the export
    /// cannot tell a changed download from another book's only copy. Nor is one without audio of its own in which there are
    /// folders with some: the person's recording of the very book, on several CDs, looks like that.
    /// </summary>
    private bool MayTake(Book book, string folder)
    {
        return (_disk.AudioFiles(folder).Count == 0 && !_disk.HoldsFoldersWithAudio(folder)) || HoldsCopyOf(book, folder);
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is a book's folder with this book's audio under its name. Never
    /// a folder holding book folders: that is a series, even one that has left the export.
    /// </summary>
    private bool HoldsCopyOf(Book book, string folder) => !HoldsBookFolders(folder) && NamedAudioFiles(book, folder).Any(file => IsDownload(book, book.AudioSource!, file));

    /// <summary>
    /// Whether <paramref name="file"/>, which is not on record, is a copy of <paramref name="download"/>, one of the book's. Read whole for a book on
    /// record, or that was until a person moved or renamed its files: a copy they have changed must not pass for its own. For the others, a whole
    /// library at its first sort, that would take too long.
    /// </summary>
    private bool IsDownload(Book book, string download, string file) =>
        FileComparison.AreSameQuick(download, file) && ((book.Record is null && !book.Ids.Any(_wasOnRecord)) || AreIdentical(download, file));

    /// <summary>
    /// Whether <paramref name="folder"/> holds other books' folders, as a series folder does, even one that has left the export. In that of a
    /// book on record those are on record too. In any other they may also only look like it: "Book 1", or "Dune" with a "Dune.m4b" in it.
    /// Other folders with audio, "Extras" or "CD1", are the person's own.
    /// </summary>
    private bool HoldsBookFolders(string folder)
    {
        return _disk.Folders(folder).Any(name =>
            _folderOwners.ContainsKey(Path.Combine(folder, name)) || (!_folderOwners.ContainsKey(folder) && LooksLikeBookFolder(folder, name)));
    }

    private bool LooksLikeBookFolder(string parent, string name) =>
        _disk.AudioFiles(Path.Combine(parent, name)) is { Count: > 0 } audio &&
        (NumberFolderPattern.IsMatch(name) || audio.Any(file => IsNamedAfter(name, Path.GetFileNameWithoutExtension(file))));

    /// <summary>A folder with audio in it and no book folders inside: one book's, not a series'.</summary>
    private bool IsBookFolder(string folder) => _disk.AudioFiles(folder).Count > 0 && !HoldsBookFolders(folder);

    /// <summary>The audio files in <paramref name="folder"/> under the book's own name: "Title.m4b", not "Title (2).m4b".</summary>
    private IEnumerable<string> NamedAudioFiles(Book book, string folder)
    {
        return _disk.AudioFiles(folder).Where(file => book.Stems.Any(stem => SameName(Path.GetFileNameWithoutExtension(file), stem)));
    }

    /// <summary>The book's files in its folder, and the files the manifest records for it elsewhere, which move there with it.</summary>
    private void PlanFiles(Book book)
    {
        var audioDestination = DestinationFile(book, Path.GetExtension(book.AudioSource!));

        // Under the name of the audio, which keeps the one it has when the title only changed in case or punctuation: players
        // find the others by it.
        var stem = Path.GetFileNameWithoutExtension(audioDestination);
        var pdfDestination = book.PdfSource is null ? null : DestinationFile(book, ".pdf", stem);
        var coverDestination = book.CoverSource is null ? null : DestinationFile(book, Path.GetExtension(book.CoverSource).ToLowerInvariant(), stem);
        var detailsDestination = _options.WriteDetails ? DestinationFile(book, DetailsFile.Extension, stem) : null;
        if (!new[] { book.Folder, audioDestination, pdfDestination, coverDestination, detailsDestination }.OfType<string>().All(path => PathSanitizer.IsWithin(_root, path)))
        {
            book.Folder = null;
            book.Warnings.Add($"Refusing to write \"{book.Naming.FileStem}\" outside the destination folder");
            return;
        }

        book.AudioDestination = audioDestination;
        book.PdfDestination = pdfDestination;
        book.AudioMoveFrom = RecordedFile(book.Record, audioDestination);
        book.PdfMoveFrom = RecordedFile(book.Record, pdfDestination);
        book.CoverDestination = coverDestination;
        book.Details = detailsDestination is null ? null : DetailsFile.Build(book.Row);
        book.DetailsDestination = detailsDestination;

        // A book that moves takes every file on record with it, not only those this run writes: a PDF
        // no longer in the source, or its audio in a format it has changed from, is still its own, and
        // left behind off the record it would be in a folder another book of its title may be given. A
        // cover or details also get the book's new name when it stays: players find them by it, and with
        // covers or details since turned off, nothing else would ever rename them.
        if (book.Record is { } record)
        {
            var moves = !PathComparer.Equals(record.Folder, book.Folder);
            book.OtherMoves.AddRange(record.Files
                .Where(name => moves || PlannedCopy.IsCourtesyFile(name))
                .Select(name => Path.Combine(record.Folder, name))
                .Where(file => !PathComparer.Equals(file, book.AudioMoveFrom) && !PathComparer.Equals(file, book.PdfMoveFrom))
                .Select(file => (From: file, To: DestinationFile(book, Path.GetExtension(file), stem)))
                .Where(move => !PathComparer.Equals(move.From, move.To)));
        }
    }

    /// <summary>
    /// The book's file in its folder: one already there under a name that means the same, or the stem. Of several the one on
    /// record, or else the one of that very name: the others are a person's own.
    /// </summary>
    /// <param name="stem">The name when there is none, if not the one from the export.</param>
    private string DestinationFile(Book book, string extension, string? stem = null)
    {
        var (folder, name) = (book.Folder!, (stem ?? book.Naming.FileStem) + extension);
        var onRecord = FilesOnRecordIn(book, folder);
        var existing = FilesInFolderOf(book)
            .Where(file => string.Equals(Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase) &&
                           NameKey(Path.GetFileNameWithoutExtension(file)) == NameKey(book.Naming.FileStem))
            .OrderByDescending(file => onRecord.Contains(Path.Combine(folder, file)))
            .ThenByDescending(file => file == name)
            .FirstOrDefault();

        return Path.Combine(folder, existing ?? name);
    }

    /// <summary>The names of the files the book finds in the folder it is given: none of those that another book takes with it first.</summary>
    private string[] FilesInFolderOf(Book book) => book.Predecessor is null ? _disk.Files(book.Folder!) : [];

    /// <summary>The file the manifest records for a book in the format of <paramref name="destination"/>, unless it is already there.</summary>
    private static string? RecordedFile(ManifestEntry? record, string? destination)
    {
        var recorded = record?.Files
            .Where(name => string.Equals(Path.GetExtension(name), Path.GetExtension(destination), StringComparison.OrdinalIgnoreCase))
            .Select(name => Path.Combine(record.Folder, name))
            .FirstOrDefault();

        return destination is null || recorded is null || string.Equals(recorded, destination, PathSanitizer.PathComparison) ? null : recorded;
    }

    /// <summary>
    /// Pass D: moves the files an older version left loose, or a sort with another layout left in its
    /// folders, into the books they belong to, rather than copying those books again beside them. Only for
    /// books whose audio the manifest does not know, whose file is not in place yet, and never a file some
    /// book is written to in this run or the manifest records.
    ///
    /// Whose a file is is decided by content, not by order. A file only one book could have left is that
    /// book's: moved, it is replaced by the update check if the download changed. Where several books
    /// share its name (older versions told them apart as "Title (2)"), each takes only a file with its
    /// own audio: the rest may be the only copy of a book missing from the source or gone from the
    /// export, so they stay and the problems list names them.
    /// </summary>
    /// <returns>Every file offered to a book, adopted or named in a book's problems.</returns>
    private HashSet<string> AdoptOldFiles(List<Book> books, LibraryManifest manifest, CancellationToken cancellationToken)
    {
        var newBooks = books.Where(book => !book.HasRecordedAudio).ToList();
        var spokenFor = SpokenFor(books, manifest);
        var adopted = new HashSet<string>(FolderComparer);
        var firstSeenBy = new Dictionary<string, Book>(FolderComparer);

        // Only a file with the book's own download to compare it with: a PDF named like the book beside
        // the audio it adopts is not the book's for that (see FileSorter.FileOwnership.MayMove), and is
        // left where it is and named in the problems (see WarnAboutLooseFiles).
        foreach (var book in newBooks.Where(book => book.Folder is not null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            book.AudioMoveFrom = Adopt(book, book.AudioSource, book.AudioDestination);
            book.PdfMoveFrom ??= Adopt(book, book.PdfSource, book.PdfDestination);
            AdoptCourtesyFiles(book);
        }

        // A book sorted before its PDF was downloaded, or while that could not be moved, may still have it where it was.
        foreach (var book in books.Where(book => book.HasRecordedAudio && book.Folder is not null && book.PdfMoveFrom is null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            book.PdfMoveFrom = NeedsFile(book, book.PdfSource, book.PdfDestination)
                ? CopiesIn(OldFileFolders(book).Concat(FoldersOnRecord(book)), book, book.PdfSource!).FirstOrDefault(adopted.Add)
                : null;
        }

        // Once per file, however many books could have left it.
        foreach (var (file, book) in firstSeenBy.Where(pair => !adopted.Contains(pair.Key)))
        {
            if (LeftInPlaceWarning(file, books, isToldOf: books.Any(other => IsPassedOver(other, file))) is { } warning)
            {
                book.Warnings.Add(warning);
            }
        }

        return firstSeenBy.Keys.ToHashSet(FolderComparer);

        // WarnAboutPassedOverFolders tells of those.
        bool IsPassedOver(Book book, string file) =>
            Path.GetDirectoryName(file)! is var folder && book.PassedOver.Contains(folder, FolderComparer) &&
            !HoldsBookFolders(folder) && NamedAudioFiles(book, folder).Contains(file);

        // Only beside the audio, and nothing is said of one that is not the book's: no player trips over it.
        void AdoptCourtesyFiles(Book book)
        {
            if (book.AudioMoveFrom is null)
            {
                return;
            }

            var folder = Path.GetDirectoryName(book.AudioMoveFrom)!;
            book.CoverMoveFrom = Beside(book.CoverDestination, file => FileComparison.AreSameQuick(book.CoverSource!, file));
            book.DetailsMoveFrom = Beside(book.DetailsDestination, file => FileComparison.Holds(file, book.Details!));

            string? Beside(string? destination, Func<string, bool> isTheBooks) => destination is null || IsInPlace(book, destination)
                ? null
                : OldFiles(folder, book, Path.GetExtension(destination))
                    .FirstOrDefault(file => MayBeOffered(file) && isTheBooks(file) && adopted.Add(file));
        }

        bool MayBeOffered(string file) => !spokenFor.Contains(file) && PathSanitizer.IsWithin(_root, file) && !Sources.Contains(file);

        bool NeedsFile(Book book, string? source, string? destination) => source is not null && destination is not null && !IsInPlace(book, destination);

        bool IsInPlace(Book book, string destination) => book.Predecessor is null && File.Exists(destination);

        IEnumerable<string> CopiesIn(IEnumerable<string> folders, Book book, string source) => folders
            .SelectMany(folder => OldFiles(folder, book, Path.GetExtension(source)))
            .Where(file => MayBeOffered(file) && !adopted.Contains(file) && IsDownload(book, source, file));

        string? Adopt(Book book, string? source, string? destination)
        {
            if (!NeedsFile(book, source, destination))
            {
                return null;
            }

            foreach (var folder in OldFileFolders(book))
            {
                var candidates = OldFiles(folder, book, Path.GetExtension(destination))
                    .Where(MayBeOffered)
                    .ToList();

                // Of one that only an earlier version would have named like the book, nothing is said when it is not the book's.
                candidates
                    .Where(candidate => IsNamedLike(book, Path.GetFileNameWithoutExtension(candidate)))
                    .ToList()
                    .ForEach(candidate => firstSeenBy.TryAdd(candidate, book));

                // Only the book's own audio makes a file the book's: a name alone may as well be another
                // book of the same title that has left the export. (FileSorter checks this again.)
                var match = candidates.FirstOrDefault(file => !adopted.Contains(file) && IsDownload(book, source!, file));
                if (match is not null)
                {
                    adopted.Add(match);
                    return match;
                }
            }

            // Of anything else there, WarnAboutFilesLeftWithOthers tells once the book has a copy.
            return CopiesIn(FoldersOnRecord(book), book, source!).FirstOrDefault(adopted.Add);
        }
    }

    /// <summary>
    /// Tells of each folder a book was not given for holding a recording under the book's name that is not
    /// its download: an older copy of it, or another book's only copy. Only the person can tell. Not of one
    /// that turned out to hold another book this run sorts, which is where it belongs or moves out.
    /// </summary>
    /// <returns>The files in those folders, of which there is no more to tell. Not where they lie loose beside book folders.</returns>
    private List<string> WarnAboutPassedOverFolders(List<Book> books, LibraryManifest manifest)
    {
        var spokenFor = SpokenFor(books, manifest);
        var told = new List<string>();
        foreach (var book in books)
        {
            var unclaimed = book.PassedOver.Where(folder => NamedAudioFiles(book, folder).Any(file => !spokenFor.Contains(file))).ToList();
            told.AddRange(unclaimed.Where(folder => !HoldsBookFolders(folder)).SelectMany(_disk.BookFiles));
            book.Warnings.AddRange(unclaimed.Select(folder =>
                $"Left \"{Path.GetRelativePath(_root, folder)}\" alone: it holds a recording named like this book that differs " +
                "from the download, so the book was given a folder of its own. If the recording is an old copy of this book, delete it."));
        }

        return told;
    }

    /// <summary>
    /// Names the files of a book that an older version left in the folder it once shared with another (see
    /// <see cref="FoldersOnRecord"/>), after the book was copied again. Whether one is only an old copy or what a person made of
    /// it is not claimed: the quick check cannot tell, and reading both whole again at every sort would take too long.
    /// </summary>
    /// <returns>The files named.</returns>
    private List<string> WarnAboutFilesLeftWithOthers(List<Book> books, LibraryManifest manifest, CancellationToken cancellationToken)
    {
        var spokenFor = SpokenFor(books, manifest);

        // Looked up by name: a person may keep thousands of files of their own beside their books.
        var byName = books
            .SelectMany(book => book.Stems.Select(NameKey).Distinct().Select(key => (Key: key, Book: book)))
            .ToLookup(name => name.Key, name => name.Book);
        var foldersOnRecord = new Dictionary<Book, HashSet<string>>();
        var left = new List<(string File, Book Book)>();
        foreach (var (folder, owner) in _folderOwners)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ownNames = manifest.Get(owner)?.Files.Select(file => UnnumberedKey(Path.GetFileNameWithoutExtension(file))).ToHashSet(StringComparer.Ordinal) ?? [];
            left.AddRange(_disk.BookFiles(folder)
                .Where(file => !spokenFor.Contains(file) && !Sources.Contains(file))
                .Select(file => (File: file, Book: LeftBy(file, folder, ownNames)))
                .Where(found => found.Book is not null)!);
        }

        foreach (var ofBook in left.OrderBy(found => found.File, StringComparer.Ordinal).GroupBy(found => found.Book, found => found.File))
        {
            ofBook.Key.Warnings.Add(
                $"Left {string.Join(", ", ofBook.Select(file => $"\"{Path.GetRelativePath(_root, file)}\""))} in the folder of another book: " +
                $"it is named like this book, which is in \"{Path.GetRelativePath(_root, ofBook.Key.Folder!)}\". " +
                "If it is an old copy of this book that you did not change, delete it.");
        }

        return left.Select(found => found.File).ToList();

        // What does not look like the download only by the plain name, and not when it may as well be the folder's own
        // book's or that of one missing from the source, whose only copy it may be.
        Book? LeftBy(string file, string folder, HashSet<string> ownNames)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var namedLike = new[] { name, WithoutSuffix(name) }
                .OfType<string>()
                .SelectMany(spelling => byName[NameKey(spelling)])
                .Distinct()
                .Where(book => IsOfAnother(book, folder) && MayHaveBeenIn(book, folder) && IsNamedLike(book, name))
                .ToList();
            var sorted = namedLike.Where(book => book is { HasRecordedAudio: true, Folder: not null } && SourceOf(book, file) is not null).ToList();
            return sorted.FirstOrDefault(book => FileComparison.AreSameQuick(SourceOf(book, file)!, file)) ??
                   (ownNames.Contains(UnnumberedKey(name)) || namedLike.Any(book => book.AudioSource is null)
                       ? null
                       : sorted.FirstOrDefault(book => book.Stems.Any(stem => SameName(name, stem))));
        }

        bool MayHaveBeenIn(Book book, string folder)
        {
            if (!foldersOnRecord.TryGetValue(book, out var folders))
            {
                foldersOnRecord[book] = folders = FoldersOnRecord(book).ToHashSet(FolderComparer);
            }

            return folders.Contains(folder);
        }

        static string? SourceOf(Book book, string file) => SourceFileLocator.IsAudioFile(file) ? book.AudioSource : book.PdfSource;

        static string UnnumberedKey(string name) => NameKey(WithoutSuffix(name) ?? name);
    }

    /// <summary>
    /// Names each audio or PDF file still loose in a folder this run files a book in or moves a file out
    /// of, unless that is another book's, or any folder around those, that no book was offered (see <see cref="AdoptOldFiles"/>): one a
    /// book that has left the export left, or one from before a book's title or format changed. Beside
    /// book folders it makes library tools read the whole author or series folder as one book, so it is
    /// not left unsaid, least of all where this run changed what is around it. Not one in the source folder,
    /// when that lies in the destination: it is a download, and told that it is no book's, a person may delete it.
    /// </summary>
    private void WarnAboutLooseFiles(List<Book> books, LibraryManifest manifest, HashSet<string> offered)
    {
        var spokenFor = SpokenFor(books, manifest);
        spokenFor.UnionWith(offered);

        var movedFrom = books
            .SelectMany(book => new[] { book.AudioMoveFrom, book.PdfMoveFrom }
                .Concat(book.OtherMoves.Select(move => move.From))
                .OfType<string>()
                .Select(file => IsOfAnother(book, Path.GetDirectoryName(file)!) ? Path.GetDirectoryName(file)! : file));
        var looseFiles = _claimedFolders
            .Concat(movedFrom)
            .SelectMany(FoldersHolding)
            .Distinct(PathComparer)
            .Where(folder => !Sources.Cover(folder))
            .SelectMany(_disk.BookFiles)
            .Where(file => !spokenFor.Contains(file))
            .Order(StringComparer.Ordinal);

        _warnings.AddRange(looseFiles.Select(file => LeftInPlaceWarning(file, books, isToldOf: false)).OfType<string>());
    }

    /// <summary>The folders <paramref name="path"/> is in, from its own up to the destination, which is not one of them.</summary>
    private IEnumerable<string> FoldersHolding(string path)
    {
        for (var parent = Path.GetDirectoryName(path); parent is not null && PathSanitizer.IsWithin(_root, parent); parent = Path.GetDirectoryName(parent))
        {
            yield return parent;
        }
    }

    /// <summary>
    /// What the problems list says about a file left where it was, by the books named like it where an
    /// older version would have left their files. One named like a book missing from the source may be
    /// its only copy: it is never called nobody's, nor is deleting it suggested. Nor is it for a PDF
    /// named like a book this run sorts without a PDF download to compare it with: it may be that
    /// book's, or a same-titled book's only copy, and only the person can tell.
    /// </summary>
    /// <param name="isToldOf">Whether the problems have the file already, as one that may be an old copy.</param>
    /// <returns>Null when there is no more to say than that.</returns>
    private string? LeftInPlaceWarning(string file, List<Book> books, bool isToldOf)
    {
        var path = Path.GetRelativePath(_root, file);
        var folder = Path.GetDirectoryName(file);
        var namedLike = books
            .Where(book =>
                (OldFileFolders(book).Contains(folder, FolderComparer) || FolderComparer.Equals(book.Record?.Folder, folder)) &&
                IsNamedLike(book, Path.GetFileNameWithoutExtension(file)))
            .ToList();
        var missing = namedLike.FirstOrDefault(book => book.AudioSource is null);
        var unproven = string.Equals(Path.GetExtension(file), ".pdf", StringComparison.OrdinalIgnoreCase)
            ? namedLike.FirstOrDefault(book => book.Folder is not null && book.PdfSource is null)
            : null;

        return (missing, unproven) switch
        {
            ({ } book, _) => $"Left \"{path}\" where it was: it is named like \"{book.Title}\", which is not in the source folder, " +
                             "so it may be that book's only copy.",
            (_, { } book) => $"Left \"{path}\" where it was: it is named like \"{book.Title}\", but the source folder has no PDF of " +
                             "that book to compare it with, so it may as well be another book's. If it is this book's, move it into " +
                             $"\"{Path.GetRelativePath(_root, book.Folder!)}\" yourself.",
            _ => isToldOf ? null : $"Left \"{path}\" where it was: it matches none of the books in the export. If it is an old copy, delete it."
        };
    }

    /// <summary>
    /// The files a book is copied from, written to or moved from or to in this run, or that the manifest records:
    /// never another book's old copy.
    /// </summary>
    private static HashSet<string> SpokenFor(List<Book> books, LibraryManifest manifest)
    {
        return books
            .SelectMany(book => new[]
            {
                book.AudioSource, book.PdfSource, book.CoverSource,
                book.AudioDestination, book.PdfDestination, book.CoverDestination, book.DetailsDestination,
                book.AudioMoveFrom, book.PdfMoveFrom, book.CoverMoveFrom, book.DetailsMoveFrom
            })
            .Concat(books.SelectMany(book => book.OtherMoves.SelectMany(move => new[] { move.From, move.To })))
            .OfType<string>()
            .Concat(manifest.Books.Values.SelectMany(entry => entry.Files.Select(name => Path.Combine(entry.Folder, name))))
            .ToHashSet(FolderComparer);
    }

    /// <summary>
    /// Where a book's files may be when the record does not say. An older version left them loose in the
    /// book's parent folder (standalone books in the author folder, series books without a number in the
    /// series folder), and in the plain "Title" or "Book N" folder when the book now has a "(2)" one, as
    /// every book with one number shared "Book N", and a series named like a standalone book may now have
    /// its folder. A sort with another layout left them in the folder it gave the book, whichever "(2)"
    /// that was. Never a folder on record (see <see cref="FoldersOnRecord"/>).
    /// </summary>
    private List<string> OldFileFolders(Book book) =>
        book.OldFolders ??= FormerFolders(book).Where(folder => !_folderOwners.ContainsKey(folder)).ToList();

    /// <summary>
    /// The same, but the folders on record for another book, and the book's own when it moves out of that. What is in one and not
    /// on record is that book's, or put there by hand, but for what is just this book's download: a sort that failed for
    /// this book, or could not find its download then, gave the "Book 1" they shared to the other alone, and left this
    /// one's files in it, or put only its audio on record.
    /// </summary>
    private IEnumerable<string> FoldersOnRecord(Book book) => FormerFolders(book).Where(_folderOwners.ContainsKey);

    private bool IsOfAnother(Book book, string folder) => _folderOwners.TryGetValue(folder, out var owner) && owner != book.Id;

    /// <summary>Never the folder the book is given now, nor one of the source, where its download would pass for its old copy.</summary>
    private IEnumerable<string> FormerFolders(Book book)
    {
        return new[] { book.Parent, _disk.Spelled(book.Parent, book.BaseName) }
            .Concat(FoldersOfEveryLayout(book))
            .Concat(book.Record is { } record ? [record.Folder] : [])
            .Distinct(PathComparer)
            .Where(folder => !FolderComparer.Equals(folder, book.Folder) && !Sources.Cover(folder));
    }

    /// <summary>
    /// The folders on disk that a sort with any <see cref="FolderLayout"/>, or by an earlier version, which read some numbers and
    /// names otherwise, may have given the book, and the folders of its series.
    /// </summary>
    private IEnumerable<string> FoldersOfEveryLayout(Book book)
    {
        var naming = book.Naming;
        var earlierAuthorFolders = EarlierAuthorFolders(naming.Author).ToList();
        if (book.NamingAsWritten is { } written && written.Author != naming.Author)
        {
            earlierAuthorFolders.AddRange(FoldersNamed(_root, name => WasNamedAfter(name, written.Author)));
        }

        var authorFolders = earlierAuthorFolders.Prepend(book.AuthorFolder).Distinct(PathComparer).ToList();
        var folders = authorFolders.SelectMany(author => FoldersNamed(author, name => WasNamedLike(book, name)));
        if (naming.SeriesName is not { } series)
        {
            return earlierAuthorFolders.Concat(folders);
        }

        // Under any spelling of the series, and also "Saga (2)", as it is when a book had the folder "Saga".
        var seriesKey = PathSanitizer.EarlierKey(PathSanitizer.NormalizeSeriesKey(series));
        var seriesFolders = authorFolders
            .SelectMany(author => FoldersNamed(author, name =>
                WasNamedAfter(name, series) ||
                (book.NamingAsWritten?.SeriesName is { } seriesAsWritten && WasNamedAfter(name, seriesAsWritten)) ||
                (seriesKey.Length > 0 && PathSanitizer.EarlierKey(PathSanitizer.NormalizeSeriesKey(WithoutSuffix(name) ?? name)) == seriesKey)))
            .ToList();
        var numbers = new[] { naming.SeriesSequence, BookNaming.EarlierSeriesSequence(book.Row.SeriesSequence) }.OfType<string>().Distinct().ToList();
        return folders
            .Concat(seriesFolders)
            .Concat(seriesFolders.SelectMany(folder => FoldersNamed(folder, name =>
                WasNamedLike(book, name) ||
                numbers.Any(number => IsNumberFolder(name, number) || book.Stems.Any(stem => IsNumberedTitle(name, number, stem))))));
    }

    /// <summary>
    /// The folders an earlier version took for this author's over what it passed over in a name (see <see cref="PathSanitizer.EarlierKey"/>): a
    /// dot or dash between digits, or the vowel signs of Hindi. Few authors have either. Every book not on record asks, so the folders of all
    /// authors are gone through once.
    /// </summary>
    private IEnumerable<string> EarlierAuthorFolders(string author)
    {
        if (Ascii.IsValid(author) && !author.Any(char.IsDigit))
        {
            return [];
        }

        _authorsByEarlierKey ??= _disk.Folders(_root).ToLookup(name => PathSanitizer.EarlierKey(NameKey(name)), StringComparer.Ordinal);
        return _authorsByEarlierKey[PathSanitizer.EarlierKey(NameKey(author))].Where(name => NumberedAlike(name, author)).Select(name => Path.Combine(_root, name));
    }

    private List<string> FoldersNamed(string parent, Func<string, bool> isWanted) =>
        _disk.Folders(parent).Where(isWanted).Select(name => Path.Combine(parent, name)).ToList();

    /// <summary>Whether <paramref name="name"/> is "Book 1", or "Book 1 (2)". To the letter: "Book 15" is not "Book 1.5".</summary>
    private static bool IsNumberFolder(string name, string number) =>
        string.Equals(WithoutSuffix(name) ?? name, BookNaming.NumberFolder(number), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is "Book 1 - Title" or "Book 1 - Title (2)": the number to the letter, the title in any spelling.</summary>
    private static bool IsNumberedTitle(string name, string number, string title)
    {
        var prefix = BookNaming.NumberedTitlePrefix(number);
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
               BookNaming.NumberedTitle(number, title) is var wanted && wanted.Length > prefix.Length &&
               IsNamedAfter(name[prefix.Length..], wanted[prefix.Length..]);
    }

    /// <summary>
    /// The files in <paramref name="folder"/> named after a book, by this version or an earlier one, of one <paramref name="extension"/> or
    /// (null) any, the plain name first, then "Title (2)"...
    /// </summary>
    private IEnumerable<string> OldFiles(string folder, Book book, string? extension)
    {
        return _disk.Files(folder)
            .Where(name => extension is null || string.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase))
            .Where(name => WasNamedLike(book, Path.GetFileNameWithoutExtension(name)))
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.Ordinal)
            .Select(name => Path.Combine(folder, name));
    }

    /// <summary>A name ignoring spelling and punctuation ("A Book: The Sequel" is "A Book - The Sequel"); punctuation alone as it is.</summary>
    private static string NameKey(string name)
    {
        var key = PathSanitizer.NormalizeComparisonKey(name);
        return key.Length > 0 ? key : name.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Whether <paramref name="name"/> is <paramref name="stem"/>, spelling and punctuation aside. A " (2)"
    /// is no mere punctuation: "Dune (2)" is the second "Dune", not a book called "Dune 2".
    /// </summary>
    private static bool SameName(string name, string stem) => NameKey(name) == NameKey(stem) && NumberedAlike(name, stem);

    /// <summary>Whether <paramref name="name"/> is a book's, as an older version named it: "Title", or "Title (2)"... for a later book of the title.</summary>
    private static bool IsNamedAfter(string name, string stem) => SameName(name, stem) || (WithoutSuffix(name) is { } unnumbered && SameName(unnumbered, stem));

    /// <summary>As <see cref="IsNamedAfter"/>, by any name a layout may give the book.</summary>
    private static bool IsNamedLike(Book book, string name) => book.Stems.Any(stem => IsNamedAfter(name, stem));

    /// <summary>
    /// As <see cref="SameName"/> to this version or an earlier one (see <see cref="PathSanitizer.EarlierKey"/>), which filed the book "20" as "2.0 (2)"
    /// when there was a "2.0". Only for where to look: whose a file there is, its content tells.
    /// </summary>
    private static bool WasSameName(string name, string stem)
    {
        if (!NumberedAlike(name, stem))
        {
            return false;
        }

        var (key, wanted) = (NameKey(name), NameKey(stem));
        return key == wanted || (PathSanitizer.EarlierKey(key) is { Length: > 0 } earlier && earlier == PathSanitizer.EarlierKey(wanted));
    }

    private static bool WasNamedAfter(string name, string stem) => WasSameName(name, stem) || (WithoutSuffix(name) is { } unnumbered && WasSameName(unnumbered, stem));

    private static bool WasNamedLike(Book book, string name) => book.Stems.Any(stem => WasNamedAfter(name, stem));

    /// <summary>Whether both names, or neither, end in a <see cref="Suffix"/>.</summary>
    private static bool NumberedAlike(string name, string other) => (WithoutSuffix(name) is null) == (WithoutSuffix(other) is null);

    /// <summary>The folders the layout gives the book, each a folder already on disk when one means the same.</summary>
    private void NameFolders(Book book)
    {
        var names = BookNaming.FolderNames(book.Naming, _options.Layout);
        book.AuthorFolder = Path.Combine(_root, ResolveDirectoryName(_root, names[0], isSeries: false));
        book.SeriesFolder = names.Count == 3
            ? Path.Combine(book.AuthorFolder, ResolveDirectoryName(book.AuthorFolder, names[1], isSeries: true))
            : null;

        var number = book.SeriesFolder is null ? null : book.Naming.SeriesSequence;
        book.BaseName = (number, _options.Layout) switch
        {
            ({ }, FolderLayout.BookNumber) => names[^1],
            ({ }, FolderLayout.BookNumberTitle) => ResolveNumberedTitle(book.Parent, number, names[^1]),
            _ => ResolveDirectoryName(book.Parent, names[^1], isSeries: false)
        };
    }

    /// <summary>
    /// <paramref name="requestedName"/>, "Book 1 - Title", or the folder in <paramref name="parentDirectory"/> with that
    /// number and the title in another spelling. Not by <see cref="ResolveDirectoryName"/>, which passes over
    /// punctuation: to it "Book 1 - 2 States" and "Book 12 - States" are one.
    /// </summary>
    private string ResolveNumberedTitle(string parentDirectory, string number, string requestedName)
    {
        var prefix = BookNaming.NumberedTitlePrefix(number);
        if (requestedName.Length <= prefix.Length)
        {
            return requestedName;
        }

        var names = _disk.Folders(parentDirectory);
        return names.Contains(requestedName, StringComparer.Ordinal)
            ? requestedName
            : names.FirstOrDefault(name =>
                name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                SameName(name[prefix.Length..], requestedName[prefix.Length..])) ?? requestedName;
    }

    /// <summary>
    /// Picks the folder name to use inside <paramref name="parentDirectory"/>, preferring a folder
    /// that already exists and means the same thing so repeat runs do not fragment a library.
    /// </summary>
    /// <param name="isSeries">A series name, which also ignores a leading "The" and a trailing "Series", "Saga"...</param>
    private string ResolveDirectoryName(string parentDirectory, string requestedName, bool isSeries)
    {
        var normalized = isSeries ? PathSanitizer.NormalizeSeriesKey(requestedName) : PathSanitizer.NormalizeComparisonKey(requestedName);
        if (normalized.Length == 0)
        {
            return requestedName;
        }

        // The kind is part of the key: "The Witcher" as a series and "Witcher" as a book normalise
        // to the same text under different rules, and must not be given each other's folder. Each
        // spelling is also remembered on its own, so the first row's spelling never decides the
        // folder of a row whose own spelling names a folder on disk.
        var sharedKey = $"{parentDirectory}\u0000{isSeries}\u0000{normalized}";
        var exactKey = PathSanitizer.NormalizeComparisonKey(requestedName);
        var spellingKey = $"{sharedKey}\u0000{exactKey}";
        if (_resolvedDirectoryNames.TryGetValue(spellingKey, out var cached))
        {
            return cached;
        }

        // The folder spelled like this name comes first, then the folder another spelling was given
        // in this run, so a new series listed under two spellings gets one folder. Only then the
        // looser series match ("Wheel of Time" for "The Wheel of Time Series"), which never takes a
        // book's own folder: "The Witcher" must not settle in the folder of a book called "Witcher". Never
        // a folder whose "(2)" the name lacks: "Dune (2)" is the second "Dune", not the folder of "Dune 2".
        // Nor does a series settle in a book's folder, spelled like it or not, while its other
        // spelling has one: a layout without series folders files the book "Dune" there, and changing
        // back would split the series "Dune", also listed as "The Dune Saga", over two folders. So would the empty folder of a
        // book "Dune", as a sort that was killed leaves it, which is only better than none.
        var named = _disk.Folders(parentDirectory)
            .Where(name => NumberedAlike(name, requestedName))
            .Order(StringComparer.Ordinal)
            .ToList();
        var emptied = named.Where(name =>
            isSeries && PathSanitizer.NormalizeSeriesKey(name) == normalized && DestinationListing.IsVacant(Path.Combine(parentDirectory, name))).ToList();
        var existingNames = named.Except(emptied).ToList();
        var spelledAlike = existingNames.Where(name => PathSanitizer.NormalizeComparisonKey(name) == exactKey).ToList();
        var resolved = spelledAlike.FirstOrDefault(name => !(isSeries && IsFolderOfABook(parentDirectory, name)))
            ?? _resolvedDirectoryNames.GetValueOrDefault(sharedKey)
            ?? existingNames.FirstOrDefault(name =>
                isSeries && PathSanitizer.NormalizeSeriesKey(name) == normalized && !IsBookFolder(Path.Combine(parentDirectory, name)))
            ?? spelledAlike.FirstOrDefault()
            ?? emptied.OrderByDescending(name => PathSanitizer.NormalizeComparisonKey(name) == exactKey).FirstOrDefault()
            ?? NewDirectoryName(parentDirectory, requestedName, exactKey);

        if (isSeries)
        {
            resolved = UnheldFolderName(parentDirectory, resolved);
        }

        _resolvedDirectoryNames.TryAdd(sharedKey, resolved);
        _resolvedDirectoryNames[spellingKey] = resolved;
        return resolved;
    }

    /// <summary>
    /// The spelling of a name that no folder has yet: one for a series and a book alike, or the book "Mr. Mercedes" would lie beside the
    /// series "Mr Mercedes", and once either is on the disk both would be taken for that one, and the book would move. It is that of a
    /// "Mr. Mercedes (2)" on the disk, or else of the first listed.
    /// </summary>
    private string NewDirectoryName(string parentDirectory, string requestedName, string exactKey)
    {
        if (WithoutSuffix(requestedName) is not null)
        {
            return requestedName;
        }

        var key = $"{parentDirectory}\u0000{exactKey}";
        if (!_newDirectoryNames.TryGetValue(key, out var name))
        {
            _newDirectoryNames[key] = name = _disk.Folders(parentDirectory)
                .Select(WithoutSuffix)
                .FirstOrDefault(plain => plain is not null && PathSanitizer.NormalizeComparisonKey(plain) == exactKey) ?? requestedName;
        }

        return name;
    }

    /// <summary>
    /// Whether a folder is that of a book named like it: "Dune" with a "Dune.m4b" in it. Also when it is not on record, as one is not that a sort
    /// was killed over moving the book to. An older version left the books of the series "Dune" loose in there under their own names.
    /// </summary>
    private bool IsFolderOfABook(string parent, string name) => LooksLikeBookFolder(parent, name) && !HoldsBookFolders(Path.Combine(parent, name));

    /// <summary>
    /// <paramref name="name"/>, or else the first "name (2)"... that is not another book's folder, when
    /// <paramref name="name"/> is the folder of a book on record that this run leaves where it is (see
    /// <see cref="_heldFolders"/>). A series filed in it would lie beside that book's audio, and library
    /// tools would read the whole folder as that one book. A book this run sorts moves out of the way instead.
    /// </summary>
    private string UnheldFolderName(string parentDirectory, string name)
    {
        return Enumerable.Range(1, MaxDisambiguationAttempts)
            .Select(attempt => (Attempt: attempt, Folder: _disk.Spelled(parentDirectory, name + Suffix(attempt))))
            .Where(candidate => !_heldFolders.Contains(candidate.Folder) && (candidate.Attempt == 1 || !IsBookFolder(candidate.Folder)))
            .Select(candidate => Path.GetFileName(candidate.Folder))
            .FirstOrDefault() ?? name;
    }

    /// <summary>"", " (2)", " (3)"...: what tells apart the folders of books that share a name.</summary>
    private static string Suffix(int attempt) => attempt == 1 ? string.Empty : $" ({attempt})";

    /// <summary><paramref name="name"/> without the <see cref="Suffix"/> it has, or null when it has none.</summary>
    private static string? WithoutSuffix(string name)
    {
        var match = SuffixPattern.Match(name);
        return match.Success ? match.Groups["name"].Value : null;
    }

    /// <summary>
    /// A repeat, and a book missing from the source, end up with no folder and nothing to write: the
    /// sort counts a repeat as up to date, as its first listing copies it, unless that is missing too. A book is its audio, so a
    /// missing book's PDF is not copied on its own either: that would report it sorted and give library
    /// tools a book folder with nothing to play.
    /// </summary>
    private static PlannedCopy ToPlannedCopy(Book book) => new()
    {
        Book = book.Row,
        Title = book.Title,
        BookId = book.Id,
        IsMissingFromSource = (book.RepeatOf ?? book).AudioSource is null,
        TargetDirectory = book.Folder,
        AudioSource = book.AudioDestination is null ? null : book.AudioSource,
        AudioDestination = book.AudioDestination,
        AudioMoveFrom = book.AudioMoveFrom,
        PdfSource = book.PdfDestination is null ? null : book.PdfSource,
        PdfDestination = book.PdfDestination,
        PdfMoveFrom = book.PdfMoveFrom,
        CoverSource = book.CoverSource,
        CoverDestination = book.CoverDestination,
        CoverMoveFrom = book.CoverMoveFrom,
        Details = book.Details,
        DetailsDestination = book.DetailsDestination,
        DetailsMoveFrom = book.DetailsMoveFrom,
        OtherMoves = book.OtherMoves,
        WaitsForFolder = book.WaitsForFolder,
        WaitsForFiles = book.Predecessor is { Record: { } left } ? left.Files.Select(name => Path.Combine(left.Folder, name)).ToList() : [],
        Turn = book.Turn,
        Warning = book.Warnings.Count > 0 ? string.Join("; ", book.Warnings) : null
    };

    /// <summary>"We Are Legion (We Are Bob) — Dennis E. Taylor": how a person would name the book.</summary>
    private static string BuildTitle(OpenAudible book, BookSortPlan plan)
    {
        var title = string.IsNullOrWhiteSpace(book.Title) ? plan.FileStem : book.Title.Trim();
        return $"{title} — {plan.Author}";
    }
}
