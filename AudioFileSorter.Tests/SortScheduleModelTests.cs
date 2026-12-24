using AudioFileSorter.Model;
using ManagerApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AudioFileSorter.Tests;

/// <summary>
/// Weeks of random use of a schedule by the clock, minute by minute, against a plain account of what should
/// happen: a sort starts when its condition is met, never for another reason, and is never missed.
/// </summary>
public class SortScheduleModelTests
{
    [Fact]
    public void Whatever_happens_a_sort_starts_when_its_time_has_come_and_only_then()
    {
        var sorts = 0;
        for (var seed = 0; seed < 30; seed++)
        {
            using var use = new RandomUse(seed);
            use.Live(TimeSpan.FromDays(21));
            sorts += use.Sorts;
        }

        Assert.True(sorts > 1000, $"Only {sorts} sorts started.");
    }

    private sealed class RandomUse : IDisposable
    {
        private static readonly string[] Schedules =
            ["off", "15m", "1h", "7h", "1d", "daily 00:00", "daily 02:30", "daily 13:07", "weekly sunday 02:30", "weekly wednesday 18:00"];

        private static readonly TimeZoneInfo[] Zones =
            [.. new[] { "Etc/UTC", "Europe/Oslo", "America/New_York", "Asia/Tokyo", "Pacific/Apia", "Asia/Kathmandu" }.Select(TimeZoneInfo.FindSystemTimeZoneById)];

        private readonly TempWorkspace _workspace = new();
        private readonly int _seed;
        private readonly Random _random;
        private readonly FakeTimeProvider _time;
        private SettingsService _settings;

        // What should happen.
        private DateTime _now;
        private bool _slotCame;
        private DateTime? _intervalDue;
        private DateTime? _retryAt;
        private DateTime? _lastSort;

        /// <summary>Nothing that came up to here counts any more.</summary>
        private DateTime _usedUntil;

        /// <summary>The sort that is running, and whether the schedule started it or waits for it.</summary>
        private (DateTime Started, bool IsManual, DateTime? CountedFrom, DateTime? ArmedAt, DateTime Ends)? _run;

        public RandomUse(int seed)
        {
            _seed = seed;
            _random = new Random(seed);

            // In the weeks around a change of the clocks, or not.
            _now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(_random.Next(365 * 1440));
            _time = new FakeTimeProvider(_now);
            _settings = Open();
            Assert.True(_settings.TryUpdate(
                new AppSettingsPatch
                {
                    CsvPath = _workspace.WriteCsv(), SourcePath = _workspace.Source, DestinationPath = _workspace.Destination
                }, out var error), error?.Message);
            Choose(Schedules[_random.Next(Schedules.Length)]);
        }

        public int Sorts { get; private set; }

        public void Live(TimeSpan duration)
        {
            for (var end = _now + duration; _now < end;)
            {
                Pass(_random.Next(1, 6));
                Look();
                if (_run is { } run && _now >= run.Ends)
                {
                    EndRun(_random.Next(4) == 0 ? Outcome.Failed : Outcome.Done);
                }
                else if (_run is not null && Chance(400))
                {
                    EndRun(Outcome.Canceled);
                }

                if (Chance(2000))
                {
                    Choose(Schedules[_random.Next(Schedules.Length)]);
                }

                if (Chance(1000))
                {
                    Assert.True(_settings.TryUpdate(new AppSettingsPatch { CheckForUpdates = Chance(2) }, out _));
                }

                if (Chance(1000))
                {
                    Travel();
                }

                if (_run is null && Chance(500))
                {
                    _run = (_now, true, null, null, _now + RunLength());
                }

                if (Chance(1000))
                {
                    Restart();
                }

                Look();
            }
        }

        public void Dispose() => _workspace.Dispose();

        private enum Outcome
        {
            Done,
            Canceled,
            Failed
        }

        private bool Chance(int oneIn) => _random.Next(oneIn) == 0;

        private TimeSpan RunLength() => TimeSpan.FromMinutes(_random.Next(4) == 0 ? _random.Next(1, 3 * 1440) : _random.Next(0, 40));

        private SettingsService Open() => new(
            new ServerConfig(),
            new SettingsStore(Path.Combine(_workspace.Root, "settings.json"), NullLogger<SettingsStore>.Instance),
            _time);

        /// <summary>Time goes by, whether the app is open or not.</summary>
        private void Pass(int minutes)
        {
            for (var minute = 0; minute < minutes; minute++)
            {
                _now = _now.AddMinutes(1);
                _slotCame |= IsSlot(_now);
            }

            _time.SetUtcNow(_now);
        }

        /// <summary>
        /// Another time zone. When the clock on the wall reads the time of day afterwards, or did a minute ago,
        /// that has come: the change itself may be as long ago.
        /// </summary>
        private void Travel()
        {
            _time.SetLocalTimeZone(Zones[_random.Next(Zones.Length)]);
            _slotCame |= (_now > _usedUntil && IsSlot(_now)) || (_now.AddMinutes(-1) > _usedUntil && IsSlot(_now.AddMinutes(-1)));
        }

