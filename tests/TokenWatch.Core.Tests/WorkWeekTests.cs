using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class WorkWeekTests
{
    private const WorkDays Weekdays = WorkDays.Monday | WorkDays.Tuesday | WorkDays.Wednesday | WorkDays.Thursday | WorkDays.Friday;

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly TimeSpan Utc = TimeSpan.Zero;

    // Central European time with summer time, as in Vienna: last Sunday in March and October.
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.CreateCustomTimeZone(
        "test",
        TimeSpan.FromHours(1),
        "test",
        "test",
        "test summer",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);

    private static readonly WorkWeek FiveDays = new(Weekdays, TimeZoneInfo.Utc);

    // Monday 2026-11-02 00:00 UTC to the next Monday.
    private static readonly DateTimeOffset Monday = new(2026, 11, 2, 0, 0, 0, Utc);
    private static readonly DateTimeOffset NextMonday = Monday + Week;

    private static UsagePace Pace(double used, DateTimeOffset now, WorkWeek? week, DateTimeOffset? reset = null, TimeSpan? window = null) =>
        PaceCalculator.Calculate(used, reset ?? NextMonday, window ?? Week, now, week)!;

    [Fact]
    public void All_seven_days_give_the_calendar_pace()
    {
        var now = Monday.AddDays(3.25);
        var all = new WorkWeek(WorkDays.All, TimeZoneInfo.Utc);

        Assert.Equal(Pace(40, now, null), Pace(40, now, all));
    }

    [Fact]
    public void Five_day_week_counts_only_weekdays()
    {
        // Wednesday noon: two and a half of five work days.
        var pace = Pace(40, Monday.AddDays(2.5), FiveDays);

        Assert.Equal(50, pace.ElapsedPercent, 9);
    }

    [Fact]
    public void The_weekend_stands_still()
    {
        var friday = Pace(60, new DateTimeOffset(2026, 11, 7, 0, 0, 0, Utc), FiveDays);
        var saturday = Pace(60, new DateTimeOffset(2026, 11, 7, 10, 0, 0, Utc), FiveDays);
        var sunday = Pace(60, new DateTimeOffset(2026, 11, 8, 20, 0, 0, Utc), FiveDays);

        Assert.Equal(friday.ElapsedPercent, saturday.ElapsedPercent, 9);
        Assert.Equal(friday.ElapsedPercent, sunday.ElapsedPercent, 9);
        Assert.Equal(friday.Projected, sunday.Projected);
    }

    [Fact]
    public void Friday_evening_and_monday_morning_show_the_same_pace()
    {
        // Window from Wednesday to Wednesday, so both points lie inside it.
        var reset = new DateTimeOffset(2026, 11, 11, 0, 0, 0, Utc);
        var friday = Pace(50, new DateTimeOffset(2026, 11, 6, 23, 59, 0, Utc), FiveDays, reset);
        var monday = Pace(50, new DateTimeOffset(2026, 11, 9, 0, 0, 0, Utc), FiveDays, reset);

        // One minute of 120 work hours apart, the readout shows the same delta.
        Assert.Equal(friday.ElapsedPercent, monday.ElapsedPercent, 1);
        Assert.Equal(PaceDelta.From(friday).Direction, PaceDelta.From(monday).Direction);
        Assert.Equal(Math.Round(PaceDelta.From(friday).Points), Math.Round(PaceDelta.From(monday).Points));
    }

    [Fact]
    public void Usage_on_a_free_day_raises_the_delta()
    {
        var saturday = Pace(50, new DateTimeOffset(2026, 11, 7, 10, 0, 0, Utc), FiveDays);
        var sunday = Pace(60, new DateTimeOffset(2026, 11, 8, 20, 0, 0, Utc), FiveDays);

        Assert.Equal(saturday.ElapsedPercent, sunday.ElapsedPercent, 9);
        Assert.Equal(10, saturday.BelowPace - sunday.BelowPace, 9);
    }

    [Fact]
    public void Window_starting_and_ending_on_a_free_day()
    {
        // Saturday to Saturday holds the five work days, Monday noon is half a day in.
        var reset = new DateTimeOffset(2026, 11, 14, 0, 0, 0, Utc);
        var pace = Pace(5, new DateTimeOffset(2026, 11, 9, 12, 0, 0, Utc), FiveDays, reset);

        Assert.Equal(10, pace.ElapsedPercent, 9);
    }

    [Fact]
    public void Before_the_first_work_day_no_time_has_passed()
    {
        var reset = new DateTimeOffset(2026, 11, 14, 0, 0, 0, Utc);
        var pace = Pace(20, new DateTimeOffset(2026, 11, 8, 12, 0, 0, Utc), FiveDays, reset);

        Assert.Equal(0, pace.ElapsedPercent);
        Assert.Null(pace.Projected);
        Assert.Null(pace.BurnRateEta);
    }

    [Fact]
    public void Burn_eta_skips_the_free_days()
    {
        // Friday noon, 50 % after four and a half work days: the other half needs as long again,
        // half a day on Friday, the weekend, then four days until Thursday night.
        var pace = Pace(50, Monday.AddDays(4.5), FiveDays);

        Assert.Equal(6.5 * 24, pace.BurnRateEta!.Value.TotalHours, 6);
    }

    [Fact]
    public void Burn_eta_is_calendar_time_across_summer_time()
    {
        // All days but Saturday; the clock jumps forward on Sunday 2026-03-29, which lasts 23 hours.
        var week = new WorkWeek(WorkDays.All & ~WorkDays.Saturday, Vienna);
        var sunday = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.FromHours(1));
        var monday = new DateTimeOffset(2026, 3, 30, 0, 0, 0, TimeSpan.FromHours(2));

        Assert.Equal(TimeSpan.FromHours(23), week.WorkTime(sunday, monday));
        Assert.Equal(monday, week.After(sunday, TimeSpan.FromHours(23)));
        Assert.Equal(monday.AddHours(1), week.After(sunday, TimeSpan.FromHours(24)));
    }

    [Fact]
    public void Work_time_of_a_week_with_summer_time()
    {
        var week = new WorkWeek(WorkDays.All & ~WorkDays.Saturday, Vienna);
        var start = new DateTimeOffset(2026, 3, 23, 0, 0, 0, TimeSpan.FromHours(1));
        var end = new DateTimeOffset(2026, 3, 30, 0, 0, 0, TimeSpan.FromHours(2));

        // 167 hours in the week, less the 24 of Saturday.
        Assert.Equal(TimeSpan.FromHours(143), week.WorkTime(start, end));
    }

    [Fact]
    public void Burn_eta_feeds_the_danger_as_calendar_time()
    {
        // Window from Wednesday to Wednesday, Friday noon with 60 % after two and a half work days.
        // The rest needs 40 work hours: 12 on Friday, the weekend, 24 on Monday, 4 on Tuesday.
        var reset = new DateTimeOffset(2026, 11, 11, 0, 0, 0, Utc);
        var now = new DateTimeOffset(2026, 11, 6, 12, 0, 0, Utc);
        var pace = Pace(60, now, FiveDays, reset);

        Assert.Equal(88, pace.BurnRateEta!.Value.TotalHours, 6);
        Assert.Equal(DangerLevel.Caution, DangerRules.Evaluate(60, pace, reset, now));
    }

    [Fact]
    public void Five_hour_window_ignores_the_work_days()
    {
        var saturday = new DateTimeOffset(2026, 11, 7, 12, 0, 0, Utc);
        var window = TimeSpan.FromHours(5);
        var reset = saturday.AddHours(2);

        Assert.Equal(Pace(40, saturday, null, reset, window), Pace(40, saturday, FiveDays, reset, window));
    }

    [Fact]
    public void Window_just_below_a_week_ignores_the_work_days()
    {
        var window = Week - TimeSpan.FromMinutes(1);
        var now = Monday.AddDays(5.5);
        var reset = Monday + window;

        Assert.Equal(Pace(40, now, null, reset, window), Pace(40, now, FiveDays, reset, window));
    }

    [Fact]
    public void Month_window_follows_the_work_days()
    {
        var window = TimeSpan.FromDays(30);
        var reset = Monday + window;

        Assert.NotEqual(
            Pace(40, Monday.AddDays(5.5), null, reset, window).ElapsedPercent,
            Pace(40, Monday.AddDays(5.5), FiveDays, reset, window).ElapsedPercent);
    }

    [Fact]
    public void The_last_day_cannot_be_switched_off()
    {
        Assert.Equal(WorkDays.Monday, WorkWeek.Toggle(WorkDays.Monday, DayOfWeek.Monday, false));
        Assert.Equal(WorkDays.Monday | WorkDays.Sunday, WorkWeek.Toggle(WorkDays.Monday, DayOfWeek.Sunday, true));
        Assert.Equal(WorkDays.Sunday, WorkWeek.Toggle(WorkDays.Monday | WorkDays.Sunday, DayOfWeek.Monday, false));
    }

    [Fact]
    public void No_days_count_as_every_day()
    {
        Assert.Equal(WorkDays.All, WorkWeek.Normalize(WorkDays.None));
        Assert.True(new WorkWeek(WorkDays.None, TimeZoneInfo.Utc).CountsEveryDay);
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, WorkDays.Monday)]
    [InlineData(DayOfWeek.Saturday, WorkDays.Saturday)]
    [InlineData(DayOfWeek.Sunday, WorkDays.Sunday)]
    public void Flags_match_the_days(DayOfWeek day, WorkDays flag) =>
        Assert.Equal(flag, WorkWeek.FlagOf(day));

    [Fact]
    public void Day_boundaries_follow_the_local_time()
    {
        // Saturday 00:30 in Vienna is still Friday in UTC, the half hour does not count.
        var week = new WorkWeek(Weekdays, Vienna);
        var from = new DateTimeOffset(2026, 11, 6, 23, 0, 0, TimeSpan.FromHours(1));
        var to = new DateTimeOffset(2026, 11, 7, 0, 30, 0, TimeSpan.FromHours(1));

        Assert.Equal(TimeSpan.FromHours(1), week.WorkTime(from, to));
    }
}
