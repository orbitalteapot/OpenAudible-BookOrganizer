using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>
/// The choices a person makes in the app. The one copy of them: manual and automatic runs both read
/// these, so the Sort page and the schedule can never disagree about what a sort does.
///
/// A choice the server's environment has a default for is null until a person makes it, so that the
/// environment keeps deciding (and can still be changed) until then;
/// <see cref="SettingsService.Effective"/> always fills them in.
/// </summary>
public sealed record AppSettings
{
    public string? CsvPath { get; init; }
    public string? SourcePath { get; init; }
    public string? DestinationPath { get; init; }

    /// <summary>How folders are named. FOLDER_LAYOUT decides until one is picked.</summary>
    public FolderLayout? FolderLayout { get; init; }

    /// <summary>The update check. COMPARISON_MODE decides until one is picked.</summary>
    public FileComparisonMode? ComparisonMode { get; init; }

    public CopySpeed CopySpeed { get; init; } = CopySpeed.Normal;

    /// <summary>Copy each book's cover beside it. COPY_COVERS decides until it is switched on the page.</summary>
    public bool? CopyCovers { get; init; }

    /// <summary>Write each book's details beside it. WRITE_DETAILS decides until it is switched on the page.</summary>
    public bool? WriteDetails { get; init; }

    /// <summary>When books are sorted on their own.</summary>
    public SchedulePlan Schedule { get; init; } = new();

    /// <summary>Look for new releases of the app (see <see cref="UpdateService"/>).</summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Desktop only: stay in the tray when the window is closed, so automatic sorts keep happening.</summary>
    public bool KeepRunningInBackground { get; init; }

    /// <summary>Desktop only: start hidden in the tray when the user signs in.</summary>
    public bool OpenAtLogin { get; init; }
}

/// <summary>
/// A change to some of the settings, as sent by PUT /api/settings. A property left out of the body
/// is left alone. For the paths an empty string clears them; null means "not sent".
/// </summary>
public sealed record AppSettingsPatch
{
    public string? CsvPath { get; init; }
    public string? SourcePath { get; init; }
    public string? DestinationPath { get; init; }

    /// <summary>"bookNumber", "bookNumberTitle", "seriesTitle" or "authorTitle".</summary>
    public string? FolderLayout { get; init; }

    /// <summary>"quick" or "full".</summary>
    public string? ComparisonMode { get; init; }

    /// <summary>"normal" or "gentle".</summary>
    public string? CopySpeed { get; init; }

    public bool? CopyCovers { get; init; }
    public bool? WriteDetails { get; init; }
    public SchedulePatch? Schedule { get; init; }
    public bool? CheckForUpdates { get; init; }
    public bool? KeepRunningInBackground { get; init; }
    public bool? OpenAtLogin { get; init; }

    /// <summary>
    /// What was sent that is not a setting. Ignored, but for <see cref="IsFromVersion3"/>.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    /// <summary>
    /// The page of version 3 sent this: "scheduleIntervalMinutes" was its automatic sorting, null for off. That
    /// version let browsers keep its page, so one can still be open, or come back from the browser's store, after
    /// the update. Answered as saved, a change made there would be lost without a word.
    /// </summary>
    [JsonIgnore]
    public bool IsFromVersion3 =>
        Unknown?.Keys.Contains("scheduleIntervalMinutes", StringComparer.OrdinalIgnoreCase) == true;
}

/// <summary>Why a settings change was refused, worded for the user.</summary>
/// <param name="Field">The setting at fault, as named on the wire ("csvPath"), or null when it is not one field.</param>
/// <param name="Code">
/// What is wrong with a path, as a start's refusal names it ("destinationMissing"), so the page can
/// tell an error the folder turning up answers from one it does not. Null for anything else.
/// </param>
public sealed record SettingsError(string Message, string? Field, string? Code = null);

/// <summary>The history automatic sorting keeps. Its condition lives in <see cref="AppSettings.Schedule"/>.</summary>
public sealed record ScheduleState
{
    /// <summary>
    /// When the schedule in force was set. Only what happens after it counts, so choosing a schedule
    /// never starts a sort by itself.
    /// </summary>
    public DateTime? ArmedAtUtc { get; init; }

    /// <summary>
    /// The schedule <see cref="ArmedAtUtc"/> is about (see <see cref="SchedulePlan.Condition"/>), so that
    /// one the environment changed while the app was closed is told from one it did not.
    /// </summary>
    public string? ArmedCondition { get; init; }

    /// <summary>When the last automatic run under this schedule was tried, whether or not it worked.</summary>
    public DateTime? LastAttemptUtc { get; init; }

    /// <summary>
    /// When the last run that sorted the library started, whoever started it, or when it ended if
    /// regular times came meanwhile (see <see cref="SortSchedule.CountsAsUtc"/>). An automatic run a person
    /// canceled counts as well: they chose to go without that one.
    /// </summary>
    public DateTime? LastSuccessUtc { get; init; }

    /// <summary>
    /// The daily or weekly time that is being waited for, as worked out in the time zone there was at the last
    /// look. Kept so that a time that was missed can be told from one that another time zone, set since, puts in
    /// the past. Null when unknown: then the times are taken to have been in the present zone all along.
    /// </summary>
    public DateTime? WaitingForUtc { get; init; }

    /// <summary>How the last automatic run went.</summary>
    public RunRecord? LastRun { get; init; }

    /// <summary>
    /// What the export and the source folder held at the last run that got to the end, or when the schedule was set.
    /// Only kept while books are sorted when new ones arrive (see <see cref="LibraryWatch"/>).
    /// </summary>
    public LibraryFingerprint? Baseline { get; init; }

    /// <summary>
    /// How many automatic sorts in a row have left the same new books unsorted, or null when none are left.
    /// Those are no longer new, but still to be sorted: they are tried again, less and less often, as a file
    /// that is damaged will not have mended itself. A try that did not get as far as the books is not counted.
    /// </summary>
    public int? UnsortedTries { get; init; }

    /// <summary>
    /// A digest of the books <see cref="UnsortedTries"/> is about, to tell whether the same ones failed again. Not
    /// left to the history, which a person can clear and other runs come in between of.
    /// </summary>
    public string? UnsortedBooks { get; init; }

    /// <summary>
    /// The destination a finished sort last left its manifest in. Automatic sorts refuse it once the
    /// manifest is gone (see <see cref="AudioFileSorter.LibraryManifest.FileName"/>); a folder
    /// never marked, such as one chosen since, is sorted into as it is.
    /// </summary>
    public string? MarkedDestinationPath { get; init; }
}

/// <summary>
/// A finished run, kept as numbers rather than a sentence so the page words it the same way it
/// words a run it watched.
/// </summary>
public sealed record RunRecord(
    DateTime? StartedUtc,
    DateTime? FinishedUtc,
    RunTrigger? Trigger,
    SortCounts Counts,
    int ProblemCount,
    bool IsCanceled,
    string? Error,
    string? ErrorCode)
{
    /// <summary>It ran to the end, but some books could not be sorted.</summary>
    [JsonIgnore]
    public bool LeftBooksUnsorted => Error is null && !IsCanceled && Counts.Failed > 0;

    public static RunRecord From(RunStatus status)
    {
        return new RunRecord(
            status.StartedUtc,
            status.FinishedUtc,
            status.Trigger,
            status.Counts,
            status.ProblemCount,
            status.IsCanceled,
            status.Error,
            status.ErrorCode);
    }
}
