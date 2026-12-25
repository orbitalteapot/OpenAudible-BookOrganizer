using System.Globalization;
using System.Text.RegularExpressions;

namespace ManagerApi.Services;

/// <summary>
/// The rules for when a sort is due by the clock. Pure functions of the schedule and the history.
/// Sorting when new books arrive goes by the folders instead; see <see cref="LibraryWatch"/>.
/// </summary>
public static partial class SortSchedule
{
    /// <summary>
    /// Anything shorter only burns disk reads: a sort over an unchanged library copies nothing, and
    /// OpenAudible does not download books by the minute.
    /// </summary>
    public const int MinimumIntervalMinutes = 15;

    /// <summary>
    /// How soon a failed attempt is tried again. An unplugged drive or a NAS that is still waking up
    /// is usually back within minutes, and waiting a whole day to find out wastes the day.
    /// </summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(15);

    /// <summary>How soon books that keep failing are tried again: after the first time, the second, and so on.</summary>
    private static readonly TimeSpan[] RetryDelays = [RetryDelay, TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromDays(1)];

    /// <summary>
    /// How far ahead of the clock a time in the history may be without the clock having been set back: it is
    /// put right by seconds all the time, and a sort that had just started at 03:00 must not start again when
    /// 03:00 comes a second time.
    /// </summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How often to look while a daily or weekly time is waited for. Nothing tells that the time zone has
    /// changed, and the time may come in the new one right after.
    /// </summary>
    public static readonly TimeSpan ZoneCheckInterval = TimeSpan.FromMinutes(1);

    public static bool IsValidInterval(int minutes) => minutes >= MinimumIntervalMinutes;

    /// <summary>How soon the same books are tried again when they have failed so many times in a row.</summary>
    public static TimeSpan RetryDelayAfter(int tries) => RetryDelays[Math.Clamp(tries, 1, RetryDelays.Length) - 1];

    /// <summary>
    /// When the next sort is due by the clock, or null when none is: the schedule is off, or waits for
    /// new books.
    ///
    /// Always later than the moment the schedule was set (<see cref="ScheduleState.ArmedAtUtc"/>), so
    /// choosing one never starts a sort. A time that has passed since then is due now: the app was
    /// closed when it came. That is one sort, however many times passed.
    ///
    /// After a failed attempt it is <see cref="RetryDelay"/> after it, but never later than a regular
    /// time still to come. A time in the future counts as now (see <see cref="ClampToNow"/>).
    /// </summary>
    /// <param name="zone">The time zone daily and weekly times are in now.</param>
    public static DateTime? NextRunUtc(SchedulePlan plan, ScheduleState state, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (plan.Mode is ScheduleMode.Off or ScheduleMode.Changes)
        {
            return null;
        }

        state = ClampToNow(state, nowUtc);
        var armedAt = state.ArmedAtUtc ?? nowUtc;
        var regular = plan.Mode == ScheduleMode.Interval
            ? IntervalDueUtc(plan.IntervalMinutes, state.LastSuccessUtc, armedAt)
            : SlotUtc(plan, state, nowUtc, zone);
        if (!LastAttemptFailed(state))
        {
            return regular;
        }

        // The regular time only brings a retry forward while it is still ahead of the failed attempt.
        // Once that attempt was the regular one (or came later), the time is used up; taking it would
        // make the retry due at once, again and again, for as long as the drive stays unplugged.
        var lastAttempt = state.LastAttemptUtc!.Value;
        var retry = lastAttempt + RetryDelay;
        return regular > lastAttempt && regular < retry ? regular : retry;
    }

    /// <summary>
    /// One interval after the last sort, whoever started it. When that had passed before the schedule was
    /// set, or nothing was ever sorted, one interval after it was set.
    /// </summary>
    private static DateTime IntervalDueUtc(int intervalMinutes, DateTime? lastSuccessUtc, DateTime armedAtUtc)
    {
        return lastSuccessUtc?.AddMinutes(intervalMinutes) is { } due && due > armedAtUtc
            ? due
            : armedAtUtc.AddMinutes(intervalMinutes);
    }

    /// <summary>
    /// The moment a sort that did its job counts as, to work out the next one from: when it started, or when it
    /// ended if regular times may have come in between. Those were its own. Counted as missed, they would start
    /// another sort the moment this one ends, also when it ends because a person pressed Cancel.
    /// </summary>
    public static DateTime CountsAsUtc(SchedulePlan plan, DateTime startedUtc, DateTime endedUtc)
    {
        var countsAsEnded = plan.Mode switch
        {
            ScheduleMode.Interval => endedUtc - startedUtc >= TimeSpan.FromMinutes(plan.IntervalMinutes),
            ScheduleMode.Daily or ScheduleMode.Weekly => endedUtc > startedUtc,
            _ => false
        };
        return countsAsEnded ? endedUtc : startedUtc;
    }

