using System.Net;
using System.Text.RegularExpressions;
using AudioFileSorter;
using AudioFileSorter.Model;

namespace ManagerApi.Services;

/// <summary>
/// Everything the server takes from its environment, read once at startup. Nothing else reads
/// environment variables, so what the startup log says is what the server does.
/// </summary>
public sealed record ServerConfig
{
    public const string CsvPathVariable = "CSV_PATH";
    public const string SourcePathVariable = "SOURCE_PATH";
    public const string DestinationPathVariable = "DESTINATION_PATH";
    public const string IntervalVariable = "SORT_INTERVAL";
    public const string PlanVariable = "SORT_SCHEDULE";
    public const string UpdatesVariable = "CHECK_FOR_UPDATES";
    public const string AllowedHostsVariable = "ALLOWED_HOSTS";

    /// <summary>
    /// Loopback by default: the desktop app's backend is an unauthenticated file API and must not be
    /// reachable from the rest of the network. The container sets 0.0.0.0 explicitly.
    /// </summary>
    public const string DefaultBindUrl = "http://127.0.0.1:5123";

    public const string DefaultUsername = "admin";

    /// <summary>CSV_PATH, or null when unset.</summary>
    public string? CsvPath { get; init; }

    /// <summary>SOURCE_PATH, or null when unset.</summary>
    public string? SourcePath { get; init; }

    /// <summary>DESTINATION_PATH, or null when unset.</summary>
    public string? DestinationPath { get; init; }

    /// <summary>
    /// The options of "serve" that gave the paths which did not come from the environment, so that messages
    /// name what has to be changed (see <see cref="SettingFor"/>).
    /// </summary>
    public IReadOnlyDictionary<SortPathField, string> PathOptions { get; init; } = new Dictionary<SortPathField, string>();

    /// <summary>COMPARISON_MODE: the update check used until one is saved from the Sort page.</summary>
    public FileComparisonMode DefaultComparisonMode { get; init; } = SortOptions.Default.ComparisonMode;

    /// <summary>FOLDER_LAYOUT: how folders are named until a layout is saved from the Sort page.</summary>
    public FolderLayout DefaultFolderLayout { get; init; } = SortOptions.Default.Layout;

    /// <summary>COPY_COVERS: whether covers are copied until the Sort page says.</summary>
    public bool DefaultCopyCovers { get; init; } = SortOptions.Default.CopyCovers;

    /// <summary>WRITE_DETAILS: whether details files are written until the Sort page says.</summary>
    public bool DefaultWriteDetails { get; init; } = SortOptions.Default.WriteDetails;

    /// <summary>OABO_MAX_PARALLELISM: books copied at once when the copy speed is Normal.</summary>
    public int NormalParallelism { get; init; } = SortOptions.DefaultParallelism;

    /// <summary>
    /// When to sort, from SORT_SCHEDULE or SORT_INTERVAL. Null when neither sets it, or not readably:
    /// the Automation page then decides, rather than a mistyped value silently fixing it to something.
    /// </summary>
    public SchedulePlan? Schedule { get; init; }

    /// <summary>The variable <see cref="Schedule"/> came from, for messages about it.</summary>
    public string ScheduleVariable { get; init; } = PlanVariable;

    /// <summary>CHECK_FOR_UPDATES, or null to leave it to the page.</summary>
    public bool? CheckForUpdates { get; init; }

    /// <summary>OABO_EDITION, or what the build makes it.</summary>
    public AppEdition Edition { get; init; } = AppInfo.BuiltAs;

    /// <summary>OABO_USERNAME: who may sign in when a password is set.</summary>
    public string Username { get; init; } = DefaultUsername;

    /// <summary>OABO_PASSWORD, or null to answer everyone (see <see cref="PasswordGate"/>). Never logged.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// ALLOWED_HOSTS: the names the server is opened by, besides localhost and any IP address, or null when it
    /// is unset (see <see cref="LocalRequestGuard.IsKnownName"/>).
    /// </summary>
    public IReadOnlyList<string>? AllowedHosts { get; init; }

