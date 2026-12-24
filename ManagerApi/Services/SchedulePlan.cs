namespace ManagerApi.Services;

/// <summary>What has to happen for books to be sorted without anyone pressing Start sorting.</summary>
public enum ScheduleMode
{
    /// <summary>Nothing does.</summary>
    Off,

    /// <summary>The export or the source folder changed, and has been still for a while (see <see cref="LibraryWatch"/>).</summary>
    Changes,

    /// <summary>A number of minutes have passed since the last sort.</summary>
    Interval,

    /// <summary>The clock reaches a time of day.</summary>
    Daily,

    /// <summary>The clock reaches a time of day on one day of the week.</summary>
    Weekly
}

/// <summary>
/// When books are sorted on their own. Always complete: what the mode in use does not need is
/// remembered, so someone trying out another mode finds their own time or interval still there.
/// </summary>
public sealed record SchedulePlan
{
    public ScheduleMode Mode { get; init; } = ScheduleMode.Off;

    /// <summary>Minutes between sorts, for <see cref="ScheduleMode.Interval"/>.</summary>
    public int IntervalMinutes { get; init; } = 1440;

    /// <summary>The local time of day, for <see cref="ScheduleMode.Daily"/> and <see cref="ScheduleMode.Weekly"/>.</summary>
    public TimeOnly Time { get; init; } = new(3, 0);

    /// <summary>The day, for <see cref="ScheduleMode.Weekly"/>.</summary>
    public DayOfWeek Day { get; init; } = DayOfWeek.Sunday;

    public bool IsOn => Mode != ScheduleMode.Off;

    /// <summary>
    /// The condition in words ("interval 360", "weekly sunday 03:00"), with only what the mode uses: two
    /// plans with the same one sort at the same moments, whatever else each remembers. Saved with the
    /// schedule's history, to tell after a restart whether it is still the same schedule.
    /// </summary>
    public string Condition => Mode switch
    {
        ScheduleMode.Changes => "changes",
        ScheduleMode.Interval => $"interval {IntervalMinutes}",
        ScheduleMode.Daily => $"daily {SortSchedule.Format(Time)}",
        ScheduleMode.Weekly => $"weekly {SortSchedule.Format(Day)} {SortSchedule.Format(Time)}",
        _ => "off"
    };

    /// <summary>This plan with <paramref name="other"/>'s condition, still remembering its own values for the other modes.</summary>
    public SchedulePlan WithConditionOf(SchedulePlan other) => other.Mode switch
    {
        ScheduleMode.Interval => this with { Mode = other.Mode, IntervalMinutes = other.IntervalMinutes },
        ScheduleMode.Daily => this with { Mode = other.Mode, Time = other.Time },
        ScheduleMode.Weekly => this with { Mode = other.Mode, Time = other.Time, Day = other.Day },
        _ => this with { Mode = other.Mode }
    };
}

/// <summary>A schedule as the page sends and gets it: <c>{ mode, intervalMinutes, time: "03:00", day: "sunday" }</c>.</summary>
public sealed record ScheduleSettings(ScheduleMode Mode, int IntervalMinutes, string Time, string Day)
{
    public static ScheduleSettings From(SchedulePlan plan) =>
        new(plan.Mode, plan.IntervalMinutes, SortSchedule.Format(plan.Time), SortSchedule.Format(plan.Day));
}

/// <summary>A change to the schedule. What is left out stays as it is.</summary>
/// <param name="Mode">"off", "changes", "interval", "daily" or "weekly".</param>
/// <param name="IntervalMinutes">Minutes between sorts, at least <see cref="SortSchedule.MinimumIntervalMinutes"/>.</param>
/// <param name="Time">A 24-hour local time, "03:00".</param>
/// <param name="Day">"sunday" to "saturday".</param>
public sealed record SchedulePatch(string? Mode = null, int? IntervalMinutes = null, string? Time = null, string? Day = null);
