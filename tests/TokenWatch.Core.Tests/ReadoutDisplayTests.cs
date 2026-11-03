using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class ReadoutDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);
    private static readonly ReadoutOptions Default = new();

    private static ProviderMeter Percent(string id, double used, double elapsedPercent, TimeSpan window) =>
        new(id, id, MeterKind.Percent)
        {
            Used = used,
            ResetAt = Now + window * (1 - elapsedPercent / 100),
            WindowLength = window,
        };

    private static ProviderMeter Short(double used, double elapsedPercent = 50, string id = "five_hour") =>
        Percent(id, used, elapsedPercent, FiveHours);

    private static ProviderMeter Weekly(double used, double elapsedPercent = 50, string id = "seven_day") =>
        Percent(id, used, elapsedPercent, Week);

    private static ProviderState State(
        ToolId tool,
        ProviderUsageSnapshot? snapshot,
        RefreshOutcomeKind? outcome = RefreshOutcomeKind.Changed,
        bool configured = true) =>
        new(tool, snapshot, outcome, null, Now, null, configured);

    private static ProviderUsageSnapshot Snapshot(params ProviderMeter[] meters) =>
        new("pro", meters, Now, meters.FirstOrDefault()?.Id);

    private static ReadoutSegment One(ProviderState state, ReadoutOptions? options = null) =>
        Assert.Single(ReadoutDisplay.Describe(
            new Dictionary<ToolId, ProviderState> { [state.Id] = state },
            options ?? Default,
            De,
            Now).Segments);

    [Fact]
    public void Default_mode_is_five_hours_with_pace() =>
        Assert.Equal(ReadoutMode.FiveHourPace, Default.Mode);

    [Fact]
    public void Five_hour_mode_shows_the_rounded_percent_only()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(41.6, 20), Weekly(30))),
            Default with { Mode = ReadoutMode.FiveHour });

        Assert.Equal("42%", segment.Value);
        Assert.Null(segment.Second);
    }

    [Fact]
    public void Pace_mode_adds_the_delta_with_arrow()
    {
        // 60 % used at 50 % elapsed: 10 points over pace.
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))));

        Assert.Equal("60%", segment.Value);
        Assert.Equal("▲10", segment.Second);
        Assert.Equal(PaceDirection.Over, segment.Pace);
    }

    [Fact]
    public void Pace_mode_shows_under_pace_with_down_arrow()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(30, 50))));

        Assert.Equal("▼20", segment.Second);
        Assert.Equal(PaceDirection.Under, segment.Pace);
    }

    [Fact]
    public void Pace_below_one_point_shows_no_delta()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(50.9, 50))));

        Assert.Null(segment.Second);
        Assert.Equal(PaceDirection.None, segment.Pace);
    }

    [Fact]
    public void Pace_of_exactly_one_point_shows_the_delta()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(51, 50))));

        Assert.Equal("▲1", segment.Second);
    }

    [Fact]
    public void Time_left_mode_shows_the_time_until_reset()
    {
        // Half of five hours left.
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(40, 50))),
            Default with { Mode = ReadoutMode.TimeLeft });

        Assert.Equal("2h 30m", segment.Value);
        Assert.Null(segment.Second);
    }

    [Fact]
    public void Time_left_mode_without_reset_shows_no_value()
    {
        var meter = Short(40) with { ResetAt = null };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Default with { Mode = ReadoutMode.TimeLeft });

        Assert.Equal("—", segment.Value);
    }

    [Fact]
    public void Five_hour_and_time_mode_shows_both()
    {
        var segment = One(
            State(ToolId.Codex, Snapshot(Short(18, 80, "session"))),
            Default with { Mode = ReadoutMode.FiveHourTime });

        Assert.Equal("18%", segment.Value);
        Assert.Equal("1h", segment.Second);
    }

    [Fact]
    public void Week_mode_shows_the_week_meter_for_claude()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(10), Weekly(31, 50))),
            Default with { Mode = ReadoutMode.Week });

        Assert.Equal("31%", segment.Value);
    }

    [Fact]
    public void Week_mode_shows_the_week_meter_for_codex()
    {
        var segment = One(
            State(ToolId.Codex, Snapshot(Short(10, id: "session"), Weekly(44, id: "weekly"))),
            Default with { Mode = ReadoutMode.Week });

        Assert.Equal("44%", segment.Value);
    }

    [Fact]
    public void Week_slot_takes_a_longer_window_too()
    {
        var month = Percent("weekly", 12, 50, TimeSpan.FromDays(30));
        var segment = One(State(ToolId.Codex, Snapshot(Short(10, id: "session"), month)), Default with { Mode = ReadoutMode.Week });

        Assert.Equal("12%", segment.Value);
    }

    [Fact]
    public void Week_slot_needs_at_least_seven_days()
    {
        var almost = Percent("weekly", 12, 50, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        var segment = One(State(ToolId.Codex, Snapshot(Short(10, id: "session"), almost)), Default with { Mode = ReadoutMode.Week });

        // Falls back to the tray meter.
        Assert.Equal("10%", segment.Value);
    }

    [Fact]
    public void Week_mode_without_week_meter_falls_back_to_the_tray_meter()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(22))), Default with { Mode = ReadoutMode.Week });

        Assert.Equal("22%", segment.Value);
    }

    [Fact]
    public void Five_hour_and_week_mode_shows_both()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(42), Weekly(31))),
            Default with { Mode = ReadoutMode.FiveHourWeek });

        Assert.Equal("42%", segment.Value);
        Assert.Equal("31%", segment.Second);
    }

    [Fact]
    public void Five_hour_and_week_mode_without_week_shows_one_value()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(42))), Default with { Mode = ReadoutMode.FiveHourWeek });

        Assert.Equal("42%", segment.Value);
        Assert.Null(segment.Second);
    }

    [Fact]
    public void Danger_follows_the_shown_meter()
    {
        // Five hours idle, the week far over pace and near its limit.
        var state = State(ToolId.Claude, Snapshot(Short(0), Weekly(100)));

        Assert.Equal(DangerLevel.Idle, One(state, Default with { Mode = ReadoutMode.FiveHour }).Danger);
        Assert.Equal(DangerLevel.Alert, One(state, Default with { Mode = ReadoutMode.Week }).Danger);
    }

    [Fact]
    public void At_the_limit_the_time_until_reset_replaces_100()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(100, 60))));

        Assert.Equal("2h", segment.Value);
        Assert.Equal(DangerLevel.Alert, segment.Danger);
    }

    [Fact]
    public void Above_the_limit_the_time_until_reset_replaces_the_percent()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(130, 60))), Default with { Mode = ReadoutMode.FiveHour });

        Assert.Equal("2h", segment.Value);
    }

    [Fact]
    public void Just_below_the_limit_stays_a_percent()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(99.4, 60))), Default with { Mode = ReadoutMode.FiveHour });

        Assert.Equal("99%", segment.Value);
    }

    [Fact]
    public void An_account_that_continues_past_the_limit_keeps_the_percent()
    {
        var meter = Short(120, 60) with { ContinuesPastLimit = true };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Default with { Mode = ReadoutMode.FiveHour });

        Assert.Equal("120%", segment.Value);
    }

    [Fact]
    public void Remaining_shows_the_rest_of_the_limit()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(42), Weekly(31))),
            Default with { Mode = ReadoutMode.FiveHourWeek, ShowRemaining = true });

        Assert.Equal("58%", segment.Value);
        Assert.Equal("69%", segment.Second);
    }

    [Fact]
    public void Remaining_never_goes_below_zero()
    {
        var meter = Short(120, 60) with { ContinuesPastLimit = true };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Default with { Mode = ReadoutMode.FiveHour, ShowRemaining = true });

        Assert.Equal("0%", segment.Value);
    }

    [Fact]
    public void Remaining_keeps_the_pace_delta_of_the_usage()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))), Default with { ShowRemaining = true });

        Assert.Equal("40%", segment.Value);
        Assert.Equal("▲10", segment.Second);
    }

    [Fact]
    public void Remaining_at_the_limit_still_shows_the_time()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(100, 60))), Default with { ShowRemaining = true });

        Assert.Equal("2h", segment.Value);
    }

    [Fact]
    public void Without_snapshot_the_value_is_a_dash_and_idle()
    {
        var segment = One(State(ToolId.Claude, null, outcome: null));

        Assert.Equal("—", segment.Value);
        Assert.Null(segment.Second);
        Assert.Equal(DangerLevel.Idle, segment.Danger);
    }

    [Fact]
    public void Missing_sign_in_stays_idle_and_keeps_the_last_value()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(95, 50)), RefreshOutcomeKind.NeedsCredential));

        Assert.Equal("95%", segment.Value);
        Assert.Equal(DangerLevel.Idle, segment.Danger);
    }

    [Fact]
    public void Labels_are_short_tool_names()
    {
        Assert.Equal("CLA", One(State(ToolId.Claude, null)).Label);
        Assert.Equal("COD", One(State(ToolId.Codex, null)).Label);
        Assert.Equal("COP", One(State(ToolId.Copilot, null)).Label);
    }

    [Fact]
    public void Compact_drops_the_second_value()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))), Default with { Compact = true });

        Assert.Equal("60%", segment.Value);
        Assert.Null(segment.Second);
    }

    [Fact]
    public void Ultra_compact_drops_the_second_value_too()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(42), Weekly(31))),
            Default with { Mode = ReadoutMode.FiveHourWeek, UltraCompact = true });

        Assert.Null(segment.Second);
    }

    [Fact]
    public void Segments_follow_the_visible_tools_in_order()
    {
        var states = new Dictionary<ToolId, ProviderState>
        {
            [ToolId.Codex] = State(ToolId.Codex, Snapshot(Short(18))),
            [ToolId.Claude] = State(ToolId.Claude, Snapshot(Short(42))),
            [ToolId.Copilot] = State(ToolId.Copilot, null, outcome: null, configured: false),
        };

        var model = ReadoutDisplay.Describe(states, Default, De, Now);

        Assert.Equal([ToolId.Claude, ToolId.Codex], model.Segments.Select(segment => segment.Tool));
        Assert.Equal(0, model.Overflow);
    }

    [Fact]
    public void Hidden_tools_are_left_out()
    {
        var states = new Dictionary<ToolId, ProviderState>
        {
            [ToolId.Claude] = State(ToolId.Claude, Snapshot(Short(42))),
            [ToolId.Codex] = State(ToolId.Codex, Snapshot(Short(18))),
        };

        var model = ReadoutDisplay.Describe(states, Default, De, Now, tool => tool == ToolId.Claude);

        Assert.Equal([ToolId.Codex], model.Segments.Select(segment => segment.Tool));
    }

    [Fact]
    public void All_tools_hidden_gives_no_segments()
    {
        var states = new Dictionary<ToolId, ProviderState> { [ToolId.Claude] = State(ToolId.Claude, Snapshot(Short(42))) };

        var model = ReadoutDisplay.Describe(states, Default, De, Now, _ => true);

        Assert.Empty(model.Segments);
    }

    [Theory]
    [InlineData(7, 7, 0)]
    [InlineData(8, 8, 0)]
    [InlineData(9, 8, 1)]
    [InlineData(11, 8, 3)]
    public void At_most_eight_segments_the_rest_is_counted(int count, int shown, int overflow)
    {
        var segments = Enumerable.Range(0, count)
            .Select(index => new ReadoutSegment(ToolId.Claude, $"S{index}", "1%", null, DangerLevel.Normal, PaceDirection.None))
            .ToList();

        var model = ReadoutDisplay.Limit(segments);

        Assert.Equal(shown, model.Segments.Count);
        Assert.Equal(overflow, model.Overflow);
        Assert.Equal("S0", model.Segments[0].Label);
    }

    [Theory]
    [InlineData(DangerLevel.Idle, false, ReadoutTone.Idle)]
    [InlineData(DangerLevel.Normal, false, ReadoutTone.Text)]
    [InlineData(DangerLevel.Caution, false, ReadoutTone.Caution)]
    [InlineData(DangerLevel.Alert, false, ReadoutTone.Alert)]
    [InlineData(DangerLevel.Idle, true, ReadoutTone.Text)]
    [InlineData(DangerLevel.Caution, true, ReadoutTone.Text)]
    [InlineData(DangerLevel.Alert, true, ReadoutTone.Text)]
    public void Tone_follows_danger_unless_monochrome(DangerLevel danger, bool monochrome, ReadoutTone tone) =>
        Assert.Equal(tone, ReadoutDisplay.ToneOf(danger, monochrome));

    [Theory]
    [InlineData(30, "<1m", "<1m")]
    [InlineData(59, "<1m", "<1m")]
    [InlineData(60, "1m", "1m")]
    [InlineData(45 * 60, "45m", "45m")]
    [InlineData(2 * 3600 + 14 * 60, "2h 14m", "2h 14m")]
    [InlineData(3 * 3600, "3h", "3h")]
    [InlineData(26 * 3600 + 5 * 60, "1d 2h", "1T 2h")]
    [InlineData(3 * 86400, "3d", "3T")]
    public void Short_duration_fits_the_taskbar(int seconds, string english, string german)
    {
        var span = TimeSpan.FromSeconds(seconds);

        Assert.Equal(english, ReadoutDisplay.ShortDuration(span, Language.English));
        Assert.Equal(german, ReadoutDisplay.ShortDuration(span, Language.German));
    }
}
