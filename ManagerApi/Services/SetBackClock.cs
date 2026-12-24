namespace ManagerApi.Services;

/// <summary>
/// Reads the schedule's history while the clock is behind it, as when it has been set back.
///
/// Times still to come then count as the moment that was first noticed, a fixed point to work out the next
/// sort from. They are not given up for good at once: a computer without a battery for its clock starts with
/// a wrong time until it hears the right one, and by that one a sort it has already done would seem missed.
/// </summary>
internal sealed class SetBackClock(TimeProvider time)
{
    /// <summary>How long the clock has to stay behind before it is taken to be right, and the history wrong.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromHours(1);

    /// <summary>Since when it has been behind, by a timer that cannot be set, and what times still to come count as.</summary>
    private (long Since, DateTime CountAsUtc)? _behind;

    /// <summary><paramref name="state"/> as the clock has it.</summary>
    public ScheduleState Read(ScheduleState state)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (!SortSchedule.IsAheadOf(state, now))
        {
            _behind = null;
            return state;
        }

        // Also when it was set back once more.
        if (_behind is null || _behind.Value.CountAsUtc > now)
        {
            _behind = (time.GetTimestamp(), now);
        }

        return SortSchedule.ClampToNow(state, now, _behind.Value.CountAsUtc);
    }

    /// <summary>A sort was made at <paramref name="atUtc"/>, so the next one follows that.</summary>
    public void CountFrom(DateTime atUtc)
    {
        if (_behind is { } behind)
        {
            _behind = behind with { CountAsUtc = atUtc };
        }
    }

    /// <summary>Whether the clock has been behind <paramref name="state"/> for so long that it must be right.</summary>
    public bool IsRight(ScheduleState state)
    {
        Read(state);
        return _behind is { } behind && time.GetElapsedTime(behind.Since) >= Patience;
    }
}
