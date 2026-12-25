using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>What the settings file holds.</summary>
public sealed record SavedState(AppSettings Settings, ScheduleState Schedule);

/// <summary>
/// Keeps the settings and the schedule history in one JSON file, so they survive a restart:
/// <c>{ "version": 1, "settings": {...}, "schedule": {...} }</c>. With no path it keeps nothing. What is
/// remembered of each file in the source folder (see <see cref="FileMarks"/>) is in one beside it, which is
/// only written when that changes. Losing it costs one sort too many at most.
///
/// A file that cannot be read or written is logged rather than allowed to stop the app, and a value
/// in it that makes no sense falls back to its default on its own, so one bad entry (a hand edit, a
/// newer version's value) does not throw away the rest. A file that cannot be read at all is moved
/// aside before anything saves the defaults over it (see <see cref="SetAsideUnreadableFile"/>).
/// </summary>
/// <param name="readOnly">
/// Only look at the file: neither save to it nor move it aside. For a one-off command that uses the
/// settings of a server which may be running, and owns them.
/// </param>
public sealed class SettingsStore(string? path, ILogger<SettingsStore> logger, bool readOnly = false)
{
    private const int FileVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>For the parts read as a whole: one with something missing counts as unreadable, not as half there.</summary>
    private static readonly JsonSerializerOptions CompleteOnly = new(JsonOptions)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly string? _path = string.IsNullOrWhiteSpace(path) ? null : path;

    /// <summary>Named after the settings file, so that whoever removes that and what goes with it finds this one.</summary>
    private string MarksPath => _path + ".watched";

    /// <summary>What <see cref="MarksPath"/> holds.</summary>
    private FileMarks? _savedMarks;

    /// <summary>The file could not be read and could not be moved aside, so it must not be saved over.</summary>
    private bool _keepUnreadableFile;

    /// <summary>
    /// What happened to a settings file that could not be read at startup, worded for the user, or
    /// null when it was read (or there was none).
    /// </summary>
    public string? LoadWarning { get; private set; }

    /// <summary>The saved state, with the defaults for anything the file does not hold, or holds wrongly.</summary>
    public SavedState Load()
    {
        var defaults = new AppSettings();
        var empty = new SavedState(defaults, new ScheduleState());
        if (_path is null || (!File.Exists(_path) && !SortPathValidator.IsClosed(_path)))
        {
            return empty;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            var root = document.RootElement;

            // "null", "[]" or a bare string parse fine, but have no settings to look up one at a
            // time; nor does a "settings" entry that is not an object.
            var settings = default(JsonElement);
            var hasSettings = root.ValueKind == JsonValueKind.Object && TryGetValue(root, "settings", out settings);
            if (root.ValueKind != JsonValueKind.Object || (hasSettings && settings.ValueKind != JsonValueKind.Object))
            {
                logger.LogWarning(
                    "The settings file at {Path} does not hold settings ({Kind}); starting with the default settings",
                    _path, hasSettings ? settings.ValueKind : root.ValueKind);
                SetAsideUnreadableFile();
                return empty;
            }

            return new SavedState(
                hasSettings ? ReadSettings(settings, defaults) : defaults,
                TryGetValue(root, "schedule", out var schedule) ? ReadSchedule(schedule) : new ScheduleState());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Could not read the settings file at {Path}; starting with the default settings", _path);
            SetAsideUnreadableFile();
            return empty;
        }
    }