    /// <summary>
    /// The first daily or weekly time since the schedule was set and the last sort. The one waited for stands
    /// once it has come. Until then it is worked out again, as the time zone may be another one by now, and
    /// what would have been a time earlier in that zone never came and was not missed. Unless that was a moment
    /// ago: it may have come after the zone changed and before this look.
    /// </summary>
    /// <returns>What is to be kept as <see cref="ScheduleState.WaitingForUtc"/>.</returns>
    public static DateTime SlotUtc(SchedulePlan plan, ScheduleState state, DateTime nowUtc, TimeZoneInfo zone)
    {
        var armedAtUtc = state.ArmedAtUtc ?? nowUtc;
        var usedUntil = new[] { armedAtUtc, state.LastAttemptUtc ?? armedAtUtc, state.LastSuccessUtc ?? armedAtUtc }.Max();
        if (state.WaitingForUtc is not { } waitingFor || waitingFor <= usedUntil)
        {
            return NextSlotUtc(plan, usedUntil, zone);
        }

        // Twice the interval, as a look can be a little late.
        var momentAgo = nowUtc - 2 * ZoneCheckInterval;
        return waitingFor <= nowUtc ? waitingFor : NextSlotUtc(plan, usedUntil > momentAgo ? usedUntil : momentAgo, zone);
    }