        /// <summary>
        /// Whether the clock on the wall reaches the time of day: it is that or later now, and was not a minute
        /// ago. When it goes through an hour for the second time, that does not count.
        /// </summary>
        private bool IsSlot(DateTime utc)
        {
            var plan = _settings.Effective.Schedule;
            var zone = _time.LocalTimeZone;
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            var before = TimeZoneInfo.ConvertTimeFromUtc(utc.AddMinutes(-1), zone);
            var time = local.Date + plan.Time.ToTimeSpan();
            return plan.Mode is ScheduleMode.Daily or ScheduleMode.Weekly
                   && (plan.Mode == ScheduleMode.Daily || local.DayOfWeek == plan.Day)
                   && local >= time && before < time
                   && !(zone.IsAmbiguousTime(local) && zone.GetUtcOffset(utc) == zone.GetAmbiguousTimeOffsets(local).Min());
        }

        /// <summary>What the scheduler does each time it looks, checked against what it should find.</summary>
        private void Look()
        {
            _settings.EnsureArmed();
            var plan = _settings.Effective.Schedule;
            var state = _settings.ScheduleByClock;
            var next = SortSchedule.NextRunUtc(plan, state, _now, _time.LocalTimeZone);
            var isDue = plan.IsOn && (_slotCame || _intervalDue <= _now || _retryAt <= _now);
            Assert.True(
                next <= _now == isDue,
                $"Seed {_seed}, {plan.Condition} in {_time.LocalTimeZone.Id} at {_now:u}: due {next:u}, which should {(isDue ? "" : "not ")}be now. {state}");

            if (!isDue || _run is { CountedFrom: not null })
            {
                return;
            }

            if (_run is null)
            {
                Sorts++;
            }

            _run = _run is { } manual
                ? manual with { CountedFrom = _now, ArmedAt = state.ArmedAtUtc }
                : (_now, false, _now, state.ArmedAtUtc, _now + RunLength());
        }

        /// <summary>The sort ends, and is recorded as SortService and SortScheduler do.</summary>
        private void EndRun(Outcome outcome, bool isRecorded = true)
        {
            var run = _run!.Value;
            _run = null;
            if (!isRecorded)
            {
                return;
            }

            var didItsJob = outcome == Outcome.Done || (outcome == Outcome.Canceled && !run.IsManual);
            if (didItsJob)
            {
                _settings.RecordSorted(run.Started, run.ArmedAt, null, outcome == Outcome.Canceled);
            }

            var isAnAttempt = run.CountedFrom is not null &&
                              (run.ArmedAt == _settings.Schedule.ArmedAtUtc || _slotCame || _intervalDue <= _now);
            if (run.CountedFrom is { } countedFrom)
            {
                var record = new RunRecord(run.Started, _now, RunTrigger.Scheduled, SortCounts.Empty, 0, outcome == Outcome.Canceled, null, null);
                _settings.RecordAttempt(record, run.ArmedAt, countedFrom, didItsJob);
            }

            if (didItsJob)
            {
                // Whatever came while it was running was its own, and it did for a retry as well.
                _slotCame = false;
                _usedUntil = _now;
                _retryAt = null;
                var plan = _settings.Effective.Schedule;
                _lastSort = plan.Mode is ScheduleMode.Daily or ScheduleMode.Weekly ? _now : run.Started;
                if (plan.Mode == ScheduleMode.Interval)
                {
                    foreach (var from in new[] { run.Started, run.CountedFrom ?? run.Started })
                    {
                        var countsAs = from.AddMinutes(plan.IntervalMinutes) <= _now ? _now : from;
                        _lastSort = countsAs > _lastSort ? countsAs : _lastSort;
                    }

                    _intervalDue = _lastSort.Value.AddMinutes(plan.IntervalMinutes);
                }
            }
            else if (isAnAttempt)
            {
                _slotCame = false;
                _usedUntil = _now;
                _retryAt = _now.AddMinutes(15);
                _intervalDue = _intervalDue <= _now ? null : _intervalDue;
            }
        }

        private void Choose(string schedule)
        {
            Assert.True(SortSchedule.TryParsePlan(schedule, out var plan));
            if (plan!.Condition == _settings.Effective.Schedule.Condition)
            {
                return;
            }

            var patch = new SchedulePatch(
                SortSchedule.Format(plan.Mode), plan.IntervalMinutes, SortSchedule.Format(plan.Time), SortSchedule.Format(plan.Day));
            Assert.True(_settings.TryUpdate(new AppSettingsPatch { Schedule = patch }, out var error), error?.Message);

            // Nothing that came before counts, but an interval still goes by the last sort.
            _slotCame = false;
            _usedUntil = _now;
            _retryAt = null;
            var due = _lastSort?.AddMinutes(plan.IntervalMinutes);
            _intervalDue = plan.Mode != ScheduleMode.Interval ? null : due > _now ? due : _now.AddMinutes(plan.IntervalMinutes);
        }

        /// <summary>The app is closed for a while, also in the middle of a sort, and may find another time zone when it opens.</summary>
        private void Restart()
        {
            if (_run is not null)
            {
                EndRun(Outcome.Failed, isRecorded: Chance(2));
            }

            Pass(_random.Next(3) == 0 ? _random.Next(1, 4 * 1440) : _random.Next(1, 30));
            if (Chance(2))
            {
                Travel();
            }

            _settings = Open();
        }
    }
}