    /// <summary>WEBHOOK_URL: told about finished sorts (see <see cref="WebhookNotifier"/>). May hold a secret, so only its host is logged.</summary>
    public Uri? WebhookUrl { get; init; }

    /// <summary>WEBHOOK_ON: which sorts <see cref="WebhookUrl"/> is told about.</summary>
    public WebhookTrigger WebhookOn { get; init; } = WebhookTrigger.Changes;

    /// <summary>OABO_SETTINGS_PATH, or null to keep settings in memory only.</summary>
    public string? SettingsPath { get; init; }

    /// <summary>Where the history of finished sorts is kept: beside the settings, and like them in memory only when there is no file.</summary>
    public string? HistoryPath =>
        SettingsPath is null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(SettingsPath))!, "history.json");

    /// <summary>ASPNETCORE_URLS, or <see cref="DefaultBindUrl"/>.</summary>
    public string BindUrl { get; init; } = DefaultBindUrl;

    /// <summary>
    /// OABO_PARENT_PID: the desktop app that started this backend, which stops when that app is gone
    /// (see <see cref="ParentProcessWatch"/>). Null for a backend nobody started, such as the container.
    /// </summary>
    public int? ParentProcessId { get; init; }

    /// <summary>Environment values that were ignored, worded for the person who set them.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>
    /// Where the volume mapped into the container that a folder lies on is mounted, or null when the
    /// folder is on the image's own disk (see <see cref="MappedVolumeOf"/>). Replaced in tests, which
    /// do not run in a container.
    /// </summary>
    internal Func<string, string?> MountPointOf { get; init; } = MappedVolumeOf;

    /// <summary>
    /// Setting any of the three paths fixes all of them: a container mounts its volumes where its
    /// variables say, and a path picked in the page would point somewhere the container cannot see.
    /// </summary>
    public bool PathsLocked => CsvPath is not null || SourcePath is not null || DestinationPath is not null;

    /// <summary>The server's environment decides when to sort, so the page only shows it.</summary>
    public bool ScheduleLocked => Schedule is not null;

    /// <summary>
    /// Every address it listens on is this computer's own: the desktop app's backend. Only that one
    /// can tell by itself which Host names and origins are its own (see <see cref="LocalRequestGuard"/>);
    /// the container is reached by whatever name the network gives it.
    /// </summary>
    public bool IsLoopbackOnly => BindUrl
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .All(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    (uri.IsLoopback || IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address)));

    /// <summary>
    /// <paramref name="problem"/>, worded for where it has to be fixed. In Docker, a path the environment sets is
    /// a container mount, so "Is the drive connected?" would send its admin looking for a USB drive
    /// when the fix is the variable or the volume mapping. The one wording for a server-set path that
    /// is missing, wherever the problem is shown: a refused start or save, a failed automatic run, why
    /// automatic sorting cannot run, or the path's own status on the page (<see cref="PathMessages"/>).
    /// A program installed on the computer itself has no container around it, so there the plain message is right.
    /// </summary>
    public SortPathProblem Explain(SortPathProblem problem)
    {
        if (!PathsLocked)
        {
            return problem;
        }

        var variable = SettingFor(problem.Field);
        if (Edition != AppEdition.Docker && problem.Code != SortPathProblemCode.NotSet)
        {
            return problem with { Message = $"{problem.Message.TrimEnd('.')} (set by {variable})." };
        }

        var message = (problem.Code, problem.Field) switch
        {
            (SortPathProblemCode.NotSet, _) => $"{variable} is not set.",
            (SortPathProblemCode.NotFound, SortPathField.Csv) =>
                $"The library export {CsvPath} was not found inside the container. Check that the folder holding it is mapped, and that {variable} names the file.",
            // An empty source folder made on the host would not help: every book would be "Not found".
            (SortPathProblemCode.NotFound or SortPathProblemCode.DestinationMissing, SortPathField.Source) =>
                MissingMount("source", SourcePath!, variable),
            (SortPathProblemCode.NotFound or SortPathProblemCode.DestinationMissing, SortPathField.Destination) =>
                MissingFolder("destination", DestinationPath!, variable),
            (SortPathProblemCode.NotReadable, _) =>
                $"{problem.Message}. Set PUID and PGID to a user and group who may open it on the host.",
            _ => problem.Message
        };

        return problem with { Message = message };
    }

    /// <summary>
    /// A server-set folder that is not there. When the folder it sits in is on a mapped volume, the
    /// mapping works and only the folder itself is missing, such as an "Audiobooks" subfolder of the
    /// mount nobody has made yet. Sending that admin to check a mapping that is fine leaves them
    /// stuck, with no Create folder button to press. A parent that merely exists proves nothing: the
    /// image already has /mnt, /media, /srv, /opt and /home, and nothing is mapped to them.
    ///
    /// A parent that is a plain folder inside the mapped one, rather than the mount itself, is most
    /// likely where the host mounts a drive or share, as with /mnt bound to /destination and the
    /// NAS at /mnt/nas: while the NAS is down that is an empty folder on the host's system disk, and
    /// a library created in it would fill that disk and vanish under the NAS once it is back.
    /// </summary>
    private string MissingFolder(string noun, string path, string variable)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        var parent = Path.GetDirectoryName(trimmed);
        var mountPoint = !string.IsNullOrEmpty(parent) && Directory.Exists(parent) ? MountPointOf(parent) : null;

        if (mountPoint is null)
        {
            return MissingMount(noun, path, variable);
        }

        return mountPoint == Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent!))
            ? $"The folder {name} does not exist inside {parent}. Create it on the host (in the folder mapped to {parent}), then try again."
            : $"The folder {name} does not exist inside {parent}. If a drive or share is meant to be mounted there on the host, " +
              "it is probably not mounted right now: mount it, then try again. Otherwise create " +
              $"{Path.GetRelativePath(mountPoint, Path.GetFullPath(trimmed))} on the host, inside the folder mapped to {mountPoint}.";
    }

    private static string MissingMount(string noun, string path, string variable)
    {
        return $"The {noun} folder {path} was not found inside the container. Check the volume mapping for {variable}.";
    }

    /// <summary>
    /// The innermost mount other than the container's root file system that <paramref name="folder"/>
    /// is on (a volume or bind mount, as listed in /proc/self/mountinfo), or null when there is none.
    /// Null where that cannot be read, which keeps the advice to check the mapping.
    /// </summary>
    private static string? MappedVolumeOf(string folder)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines("/proc/self/mountinfo");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return lines
            .Select(line => line.Split(' '))
            .Where(fields => fields.Length > 4)
            // The mount point, with spaces and other awkward characters written as octal escapes.
            .Select(fields => Regex.Replace(
                fields[4], @"\\([0-7]{3})", match => ((char)Convert.ToInt32(match.Groups[1].Value, 8)).ToString()))
            .Where(mountPoint => mountPoint != "/" &&
                                 (full == mountPoint || full.StartsWith(mountPoint + "/", StringComparison.Ordinal)))
            .MaxBy(mountPoint => mountPoint.Length);
    }

    /// <summary>The variable that fixes <paramref name="field"/>, for messages that tell the user where to change it.</summary>
    public static string VariableFor(SortPathField field) => field switch
    {
        SortPathField.Csv => CsvPathVariable,
        SortPathField.Source => SourcePathVariable,
        _ => DestinationPathVariable
    };

    /// <summary>What fixes <paramref name="field"/> on this server: an option it was started with, or the variable.</summary>
    public string SettingFor(SortPathField field) => PathOptions.GetValueOrDefault(field) ?? VariableFor(field);

    /// <param name="read">Looks up one variable; tests pass a dictionary instead of the real environment.</param>
    public static ServerConfig FromEnvironment(Func<string, string?> read)
    {
        var warnings = new List<string>();

        var comparisonValue = read("COMPARISON_MODE");
        if (!SortOptions.TryParseComparisonMode(comparisonValue, out var comparisonMode))
        {
            warnings.Add($"COMPARISON_MODE=\"{comparisonValue}\" was ignored — use \"quick\" or \"full\".");
        }

        var parallelismValue = read("OABO_MAX_PARALLELISM");
        var parallelism = SortOptions.DefaultParallelism;
        if (!string.IsNullOrWhiteSpace(parallelismValue))
        {
            if (int.TryParse(parallelismValue, out var requested) && requested > 0)
            {
                parallelism = requested;
            }
            else
            {
                warnings.Add($"OABO_MAX_PARALLELISM=\"{parallelismValue}\" was ignored — use a whole number of 1 or more.");
            }
        }

        var layoutValue = read("FOLDER_LAYOUT");
        if (!SortOptions.TryParseFolderLayout(layoutValue, out var layout))
        {
            warnings.Add(
                $"FOLDER_LAYOUT=\"{layoutValue}\" was ignored — use " +
                $"{string.Join(", ", Enum.GetValues<FolderLayout>().Select(SortOptions.ToWireValue))}.");
        }

        var (schedule, scheduleVariable) = ReadSchedule(read, warnings);
        CheckTimeZone(read, warnings);

        // Not trimmed: a space can be part of a password.
        var password = read("OABO_PASSWORD") is { Length: > 0 } secret ? secret : null;
        var username = SettingText.Normalize(read("OABO_USERNAME")) ?? DefaultUsername;
        if (username.Contains(':'))
        {
            warnings.Add($"OABO_USERNAME was ignored — a user name cannot hold a colon. The name is \"{DefaultUsername}\".");
            username = DefaultUsername;
        }

        if (password is null && SettingText.Normalize(read("OABO_USERNAME")) is not null)
        {
            warnings.Add("OABO_USERNAME does nothing without OABO_PASSWORD: no password is asked for.");
        }

        var editionValue = SettingText.Normalize(read("OABO_EDITION"));
        var edition = Enum.GetValues<AppEdition>()
            .Where(candidate => string.Equals(candidate.ToString(), editionValue, StringComparison.OrdinalIgnoreCase))
            .Select(candidate => (AppEdition?)candidate)
            .FirstOrDefault() ?? AppInfo.BuiltAs;

        return new ServerConfig
        {
            CsvPath = SettingText.Normalize(read(CsvPathVariable)),
            SourcePath = SettingText.Normalize(read(SourcePathVariable)),
            DestinationPath = SettingText.Normalize(read(DestinationPathVariable)),
            DefaultComparisonMode = comparisonMode,
            NormalParallelism = parallelism,
            DefaultFolderLayout = layout,
            DefaultCopyCovers = ReadSwitch(read, "COPY_COVERS", warnings) ?? SortOptions.Default.CopyCovers,
            DefaultWriteDetails = ReadSwitch(read, "WRITE_DETAILS", warnings) ?? SortOptions.Default.WriteDetails,
            Schedule = schedule,
            ScheduleVariable = scheduleVariable,
            CheckForUpdates = ReadSwitch(read, UpdatesVariable, warnings),
            Edition = edition,
            Username = username,
            Password = password,
            AllowedHosts = ReadAllowedHosts(read, warnings),
            WebhookUrl = ReadWebhookUrl(read, warnings),
            WebhookOn = ReadWebhookTrigger(read, warnings),
            SettingsPath = SettingText.Normalize(read("OABO_SETTINGS_PATH")),
            BindUrl = SettingText.Normalize(read("ASPNETCORE_URLS")) ?? DefaultBindUrl,
            ParentProcessId = int.TryParse(read("OABO_PARENT_PID"), out var parentId) && parentId > 0 ? parentId : null,
            Warnings = warnings
        };
    }

    /// <summary>The schedule the environment sets, and the variable that does. SORT_INTERVAL only knows intervals, and came first.</summary>
    private static (SchedulePlan? Plan, string Variable) ReadSchedule(Func<string, string?> read, List<string> warnings)
    {
        var planValue = read(PlanVariable);
        var intervalValue = read(IntervalVariable);
        if (!SortSchedule.TryParsePlan(planValue, out var plan))
        {
            warnings.Add(
                $"{PlanVariable}=\"{planValue}\" was ignored — use \"changes\", an interval like 6h or 1d " +
                $"(at least {SortSchedule.MinimumIntervalMinutes} minutes), \"daily 03:00\", \"weekly sunday 03:00\" or \"off\".");
        }
        else if (plan is not null)
        {
            if (!string.IsNullOrWhiteSpace(intervalValue))
            {
                warnings.Add($"{IntervalVariable} was ignored, because {PlanVariable} is set too. Remove one of them.");
            }

            return (plan, PlanVariable);
        }

        if (!SortSchedule.TryParseInterval(intervalValue, out var minutes))
        {
            warnings.Add(
                $"{IntervalVariable}=\"{intervalValue}\" was ignored — use a value like 6h, 12h or 1d " +
                $"(at least {SortSchedule.MinimumIntervalMinutes} minutes), or \"off\".");
        }

        // "off" here has always meant "leave it to the page".
        return (minutes is null ? null : new SchedulePlan { Mode = ScheduleMode.Interval, IntervalMinutes = minutes.Value }, IntervalVariable);
    }

    /// <summary>Warns when TZ names no time zone .NET knows: it then goes by UTC without a word, and a daily sort runs at the wrong hour.</summary>
    private static void CheckTimeZone(Func<string, string?> read, List<string> warnings)
    {
        var value = read("TZ");
        // The names of UTC itself are right even where they cannot be looked up.
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(value) || value is "Etc/UTC" or "GMT" or "Etc/GMT" or "UTC0")
        {
            return;
        }

        // ":Europe/London" and the full path of a zone's file are fine too. A Windows name can be looked up, but not in TZ.
        var name = value[0] == ':' ? value[1..] : value;
        var isKnown = Path.IsPathRooted(name)
            ? File.Exists(name)
            : TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone) && zone.HasIanaId;
        if (!isKnown)
        {
            // The plain Linux download can land on a system without any time zones, where no name would do.
            var advice = TimeZoneInfo.TryFindSystemTimeZoneById("Europe/London", out _)
                ? "use a name like Europe/London"
                : "this computer has no time zone data. Install the package tzdata";
            warnings.Add($"TZ=\"{value}\" was ignored — {advice}. Times are in UTC.");
        }
    }

    /// <summary>A yes-or-no variable, or null when it is unset or unreadable (which is warned about).</summary>
    private static bool? ReadSwitch(Func<string, string?> read, string variable, List<string> warnings)
    {
        var value = read(variable);
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "":
                return null;
            case "true" or "1" or "yes" or "on":
                return true;
            case "false" or "0" or "no" or "off":
                return false;
            default:
                warnings.Add($"{variable}=\"{value}\" was ignored — use \"true\" or \"false\".");
                return null;
        }
    }

    /// <summary>
    /// The names in ALLOWED_HOSTS, or null when it is unset. One that cannot be read is left out, and does not
    /// open the server to every name again.
    /// </summary>
    private static IReadOnlyList<string>? ReadAllowedHosts(Func<string, string?> read, List<string> warnings)
    {
        var value = SettingText.Normalize(read(AllowedHostsVariable));
        if (value is null)
        {
            return null;
        }

        var names = new List<string>();
        foreach (var entry in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // The address as copied from the browser is as good as the name in it.
            if (Uri.TryCreate(entry.Contains("://") ? entry : $"http://{entry}", UriKind.Absolute, out var address) &&
                address.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            {
                // As the browser sends it: in lower case, and "bücher" as "xn--bcher-kva".
                names.Add(address.IdnHost.TrimEnd('.').ToLowerInvariant());
            }
            else
            {
                warnings.Add($"\"{entry}\" in {AllowedHostsVariable} was ignored — use whole names with commas between them, like \"books.example.com, nas.local\".");
            }
        }

        return names;
    }

    private static Uri? ReadWebhookUrl(Func<string, string?> read, List<string> warnings)
    {
        var value = SettingText.Normalize(read("WEBHOOK_URL"));
        if (value is null)
        {
            return null;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            return url;
        }

        // Without the value, which may hold a secret even when it is mistyped.
        warnings.Add("WEBHOOK_URL was ignored — use an address that starts with https:// or http://.");
        return null;
    }

    private static WebhookTrigger ReadWebhookTrigger(Func<string, string?> read, List<string> warnings)
    {
        var value = SettingText.Normalize(read("WEBHOOK_ON"));
        if (value is null)
        {
            return WebhookTrigger.Changes;
        }

        foreach (var trigger in Enum.GetValues<WebhookTrigger>())
        {
            if (string.Equals(trigger.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                return trigger;
            }
        }

        warnings.Add($"WEBHOOK_ON=\"{value}\" was ignored — use \"changes\", \"problems\" or \"always\".");
        return WebhookTrigger.Changes;
    }

    /// <summary>Not the values: a record would list them all, the password and the webhook's secret included.</summary>
    public override string ToString() => nameof(ServerConfig);

    /// <summary>
    /// One startup summary, so "which paths is it using, and can it see them?" is answered by the
    /// first lines of <c>docker logs</c>.
    /// </summary>
    public void Log(ILogger logger)
    {
        logger.LogInformation("Book Organizer {Version}, listening on {BindUrl}", AppInfo.Version, BindUrl);
        logger.LogInformation("Password required: {Required}", Password is null ? "no" : "yes");
        if (Password is null && !IsLoopbackOnly)
        {
            if (AllowedHosts is null)
            {
                // A site can point its own name at this address, and its page is then this server's own to the browser.
                logger.LogInformation(
                    "Anyone who can reach this address can use it, and so can the web sites that anyone on the network opens. " +
                    "Set OABO_PASSWORD to ask for a password, which keeps both out. To keep out the web sites only, " +
                    "list the names you open this server by in {Variable}.", AllowedHostsVariable);
            }
            else
            {
                logger.LogInformation("Anyone who can reach this address can use it. Set OABO_PASSWORD to ask for a password.");
            }
        }

        if (AllowedHosts is not null)
        {
            logger.LogInformation("Answers only to IP addresses and these names: {Names}", string.Join(", ", AllowedHosts.Prepend("localhost")));
        }

        LogPath(logger, SettingFor(SortPathField.Csv), CsvPath, SortPathValidator.ValidateCsv);
        LogPath(logger, SettingFor(SortPathField.Source), SourcePath, SortPathValidator.ValidateSource);
        LogPath(logger, SettingFor(SortPathField.Destination), DestinationPath, path => SortPathValidator.InspectDestination(null, path));
        logger.LogInformation(
            "Defaults until chosen on the page: folder layout {Layout}, update check {ComparisonMode}, covers {Covers}, details files {Details}",
            SortOptions.ToWireValue(DefaultFolderLayout), SortOptions.ToWireValue(DefaultComparisonMode),
            DefaultCopyCovers ? "on" : "off", DefaultWriteDetails ? "on" : "off");
        logger.LogInformation("Books copied at once at normal speed: {Parallelism}", NormalParallelism);
        logger.LogInformation(
            "Automatic sorting: {Schedule}",
            Schedule is null
                ? "set from the Automation page"
                : $"{Schedule.Condition}{(Schedule.Mode == ScheduleMode.Interval ? " minutes" : "")}, set by {ScheduleVariable}");
        if (WebhookUrl is not null)
        {
            logger.LogInformation("Webhook: {Host}, on {Trigger}", WebhookUrl.Host, WebhookOn.ToString().ToLowerInvariant());
        }

        logger.LogInformation("Settings file: {SettingsPath}", SettingsPath ?? "none (settings are kept in memory only)");

        foreach (var warning in Warnings)
        {
            logger.LogWarning("{Warning}", warning);
        }
    }

    private static void LogPath(ILogger logger, string variable, string? path, Func<string, SortPathProblem?> check)
    {
        if (path is null)
        {
            logger.LogInformation("{Variable}: not set", variable);
            return;
        }

        var state = check(path)?.Code switch
        {
            null => "found",
            SortPathProblemCode.NotReadable => "no permission to open it",
            _ => "missing"
        };
        logger.LogInformation("{Variable}: {Path} ({State})", variable, path, state);
    }
}