    /// <summary>The first daily or weekly time after <paramref name="afterUtc"/>.</summary>
    private static DateTime NextSlotUtc(SchedulePlan plan, DateTime afterUtc, TimeZoneInfo zone)
    {
        // From the day before, for a time that a change of the clocks moves past midnight.
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(afterUtc, zone)).AddDays(-1);
        while (true)
        {
            if (plan.Mode == ScheduleMode.Daily || date.DayOfWeek == plan.Day)
            {
                var slot = ToUtc(date.ToDateTime(plan.Time), zone);
                if (slot > afterUtc)
                {
                    return slot;
                }
            }

            date = date.AddDays(1);
        }
    }

    /// <summary>
    /// The one moment a local time stands for. A time the clocks skip in spring becomes the first minute
    /// after the gap; of a time they repeat in autumn it is the first, so a sort then runs once.
    /// </summary>
    private static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    /// <summary>
    /// Whether <paramref name="state"/> holds a time later than <paramref name="nowUtc"/>. That can only come
    /// from a clock that has since been set back.
    /// </summary>
    public static bool IsAheadOf(ScheduleState state, DateTime nowUtc)
    {
        var latest = nowUtc + ClockTolerance;
        return state.ArmedAtUtc > latest || state.LastAttemptUtc > latest || state.LastSuccessUtc > latest;
    }

    /// <summary>
    /// <paramref name="state"/> with every time later than <paramref name="nowUtc"/> brought back, when the
    /// clock has been set back (see <see cref="IsAheadOf"/>).
    ///
    /// Taken at face value such a time would hold the schedule off until then. Counted as "now" afresh on
    /// every look it is no better: the due time slides along with the clock and never comes. So whoever
    /// looks more than once gives a fixed moment for them to count as (see <see cref="SetBackClock"/>).
    ///
    /// A failed attempt stays failed, and one that worked stays that. When both the last success and the
    /// last attempt become the same time, they read as a success (see <see cref="LastAttemptFailed"/>), and
    /// when only the success is brought back, as a failure; so the success is then put where it belongs.
    ///
    /// The time that was waited for came after all of these, so it is worked out again.
    /// </summary>
    /// <param name="countAsUtc">What such a time is brought back to, no later than now. Now when not given.</param>
    public static ScheduleState ClampToNow(ScheduleState state, DateTime nowUtc, DateTime? countAsUtc = null)
    {
        if (!IsAheadOf(state, nowUtc))
        {
            return state;
        }

        var clamped = state with
        {
            ArmedAtUtc = NotAhead(state.ArmedAtUtc),
            LastAttemptUtc = NotAhead(state.LastAttemptUtc),
            LastSuccessUtc = NotAhead(state.LastSuccessUtc),
            WaitingForUtc = null
        };
        var failed = LastAttemptFailed(state);
        return LastAttemptFailed(clamped) == failed
            ? clamped
            : clamped with { LastSuccessUtc = failed ? clamped.LastAttemptUtc!.Value.AddTicks(-1) : clamped.LastAttemptUtc };

        DateTime? NotAhead(DateTime? time) => time > nowUtc ? countAsUtc ?? nowUtc : time;
    }

    /// <summary>
    /// The last automatic attempt did not sort the library, and nothing has since, so the next one is a
    /// retry. A sort started by hand after it did what it was for.
    /// </summary>
    public static bool LastAttemptFailed(ScheduleState state)
    {
        return state.LastAttemptUtc is not null && (state.LastSuccessUtc is null || state.LastSuccessUtc < state.LastAttemptUtc);
    }

    /// <summary>
    /// Parses an interval such as "30m", "6h" or "1d"; a bare number is hours. Blank, "0" and "off"
    /// turn automatic sorting off. Anything else, or anything under
    /// <see cref="MinimumIntervalMinutes"/>, is rejected rather than guessed at.
    /// </summary>
    public static bool TryParseInterval(string? value, out int? minutes)
    {
        minutes = null;
        var trimmed = value?.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(trimmed) || trimmed is "0" or "off" or "never" or "disabled")
        {
            return true;
        }

        var match = IntervalPattern().Match(trimmed);
        if (!match.Success || !int.TryParse(match.Groups["amount"].Value, out var amount))
        {
            return false;
        }

        var total = match.Groups["unit"].Value switch
        {
            "m" => (long)amount,
            "d" => amount * 1440L,
            _ => amount * 60L
        };

        if (total > int.MaxValue || !IsValidInterval((int)total))
        {
            return false;
        }

        minutes = (int)total;
        return true;
    }

    /// <summary>
    /// Parses a whole schedule: "off", "changes", an interval as in <see cref="TryParseInterval"/>,
    /// "daily 03:00" or "weekly sunday 03:00". Blank is null, nothing set. Unlike a blank one, "off" is a
    /// choice.
    /// </summary>
    public static bool TryParsePlan(string? value, out SchedulePlan? plan)
    {
        plan = null;
        var words = (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        if (words.Length == 1 && TryParseMode(words[0], out var mode) && mode is ScheduleMode.Off or ScheduleMode.Changes)
        {
            plan = new SchedulePlan { Mode = mode };
        }
        else if (words.Length == 2 && Is(words[0], ScheduleMode.Daily) && TryParseTime(words[1], out var time))
        {
            plan = new SchedulePlan { Mode = ScheduleMode.Daily, Time = time };
        }
        else if (words.Length == 3 && Is(words[0], ScheduleMode.Weekly) && TryParseDay(words[1], out var day) && TryParseTime(words[2], out time))
        {
            plan = new SchedulePlan { Mode = ScheduleMode.Weekly, Day = day, Time = time };
        }
        else if (TryParseInterval(value, out var minutes))
        {
            plan = minutes is null
                ? new SchedulePlan()
                : new SchedulePlan { Mode = ScheduleMode.Interval, IntervalMinutes = minutes.Value };
        }

        return plan is not null;

        static bool Is(string word, ScheduleMode mode) => string.Equals(word, mode.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseMode(string? value, out ScheduleMode mode) => TryParseName(value, out mode);

    /// <summary>A day of the week by its English name or the first three letters of it.</summary>
    public static bool TryParseDay(string? value, out DayOfWeek day)
    {
        var name = value?.Trim() ?? "";
        day = Enum.GetValues<DayOfWeek>().FirstOrDefault(candidate => Matches(candidate));
        return Matches(day);

        bool Matches(DayOfWeek candidate) =>
            string.Equals(candidate.ToString(), name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate.ToString()[..3], name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A 24-hour time, "03:00".</summary>
    public static bool TryParseTime(string? value, out TimeOnly time)
    {
        return TimeOnly.TryParseExact(value?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    public static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Format(DayOfWeek day) => day.ToString().ToLowerInvariant();

    public static string Format(ScheduleMode mode) => mode.ToString().ToLowerInvariant();

    /// <summary>By name only: <see cref="Enum.TryParse{T}(string, bool, out T)"/> would take "7" as well.</summary>
    private static bool TryParseName<T>(string? value, out T result) where T : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(candidate.ToString(), value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                result = candidate;
                return true;
            }
        }

        result = default;
        return false;
    }

    [GeneratedRegex(@"^(?<amount>\d+)\s*(?<unit>[mhd]?)$")]
    private static partial Regex IntervalPattern();
}
