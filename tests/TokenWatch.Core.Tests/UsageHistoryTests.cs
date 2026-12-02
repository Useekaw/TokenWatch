using System.Text.Json;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class UsageHistoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private UsageHistory History(TimeZoneInfo? zone = null) => new(ToolId.Claude, _paths, zone ?? TimeZoneInfo.Utc);

    private static ProviderMeter Meter(double used, DateTimeOffset? resetAt, TimeSpan? window = null, string id = "five") =>
        new(id, id, MeterKind.Percent) { Used = used, ResetAt = resetAt, WindowLength = window };

    private static ProviderState State(
        ProviderMeter? meter,
        RefreshOutcomeKind? outcome = RefreshOutcomeKind.Changed)
    {
        ProviderMeter[] meters = meter is null ? [] : [meter];
        return new ProviderState(
            ToolId.Claude,
            new ProviderUsageSnapshot("Plan", meters, Now, meter?.Id),
            outcome,
            null,
            Now,
            null,
            IsConfigured: true);
    }

    // Halfway through a 5 h window, so a meter at 40 % sits 10 points below pace.
    private static ProviderState Paced(DateTimeOffset now, double used = 40) =>
        State(Meter(used, now.AddHours(2.5), TimeSpan.FromHours(5)));

    private static ProviderState Plain(double used, DateTimeOffset? resetAt = null) => State(Meter(used, resetAt));

    [Fact]
    public void Rate_point_is_used_minus_elapsed()
    {
        var history = History();

        history.Record(Paced(Now), Now);

        var point = Assert.Single(history.RatePoints);
        Assert.Equal(Now, point.At);
        Assert.Equal(-10, point.Deviation, precision: 6);
    }

    [Fact]
    public void Meter_without_pace_gives_no_rate_point()
    {
        var history = History();

        history.Record(Plain(40), Now);

        Assert.Empty(history.RatePoints);
    }

    [Fact]
    public void Snapshot_without_meter_records_nothing()
    {
        var history = History();

        history.Record(State(null), Now);

        Assert.Empty(history.RatePoints);
        Assert.Empty(history.Days);
    }

    [Theory]
    [InlineData(9.999, 1)]
    [InlineData(10, 2)]
    public void Rate_points_keep_10_seconds_distance(double seconds, int count)
    {
        var history = History();
        var later = Now.AddSeconds(seconds);

        history.Record(Paced(Now), Now);
        history.Record(Paced(later), later);

        Assert.Equal(count, history.RatePoints.Count);
    }

    [Fact]
    public void Rate_points_older_than_5_hours_fall_out()
    {
        var history = History();
        history.Record(Paced(Now), Now);
        var edge = Now.AddHours(5);
        history.Record(Paced(edge), edge);

        Assert.Equal(2, history.RatePoints.Count);

        var past = edge.AddSeconds(1);
        history.Record(Paced(past.AddSeconds(10)), past.AddSeconds(10));

        Assert.Equal(edge, history.RatePoints[0].At);
    }

    // 10 s spacing fills 5 h with 1801 points, so only an older file can reach the cap.
    [Fact]
    public void Rate_points_are_capped_at_2500()
    {
        var points = Enumerable.Range(0, 3000).Select(i => new { At = Now.AddSeconds(i), Deviation = 1.0 });
        File.WriteAllText(_paths.History(ToolId.Claude), JsonSerializer.Serialize(points));
        var history = History();
        var later = Now.AddHours(1);

        history.Record(Paced(later), later);

        Assert.Equal(2500, history.RatePoints.Count);
        Assert.Equal(later, history.RatePoints[^1].At);
    }

    [Theory]
    [InlineData(RefreshOutcomeKind.Failed)]
    [InlineData(RefreshOutcomeKind.RateLimited)]
    [InlineData(RefreshOutcomeKind.NeedsCredential)]
    [InlineData(null)]
    public void Only_fresh_results_count(RefreshOutcomeKind? outcome)
    {
        var history = History();

        history.Record(State(Meter(40, Now.AddHours(2.5), TimeSpan.FromHours(5)), outcome), Now);

        Assert.Empty(history.RatePoints);
        Assert.Empty(history.Days);
    }

    [Fact]
    public void Unchanged_results_count()
    {
        var history = History();

        history.Record(State(Meter(40, Now.AddHours(2.5), TimeSpan.FromHours(5)), RefreshOutcomeKind.Unchanged), Now);

        Assert.Single(history.RatePoints);
    }

    [Fact]
    public void Tray_override_picks_the_meter()
    {
        var history = History();
        var state = State(Meter(40, null)) with
        {
            Snapshot = new ProviderUsageSnapshot("Plan", [Meter(40, null), Meter(70, null, id: "week")], Now, "five"),
        };

        history.Record(state, Now, trayMeterOverride: "week");

        Assert.Equal(70, Assert.Single(history.Days).PeakPercent);
    }

    [Fact]
    public void First_value_of_a_day_opens_an_entry()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(40, reset), Now);

        var day = Assert.Single(history.Days);
        Assert.Equal(new DateOnly(2026, 11, 2), day.Date);
        Assert.Equal(40, day.PeakPercent);
        Assert.Equal(1, day.SessionCount);
        Assert.Equal(0, day.CompletedUsage);
        Assert.Equal(reset, day.WindowResetAt);
        Assert.Equal(40, day.LastPercent);
    }

    [Fact]
    public void Day_needs_no_pace_or_window()
    {
        var history = History();

        history.Record(Plain(40), Now);

        Assert.Single(history.Days);
        Assert.Empty(history.RatePoints);
    }

    [Fact]
    public void Day_follows_the_local_time_zone()
    {
        var history = History(Vienna);
        var lateEvening = new DateTimeOffset(2026, 11, 2, 23, 30, 0, TimeSpan.Zero);

        history.Record(Plain(40), lateEvening);

        Assert.Equal(new DateOnly(2026, 11, 3), Assert.Single(history.Days).Date);
    }

    [Fact]
    public void New_day_opens_a_new_entry()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(10, reset), Now.AddDays(1));

        Assert.Equal(2, history.Days.Count);
        Assert.Equal(10, history.Days[1].PeakPercent);
        Assert.Equal(1, history.Days[1].SessionCount);
    }

    [Fact]
    public void Window_running_over_midnight_counts_only_the_growth()
    {
        var history = History();
        var reset = Now.AddDays(3);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(55, reset), Now.AddDays(1));

        Assert.Equal(40, history.Days[0].TotalUsage);
        Assert.Equal(15, history.Days[1].TotalUsage);
    }

    [Fact]
    public void Window_running_over_midnight_without_growth_counts_nothing()
    {
        var history = History();
        var reset = Now.AddDays(3);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(40, reset), Now.AddDays(1));

        Assert.Equal(0, history.Days[1].TotalUsage);
    }

    [Fact]
    public void New_window_on_a_new_day_counts_the_full_value()
    {
        var history = History();

        history.Record(Plain(40, Now.AddHours(1)), Now);
        history.Record(Plain(10, Now.AddDays(1).AddHours(5)), Now.AddDays(1));

        Assert.Equal(10, history.Days[1].TotalUsage);
    }

    [Fact]
    public void Window_change_after_a_carried_over_start_sums_correctly()
    {
        var history = History();
        var reset = Now.AddDays(3);
        var later = Now.AddDays(1);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(55, reset), later);
        history.Record(Plain(5, reset.AddDays(1)), later.AddHours(1));
        history.Record(Plain(8, reset.AddDays(1)), later.AddHours(2));

        Assert.Equal(15 + 8, history.Days[1].TotalUsage);
    }

    [Fact]
    public void Peak_within_a_window_is_the_maximum()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(60, reset), Now.AddMinutes(1));
        history.Record(Plain(50, reset), Now.AddMinutes(2));

        var day = Assert.Single(history.Days);
        Assert.Equal(60, day.PeakPercent);
        Assert.Equal(50, day.LastPercent);
        Assert.Equal(1, day.SessionCount);
    }

    [Fact]
    public void Later_reset_by_exactly_10_minutes_is_the_same_window()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(30, reset.AddMinutes(10)), Now.AddMinutes(1));

        var day = Assert.Single(history.Days);
        Assert.Equal(1, day.SessionCount);
        Assert.Equal(40, day.PeakPercent);
    }

    [Fact]
    public void Later_reset_by_more_than_10_minutes_moves_the_peak()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(40, reset), Now);
        history.Record(Plain(5, reset.AddMinutes(10).AddSeconds(1)), Now.AddHours(1));

        var day = Assert.Single(history.Days);
        Assert.Equal(40, day.CompletedUsage);
        Assert.Equal(5, day.PeakPercent);
        Assert.Equal(2, day.SessionCount);
        Assert.Equal(45, day.TotalUsage);
    }

    [Fact]
    public void Daily_usage_may_exceed_100()
    {
        var history = History();
        var reset = Now.AddHours(1);

        history.Record(Plain(90, reset), Now);
        history.Record(Plain(80, reset.AddHours(5)), Now.AddHours(2));

        Assert.Equal(170, Assert.Single(history.Days).TotalUsage);
    }

    [Fact]
    public void Without_reset_a_drop_of_more_than_5_points_is_a_new_window()
    {
        var history = History();

        history.Record(Plain(40), Now);
        history.Record(Plain(34.9), Now.AddMinutes(1));

        var day = Assert.Single(history.Days);
        Assert.Equal(40, day.CompletedUsage);
        Assert.Equal(34.9, day.PeakPercent);
    }

    [Fact]
    public void Without_reset_a_drop_of_exactly_5_points_is_the_same_window()
    {
        var history = History();

        history.Record(Plain(40), Now);
        history.Record(Plain(35), Now.AddMinutes(1));

        Assert.Equal(1, Assert.Single(history.Days).SessionCount);
    }

    [Fact]
    public void Without_reset_a_last_value_under_5_never_changes_the_window()
    {
        var history = History();

        history.Record(Plain(4.9), Now);
        history.Record(Plain(-1), Now.AddMinutes(1));

        Assert.Equal(1, Assert.Single(history.Days).SessionCount);
    }

    [Fact]
    public void Changing_the_tray_meter_is_not_a_window_change()
    {
        var history = History();
        var state = (string id, double used, DateTimeOffset reset) =>
            State(Meter(used, reset, id: id));

        history.Record(state("five", 40, Now.AddHours(1)), Now);
        history.Record(state("week", 20, Now.AddDays(3)), Now.AddMinutes(1));

        var day = Assert.Single(history.Days);
        Assert.Equal(1, day.SessionCount);
        Assert.Equal(0, day.CompletedUsage);
        Assert.Equal(40, day.PeakPercent);
        Assert.Equal("week", day.MeterId);
    }

    [Fact]
    public void Window_changes_are_tracked_for_the_new_meter_after_a_switch()
    {
        var history = History();
        var state = (string id, double used, DateTimeOffset reset) =>
            State(Meter(used, reset, id: id));
        var weekReset = Now.AddDays(3);

        history.Record(state("five", 40, Now.AddHours(1)), Now);
        history.Record(state("week", 20, weekReset), Now.AddMinutes(1));
        history.Record(state("week", 2, weekReset.AddDays(7)), Now.AddMinutes(2));

        Assert.Equal(2, Assert.Single(history.Days).SessionCount);
    }

    [Fact]
    public void Exactly_182_days_stay()
    {
        var history = History();

        for (var i = 0; i < 183; i++)
        {
            history.Record(Plain(40), Now.AddDays(i));
        }

        Assert.Equal(182, history.Days.Count);
        Assert.Equal(new DateOnly(2026, 11, 3), history.Days[0].Date);
    }

    [Fact]
    public void Clock_going_back_a_day_leaves_days_alone()
    {
        var history = History();

        history.Record(Plain(40), Now);
        history.Record(Plain(90), Now.AddDays(-1));

        Assert.Equal(40, Assert.Single(history.Days).PeakPercent);
    }

    [Fact]
    public void First_record_is_saved_at_once()
    {
        History().Record(Paced(Now), Now);

        Assert.Single(History().RatePoints);
    }

    [Fact]
    public void Saving_happens_at_most_once_a_minute()
    {
        var history = History();

        history.Record(Paced(Now), Now);
        var soon = Now.AddSeconds(50);
        history.Record(Paced(soon), soon);

        Assert.Single(History().RatePoints);

        var minute = Now.AddSeconds(60);
        history.Record(Paced(minute), minute);

        Assert.Equal(3, History().RatePoints.Count);
    }

    [Fact]
    public void Same_values_do_not_rewrite_the_files()
    {
        var history = History();
        var reset = Now.AddHours(1);
        history.Record(Plain(40, reset), Now);
        File.Delete(_paths.Daily(ToolId.Claude));

        history.Record(Plain(40, reset), Now.AddMinutes(2));

        Assert.False(File.Exists(_paths.Daily(ToolId.Claude)));
    }

    [Fact]
    public void Flush_saves_what_the_minute_held_back()
    {
        var history = History();
        var soon = Now.AddSeconds(30);

        history.Record(Paced(Now), Now);
        history.Record(Paced(soon), soon);
        history.Flush();

        Assert.Equal(2, History().RatePoints.Count);
    }

    [Fact]
    public void Days_survive_a_restart()
    {
        var reset = Now.AddHours(1);
        var history = History();

        history.Record(Plain(40, reset), Now);
        history.Flush();

        var restarted = History();
        restarted.Record(Plain(60, reset), Now.AddMinutes(5));

        var day = Assert.Single(restarted.Days);
        Assert.Equal(60, day.PeakPercent);
        Assert.Equal(1, day.SessionCount);
    }

    [Fact]
    public void Write_error_does_not_throw_and_retries_later()
    {
        var blocked = _paths.History(ToolId.Claude);
        Directory.CreateDirectory(blocked);
        var history = History();

        history.Record(Paced(Now), Now);
        Directory.Delete(blocked);
        history.Flush();

        Assert.Single(History().RatePoints);
    }

    [Fact]
    public void Unreadable_files_are_not_overwritten()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var rate = _paths.History(ToolId.Claude);
        var daily = _paths.Daily(ToolId.Claude);
        File.WriteAllText(rate, "[]");
        File.WriteAllText(daily, "[]");
        File.SetUnixFileMode(rate, UnixFileMode.None);
        File.SetUnixFileMode(daily, UnixFileMode.None);
        var history = History();

        history.Record(Paced(Now), Now);
        history.Flush();

        Assert.Single(history.RatePoints);
        File.SetUnixFileMode(rate, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.SetUnixFileMode(daily, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal("[]", File.ReadAllText(rate));
        Assert.Equal("[]", File.ReadAllText(daily));
    }

    [Fact]
    public void Broken_rate_file_is_kept_as_corrupt_copy()
    {
        File.WriteAllText(_paths.History(ToolId.Claude), "{ kaputt");

        Assert.Empty(History().RatePoints);
        Assert.Equal("{ kaputt", File.ReadAllText(_paths.History(ToolId.Claude) + ".corrupt"));
    }

    [Fact]
    public void Broken_daily_file_is_kept_as_corrupt_copy()
    {
        File.WriteAllText(_paths.Daily(ToolId.Claude), "[ { \"Date\": 1 ]");

        Assert.Empty(History().Days);
        Assert.Equal("[ { \"Date\": 1 ]", File.ReadAllText(_paths.Daily(ToolId.Claude) + ".corrupt"));
    }

    [Fact]
    public void Each_tool_has_its_own_files()
    {
        Assert.EndsWith("history-claude.json", _paths.History(ToolId.Claude));
        Assert.EndsWith("daily-copilot.json", _paths.Daily(ToolId.Copilot));
        Assert.EndsWith("snapshots.json", _paths.Snapshots);
    }
}
