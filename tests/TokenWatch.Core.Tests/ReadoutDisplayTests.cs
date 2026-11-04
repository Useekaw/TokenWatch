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

    // Values as the readout lines them up: per window value, pace, time left; windows apart by two spaces.
    private static string Line(ReadoutSegment segment) =>
        string.Join("  ", segment.Values.Select(value =>
            string.Join(" ", new[] { value.Value, value.Pace, value.TimeLeft }.Where(part => part is not null))));

    private static ReadoutOptions Switches(bool fiveHour, bool week, bool pace, bool timeLeft) =>
        new(fiveHour, week, pace, timeLeft);

    [Fact]
    public void Default_is_five_hours_with_pace() =>
        Assert.Equal(new ReadoutOptions(FiveHour: true, Week: false, Pace: true, TimeLeft: false), Default);

    [Fact]
    public void Five_hours_alone_shows_the_rounded_percent_only()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(41.6, 20), Weekly(30))), Switches(true, false, false, false));

        Assert.Equal("42%", Line(segment));
    }

    [Fact]
    public void Pace_adds_the_delta_with_arrow()
    {
        // 60 % used at 50 % elapsed: 10 points over pace.
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))));

        Assert.Equal("60% ▲10", Line(segment));
        Assert.Equal(PaceDirection.Over, segment.Values[0].Direction);
    }

    [Fact]
    public void Pace_shows_under_pace_with_down_arrow()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(30, 50))));

        Assert.Equal("▼20", segment.Values[0].Pace);
        Assert.Equal(PaceDirection.Under, segment.Values[0].Direction);
    }

    [Fact]
    public void Pace_below_one_point_shows_no_delta()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(50.9, 50))));

        Assert.Null(segment.Values[0].Pace);
        Assert.Equal(PaceDirection.None, segment.Values[0].Direction);
    }

    [Fact]
    public void Pace_of_exactly_one_point_shows_the_delta()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(51, 50))));

        Assert.Equal("▲1", segment.Values[0].Pace);
    }

    [Fact]
    public void Time_left_adds_the_time_until_reset()
    {
        // Half of five hours left.
        var segment = One(State(ToolId.Claude, Snapshot(Short(40, 50))), Switches(true, false, false, true));

        Assert.Equal("40% 2h 30m", Line(segment));
    }

    [Fact]
    public void Time_left_without_reset_is_left_out()
    {
        var meter = Short(40) with { ResetAt = null };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Switches(true, false, false, true));

        Assert.Equal("40%", Line(segment));
    }

    // Claude has 5 h and a week, Codex only a week (its tray meter), Copilot only a month.
    [Theory]
    [InlineData(true, false, false, false, "60%", "44%", "11%")]
    [InlineData(true, false, true, false, "60% ▲10", "44% ▼6", "11% ▼39")]
    [InlineData(true, false, false, true, "60% 2h 30m", "44% 3T 12h", "11% 15T")]
    [InlineData(true, false, true, true, "60% ▲10 2h 30m", "44% ▼6 3T 12h", "11% ▼39 15T")]
    [InlineData(false, true, false, false, "31%", "44%", "11%")]
    [InlineData(false, true, true, false, "31% ▼19", "44% ▼6", "11% ▼39")]
    [InlineData(false, true, false, true, "31% 3T 12h", "44% 3T 12h", "11% 15T")]
    [InlineData(false, true, true, true, "31% ▼19 3T 12h", "44% ▼6 3T 12h", "11% ▼39 15T")]
    [InlineData(true, true, false, false, "60%  31%", "44%", "11%")]
    [InlineData(true, true, true, false, "60% ▲10  31% ▼19", "44% ▼6", "11% ▼39")]
    [InlineData(true, true, false, true, "60% 2h 30m  31% 3T 12h", "44% 3T 12h", "11% 15T")]
    [InlineData(true, true, true, true, "60% ▲10 2h 30m  31% ▼19 3T 12h", "44% ▼6 3T 12h", "11% ▼39 15T")]
    [InlineData(false, false, false, false, "", "", "")]
    [InlineData(false, false, true, false, "", "", "")]
    [InlineData(false, false, false, true, "", "", "")]
    [InlineData(false, false, true, true, "", "", "")]
    public void Every_switch_combination(
        bool fiveHour, bool week, bool pace, bool timeLeft, string claude, string codex, string copilot)
    {
        var options = Switches(fiveHour, week, pace, timeLeft);
        var month = Percent("premium", 11, 50, TimeSpan.FromDays(30));

        Assert.Equal(claude, Line(One(State(ToolId.Claude, Snapshot(Short(60, 50), Weekly(31, 50))), options)));
        Assert.Equal(codex, Line(One(State(ToolId.Codex, Snapshot(Weekly(44, 50, "weekly"))), options)));
        Assert.Equal(copilot, Line(One(State(ToolId.Copilot, Snapshot(month)), options)));
    }

    [Fact]
    public void All_switches_off_leaves_only_the_logo()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))), Switches(false, false, true, true));

        Assert.Empty(segment.Values);
        Assert.Equal(ToolId.Claude, segment.Tool);
        Assert.Equal(DangerLevel.Idle, segment.Danger);
    }

    [Fact]
    public void Week_shows_the_week_meter_for_codex_with_both_windows()
    {
        var segment = One(
            State(ToolId.Codex, Snapshot(Short(10, id: "session"), Weekly(44, id: "weekly"))),
            Switches(false, true, false, false));

        Assert.Equal("44%", Line(segment));
    }

    [Fact]
    public void Week_slot_takes_a_longer_window_too()
    {
        var month = Percent("weekly", 12, 50, TimeSpan.FromDays(30));
        var segment = One(State(ToolId.Codex, Snapshot(Short(10, id: "session"), month)), Switches(false, true, false, false));

        Assert.Equal("12%", Line(segment));
    }

    [Fact]
    public void Week_slot_needs_at_least_seven_days()
    {
        var almost = Percent("weekly", 12, 50, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        var segment = One(State(ToolId.Codex, Snapshot(Short(10, id: "session"), almost)), Switches(false, true, false, false));

        // Falls back to the tray meter.
        Assert.Equal("10%", Line(segment));
    }

    [Fact]
    public void Week_without_week_meter_falls_back_to_the_tray_meter()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(22))), Switches(false, true, false, false));

        Assert.Equal("22%", Line(segment));
    }

    [Fact]
    public void Five_hours_and_week_without_week_shows_one_value()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(42))), Switches(true, true, false, false));

        Assert.Equal("42%", Line(segment));
    }

    [Fact]
    public void Each_value_keeps_the_danger_of_its_meter()
    {
        // Five hours idle, the week far over pace and at its limit.
        var segment = One(State(ToolId.Claude, Snapshot(Short(0), Weekly(100))), Switches(true, true, false, false));

        Assert.Equal(DangerLevel.Idle, segment.Values[0].Danger);
        Assert.Equal(DangerLevel.Alert, segment.Values[1].Danger);
        Assert.Equal(DangerLevel.Alert, segment.Danger);
    }

    [Fact]
    public void At_the_limit_the_time_until_reset_replaces_100()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(100, 60))));

        Assert.Equal("2h", segment.Values[0].Value);
        Assert.Equal(DangerLevel.Alert, segment.Danger);
    }

    [Fact]
    public void At_the_limit_the_time_left_does_not_show_twice()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(100, 60))), Switches(true, false, false, true));

        Assert.Equal("2h", Line(segment));
    }

    [Fact]
    public void Above_the_limit_the_time_until_reset_replaces_the_percent()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(130, 60))), Switches(true, false, false, false));

        Assert.Equal("2h", Line(segment));
    }

    [Fact]
    public void Just_below_the_limit_stays_a_percent()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(99.4, 60))), Switches(true, false, false, false));

        Assert.Equal("99%", Line(segment));
    }

    [Fact]
    public void An_account_that_continues_past_the_limit_keeps_the_percent()
    {
        var meter = Short(120, 60) with { ContinuesPastLimit = true };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Switches(true, false, false, false));

        Assert.Equal("120%", Line(segment));
    }

    [Fact]
    public void Remaining_shows_the_rest_of_the_limit()
    {
        var segment = One(
            State(ToolId.Claude, Snapshot(Short(42), Weekly(31))),
            Switches(true, true, false, false) with { ShowRemaining = true });

        Assert.Equal("58%  69%", Line(segment));
    }

    [Fact]
    public void Remaining_never_goes_below_zero()
    {
        var meter = Short(120, 60) with { ContinuesPastLimit = true };
        var segment = One(State(ToolId.Claude, Snapshot(meter)), Switches(true, false, false, false) with { ShowRemaining = true });

        Assert.Equal("0%", Line(segment));
    }

    [Fact]
    public void Remaining_keeps_the_pace_delta_of_the_usage()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(60, 50))), Default with { ShowRemaining = true });

        Assert.Equal("40% ▲10", Line(segment));
    }

    [Fact]
    public void Remaining_at_the_limit_still_shows_the_time()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(100, 60))), Default with { ShowRemaining = true });

        Assert.Equal("2h", segment.Values[0].Value);
    }

    [Fact]
    public void Without_snapshot_the_value_is_a_dash_and_idle()
    {
        var segment = One(State(ToolId.Claude, null, outcome: null));

        Assert.Equal("—", Line(segment));
        Assert.Equal(DangerLevel.Idle, segment.Danger);
    }

    [Fact]
    public void Missing_sign_in_stays_idle_and_keeps_the_last_value()
    {
        var segment = One(State(ToolId.Claude, Snapshot(Short(95, 50)), RefreshOutcomeKind.NeedsCredential));

        Assert.Equal("95%", segment.Values[0].Value);
        Assert.Equal(DangerLevel.Idle, segment.Danger);
    }

    [Fact]
    public void Pace_follows_the_work_days_in_a_week_window()
    {
        // Monday 2026-11-02 00:00 to the next Monday; now is Sunday noon. Five work days have passed fully.
        var week = new WorkWeek(WorkDays.All & ~(WorkDays.Saturday | WorkDays.Sunday), TimeZoneInfo.Utc);
        var now = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);
        var meter = new ProviderMeter("seven_day", "seven_day", MeterKind.Percent)
        {
            Used = 100.0 * 5 / 7,
            ResetAt = new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero),
            WindowLength = Week,
        };
        var state = new ProviderState(ToolId.Claude, Snapshot(meter), RefreshOutcomeKind.Changed, null, now, null, true);
        var states = new Dictionary<ToolId, ProviderState> { [ToolId.Claude] = state };

        var plain = Assert.Single(ReadoutDisplay.Describe(states, Default, De, now).Segments);
        var work = Assert.Single(ReadoutDisplay.Describe(states, Default, De with { WorkWeek = week }, now).Segments);

        // Calendar: 71 % used at 93 % elapsed. Work days: all of the work time has passed.
        Assert.Equal("▼21", plain.Values[0].Pace);
        Assert.Equal("▼29", work.Values[0].Pace);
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
            .Select(index => new ReadoutSegment(
                ToolId.Claude,
                [new ReadoutValue($"{index}%", null, PaceDirection.None, null, DangerLevel.Normal)]))
            .ToList();

        var model = ReadoutDisplay.Limit(segments);

        Assert.Equal(shown, model.Segments.Count);
        Assert.Equal(overflow, model.Overflow);
        Assert.Equal("0%", model.Segments[0].Values[0].Value);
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