    /// <summary>
    /// Keeps a settings file that could not be read out of the way of the next save, which would
    /// otherwise write the defaults over every path and choice in it, lost to one hand-edited comma
    /// or a disk that was busy at startup. When it cannot even be moved, it is left where it is and
    /// saving is refused instead.
    /// </summary>
    private void SetAsideUnreadableFile()
    {
        if (readOnly)
        {
            LoadWarning = $"The saved settings in {_path} could not be read, so the defaults are used.";
            return;
        }

        var keptPath = $"{_path}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(_path!, keptPath);
            logger.LogWarning("Kept the unreadable settings file as {KeptPath}", keptPath);
            LoadWarning =
                $"The saved settings could not be read, so the app started with the default settings. The old file was kept as {keptPath}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not move the unreadable settings file at {Path} aside; it will not be saved over", _path);
            _keepUnreadableFile = true;
            LoadWarning =
                $"The saved settings in {_path} could not be read, so the app is using the default settings and will not save over that file. Fix or remove it, then restart the app.";
        }
    }

    /// <summary>Saves atomically (see <see cref="AtomicFile.Write"/>).</summary>
    /// <param name="error">Why it could not be saved (the system's reason, which names the file); null when it was.</param>
    public bool TrySave(SavedState state, out string? error)
    {
        error = null;
        if (_path is null || readOnly)
        {
            return true;
        }

        if (_keepUnreadableFile)
        {
            error = $"{_path} could not be read when the app started, and is left as it is so nothing in it is lost";
            return false;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);

            var file = new { version = FileVersion, settings = StoredSettings.From(state.Settings), schedule = state.Schedule };
            AtomicFile.Write(_path, stream => JsonSerializer.Serialize(stream, file, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the settings to {Path}", _path);

            // The system's reason names the file; the person also needs to know which folder to fix.
            error = $"{ex.Message.TrimEnd('.')}. Check that the folder {Path.GetDirectoryName(Path.GetFullPath(_path))} can be written.";
            return false;
        }

        SaveMarks(state.Schedule.Baseline);
        return true;
    }

    /// <summary>The marks, with the digests of the fingerprint they are about, so they are never taken for another one's.</summary>
    private sealed record StoredMarks(string Files, string? Images, FileMarks Marks);

    private void SaveMarks(LibraryFingerprint? baseline)
    {
        if (baseline?.Marks is not { } marks || ReferenceEquals(marks, _savedMarks))
        {
            return;
        }

        try
        {
            AtomicFile.Write(
                MarksPath, stream => JsonSerializer.Serialize(stream, new StoredMarks(baseline.Files, baseline.Images, marks), JsonSerializerOptions.Web));
            _savedMarks = marks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save which files were seen to {Path}", MarksPath);
        }
    }

    private LibraryFingerprint? WithMarks(LibraryFingerprint? baseline)
    {
        if (baseline is null || !File.Exists(MarksPath))
        {
            return baseline;
        }

        try
        {
            using var stream = File.OpenRead(MarksPath);
            var stored = JsonSerializer.Deserialize<StoredMarks>(stream, CompleteOnly);
            if (stored is null || stored.Files != baseline.Files || stored.Images != baseline.Images)
            {
                return baseline;
            }

            _savedMarks = stored.Marks;
            return baseline with { Marks = stored.Marks };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Could not read which files were seen from {Path}", MarksPath);
            return baseline;
        }
    }

    /// <summary>
    /// Reads each setting on its own, so one of the wrong kind (a switch saved as "true", an interval
    /// saved as 1440.0) falls back to its default without taking the paths and every other choice
    /// with it.
    /// </summary>
    private AppSettings ReadSettings(JsonElement element, AppSettings defaults)
    {
        FileComparisonMode? comparisonMode = null;
        var comparisonText = ReadString(element, "comparisonMode");
        if (comparisonText is not null)
        {
            if (SortOptions.TryParseComparisonMode(comparisonText, out var parsed))
            {
                comparisonMode = parsed;
            }
            else
            {
                Ignored("comparisonMode", comparisonText);
            }
        }

        FolderLayout? folderLayout = null;
        var layoutText = ReadString(element, "folderLayout");
        if (layoutText is not null)
        {
            if (SortOptions.TryParseFolderLayout(layoutText, out var parsed))
            {
                folderLayout = parsed;
            }
            else
            {
                Ignored("folderLayout", layoutText);
            }
        }

        var copySpeedText = ReadString(element, "copySpeed");
        if (!SortOptions.TryParseCopySpeed(copySpeedText, out var copySpeed))
        {
            Ignored("copySpeed", copySpeedText);
        }

        return new AppSettings
        {
            CsvPath = ReadString(element, "csvPath"),
            SourcePath = ReadString(element, "sourcePath"),
            DestinationPath = ReadString(element, "destinationPath"),
            FolderLayout = folderLayout,
            ComparisonMode = comparisonMode,
            CopySpeed = copySpeed,
            CopyCovers = ReadBool(element, "copyCovers"),
            WriteDetails = ReadBool(element, "writeDetails"),
            Schedule = ReadPlan(element),
            CheckForUpdates = ReadBool(element, "checkForUpdates") ?? defaults.CheckForUpdates,
            KeepRunningInBackground = ReadBool(element, "keepRunningInBackground") ?? defaults.KeepRunningInBackground,
            OpenAtLogin = ReadBool(element, "openAtLogin") ?? defaults.OpenAtLogin
        };
    }

    /// <summary>
    /// When to sort. Files written before there was more than an interval only hold that, under its own
    /// name; one there means automatic sorting was on.
    /// </summary>
    private SchedulePlan ReadPlan(JsonElement settings)
    {
        var plan = new SchedulePlan();
        if (!TryGetValue(settings, "schedule", out var saved))
        {
            return ReadInterval(settings, "scheduleIntervalMinutes") is { } minutes
                ? plan with { Mode = ScheduleMode.Interval, IntervalMinutes = minutes }
                : plan;
        }

        if (saved.ValueKind != JsonValueKind.Object)
        {
            Ignored("schedule", saved.GetRawText());
            return plan;
        }

        return new SchedulePlan
        {
            Mode = ReadText(saved, "mode", SortSchedule.TryParseMode, plan.Mode),
            IntervalMinutes = ReadInterval(saved, "intervalMinutes") ?? plan.IntervalMinutes,
            Time = ReadText(saved, "time", SortSchedule.TryParseTime, plan.Time),
            Day = ReadText(saved, "day", SortSchedule.TryParseDay, plan.Day)
        };
    }

    private int? ReadInterval(JsonElement parent, string name)
    {
        var interval = ReadInt(parent, name);
        if (interval is null || SortSchedule.IsValidInterval(interval.Value))
        {
            return interval;
        }

        Ignored(name, interval.ToString());
        return null;
    }

    private delegate bool TryParse<T>(string? value, out T result);

    private T ReadText<T>(JsonElement parent, string name, TryParse<T> parse, T fallback)
    {
        var text = ReadString(parent, name);
        if (text is null)
        {
            return fallback;
        }

        if (parse(text, out var result))
        {
            return result;
        }

        Ignored(name, text);
        return fallback;
    }

    /// <summary>
    /// Reads each part of the history on its own: a last run this version cannot read (a newer
    /// version's trigger, say) is dropped, but the times are kept, since losing them would put off the
    /// next automatic sort by a whole interval.
    /// </summary>
    private ScheduleState ReadSchedule(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            Ignored("schedule", element.GetRawText());
            return new ScheduleState();
        }

        return new ScheduleState
        {
            // What it was called when an interval was the only schedule there was.
            ArmedAtUtc = ReadTime(element, "armedAtUtc") ?? ReadTime(element, "enabledAtUtc"),
            ArmedCondition = ReadString(element, "armedCondition"),
            LastAttemptUtc = ReadTime(element, "lastAttemptUtc"),
            LastSuccessUtc = ReadTime(element, "lastSuccessUtc"),
            WaitingForUtc = ReadTime(element, "waitingForUtc"),
            LastRun = ReadObject<RunRecord>(element, "lastRun"),
            Baseline = WithMarks(ReadObject<LibraryFingerprint>(element, "baseline")),
            UnsortedTries = ReadInt(element, "unsortedTries"),
            UnsortedBooks = ReadString(element, "unsortedBooks"),
            MarkedDestinationPath = ReadString(element, "markedDestinationPath")
        };
    }

    private T? ReadObject<T>(JsonElement parent, string name) where T : class
    {
        if (!TryGetValue(parent, name, out var value))
        {
            return null;
        }

        try
        {
            return value.Deserialize<T>(CompleteOnly);
        }
        catch (JsonException)
        {
            Ignored(name, value.GetRawText());
            return null;
        }
    }

    private string? ReadString(JsonElement parent, string name)
    {
        return Read(parent, name, value => value.ValueKind == JsonValueKind.String ? value.GetString() : null);
    }

    private bool? ReadBool(JsonElement parent, string name)
    {
        return Read(parent, name, value => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : (bool?)null);
    }

    private int? ReadInt(JsonElement parent, string name)
    {
        return Read(parent, name, value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : (int?)null);
    }

    private DateTime? ReadTime(JsonElement parent, string name)
    {
        return Read(parent, name, value => value.ValueKind == JsonValueKind.String ? ToUtc(value) : null);

        // Written in UTC. One without an offset is taken to be that too, and one no clock shows is not worked
        // with: a year 1 or 9999 has no day before or after it. A computer without a battery for its clock
        // does start in 1970.
        static DateTime? ToUtc(JsonElement value)
        {
            if (!value.TryGetDateTime(out var written) || !value.TryGetDateTimeOffset(out var moment))
            {
                return null;
            }

            var time = written.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(written, DateTimeKind.Utc) : moment.UtcDateTime;
            return time.Year is >= 1970 and < 9999 ? time : null;
        }
    }

    /// <summary>
    /// The value of one saved property, or null when it is missing or null. A value
    /// <paramref name="convert"/> cannot use (another kind, or out of range) is logged and read as
    /// null, so it falls back to its default.
    /// </summary>
    private T? Read<T>(JsonElement parent, string name, Func<JsonElement, T?> convert)
    {
        if (!TryGetValue(parent, name, out var value))
        {
            return default;
        }

        var result = convert(value);
        if (result is null)
        {
            Ignored(name, value.GetRawText());
        }

        return result;
    }

    /// <summary>
    /// Finds a property whatever its case, as the serializer's web defaults do, so a hand edit that
    /// writes "SourcePath" still counts. Null counts as missing.
    /// </summary>
    private static bool TryGetValue(JsonElement parent, string name, out JsonElement value)
    {
        foreach (var property in parent.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind != JsonValueKind.Null)
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private void Ignored(string setting, string? value)
    {
        logger.LogWarning("Ignoring the saved {Setting} \"{Value}\" in {Path}; using the default", setting, value, _path);
    }

    /// <summary>
    /// The settings as written to the file. The choices are kept as their wire spelling ("full",
    /// "gentle") and parsed on the way back in (see <see cref="ReadSettings"/>), so an unknown value
    /// is caught by the same rules the API applies.
    /// </summary>
    private sealed record StoredSettings(
        string? CsvPath,
        string? SourcePath,
        string? DestinationPath,
        string? FolderLayout,
        string? ComparisonMode,
        string? CopySpeed,
        bool? CopyCovers,
        bool? WriteDetails,
        ScheduleSettings Schedule,
        bool CheckForUpdates,
        bool KeepRunningInBackground,
        bool OpenAtLogin)
    {
        public static StoredSettings From(AppSettings settings)
        {
            return new StoredSettings(
                settings.CsvPath,
                settings.SourcePath,
                settings.DestinationPath,
                settings.FolderLayout is { } layout ? SortOptions.ToWireValue(layout) : null,
                settings.ComparisonMode is { } mode ? SortOptions.ToWireValue(mode) : null,
                SortOptions.ToWireValue(settings.CopySpeed),
                settings.CopyCovers,
                settings.WriteDetails,
                ScheduleSettings.From(settings.Schedule),
                settings.CheckForUpdates,
                settings.KeepRunningInBackground,
                settings.OpenAtLogin);
        }
    }
}
