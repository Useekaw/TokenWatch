using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class BestToolTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);

    // Elapsed 60 % of 5 h, so 3 h have passed and 2 h remain.
    private static readonly TimeSpan Elapsed = TimeSpan.FromHours(3);

    // Used percent whose burn ETA after three hours is exactly the given time.
    private static double UsedForEta(TimeSpan eta) => 100 * Elapsed.TotalSeconds / (Elapsed.TotalSeconds + eta.TotalSeconds);

    private static ProviderMeter Meter(double used, TimeSpan? remaining = null, TimeSpan? window = null) =>
        new("five_hour", "5 h", MeterKind.Percent)
        {
            Used = used,
            ResetAt = Now + (remaining ?? Window - Elapsed),
            WindowLength = window ?? Window,
        };

    private static ProviderState State(
        ToolId tool,
        ProviderMeter? meter,
        TimeSpan? age = null,
        bool configured = true,
        RefreshOutcomeKind outcome = RefreshOutcomeKind.Changed)
    {
        var updated = Now - (age ?? TimeSpan.FromMinutes(1));
        var snapshot = meter is null ? null : new ProviderUsageSnapshot("pro", [meter], updated, meter.Id);
        return new ProviderState(tool, snapshot, outcome, null, updated, null, configured);
    }

    private static IReadOnlyDictionary<ToolId, ProviderState> States(params ProviderState[] states) =>
        states.ToDictionary(state => state.Id);

    // Claude endangered: limit in 20 min, two hours before the reset.
    private static ProviderState Tight(ToolId tool = ToolId.Claude) => State(tool, Meter(UsedForEta(TimeSpan.FromMinutes(20))));

    private static ProviderState Healthy(ToolId tool = ToolId.Codex, double used = 20) => State(tool, Meter(used));

    [Fact]
    public void No_hint_when_both_are_fine() =>
        Assert.Null(BestTool.Recommend(States(Healthy(ToolId.Claude), Healthy()), Now));

    [Fact]
    public void Blocked_tool_switches_to_a_healthy_one()
    {
        var hint = BestTool.Recommend(States(State(ToolId.Claude, Meter(100)), Healthy()), Now);

        Assert.Equal(new ToolRecommendation(RecommendationKind.Switch, ToolId.Claude, ToolId.Codex, FromBlocked: true), hint);
    }

    [Fact]
    public void Just_below_100_is_not_blocked()
    {
        var assessment = BestTool.Assess(State(ToolId.Claude, Meter(99.9)), Now);

        Assert.False(assessment.Blocked);
    }

    [Fact]
    public void At_100_is_blocked_and_endangered_with_no_air()
    {
        var assessment = BestTool.Assess(State(ToolId.Claude, Meter(100)), Now);

        Assert.True(assessment.Blocked);
        Assert.True(assessment.Endangered);
        Assert.Equal(TimeSpan.Zero, assessment.Air);
    }

    [Fact]
    public void Blocked_tool_does_not_switch_to_an_unhealthy_one()
    {
        // Over pace and 60 min to the limit: neither under pace nor 90 min away.
        var other = State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(60))));

        Assert.Null(BestTool.Recommend(States(State(ToolId.Claude, Meter(100)), other), Now));
    }

    [Fact]
    public void Limit_just_under_30_min_before_reset_is_endangered() =>
        Assert.True(BestTool.Assess(State(ToolId.Claude, Meter(UsedForEta(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1)))), Now).Endangered);

    [Fact]
    public void Limit_in_exactly_30_min_is_not_endangered() =>
        Assert.False(BestTool.Assess(State(ToolId.Claude, Meter(UsedForEta(TimeSpan.FromMinutes(30)))), Now).Endangered);

    [Fact]
    public void Limit_after_the_reset_is_not_endangered()
    {
        // 20 min to the limit, but the window resets in 10 min.
        var used = UsedForEta(TimeSpan.FromMinutes(20));
        var meter = Meter(used, TimeSpan.FromMinutes(10), Elapsed + TimeSpan.FromMinutes(10));

        Assert.False(BestTool.Assess(State(ToolId.Claude, meter), Now).Endangered);
    }

    [Fact]
    public void Endangered_tool_switches_to_one_with_30_more_minutes()
    {
        // 20 min against 50 min, exactly 30 more.
        var other = State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(50))));

        var hint = BestTool.Recommend(States(Tight(), other), Now);

        Assert.Equal(new ToolRecommendation(RecommendationKind.Switch, ToolId.Claude, ToolId.Codex, FromBlocked: false), hint);
    }

    [Fact]
    public void Endangered_tool_stays_with_just_under_30_more_minutes()
    {
        var other = State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(1))));

        Assert.Null(BestTool.Recommend(States(Tight(), other), Now));
    }

    [Fact]
    public void Healthy_needs_90_minutes_to_the_limit_when_over_pace()
    {
        var at90 = BestTool.Assess(State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(90)))), Now);
        var below90 = BestTool.Assess(State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(90) - TimeSpan.FromSeconds(1)))), Now);

        Assert.True(at90.Healthy);
        Assert.False(below90.Healthy);
    }

    [Fact]
    public void Under_pace_is_healthy() =>
        Assert.True(BestTool.Assess(Healthy(), Now).Healthy);

    [Fact]
    public void Both_endangered_says_both_tight()
    {
        var hint = BestTool.Recommend(States(Tight(), Tight(ToolId.Codex)), Now);

        Assert.Equal(new ToolRecommendation(RecommendationKind.AllTight, null, null, FromBlocked: false), hint);
    }

    [Fact]
    public void Data_exactly_30_min_old_counts()
    {
        var hint = BestTool.Recommend(States(Tight(), State(ToolId.Codex, Meter(20), TimeSpan.FromMinutes(30))), Now);

        Assert.Equal(ToolId.Codex, hint?.To);
    }

    [Fact]
    public void Data_older_than_30_min_is_unavailable()
    {
        var old = State(ToolId.Codex, Meter(20), TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));

        Assert.False(BestTool.Assess(old, Now).Available);
        Assert.Null(BestTool.Recommend(States(Tight(), old), Now));
    }

    [Fact]
    public void Old_endangered_tool_gives_no_hint()
    {
        var old = State(ToolId.Claude, Meter(100), TimeSpan.FromMinutes(31));

        Assert.Null(BestTool.Recommend(States(old, Healthy()), Now));
    }

    [Fact]
    public void Unconfigured_tool_is_unavailable() =>
        Assert.Null(BestTool.Recommend(States(Tight(), State(ToolId.Codex, Meter(20), configured: false)), Now));

    [Fact]
    public void Tool_needing_a_sign_in_is_unavailable() =>
        Assert.Null(BestTool.Recommend(
            States(Tight(), State(ToolId.Codex, Meter(20), outcome: RefreshOutcomeKind.NeedsCredential)),
            Now));

    [Fact]
    public void Tool_without_snapshot_is_unavailable() =>
        Assert.Null(BestTool.Recommend(States(Tight(), State(ToolId.Codex, null)), Now));

    [Fact]
    public void A_single_tool_gives_no_hint() =>
        Assert.Null(BestTool.Recommend(States(State(ToolId.Claude, Meter(100))), Now));

    [Fact]
    public void Below_the_forecast_floor_gives_no_hint()
    {
        // 4 % used 61 s into the window: limit in about 24 min, but there is no forecast.
        var early = State(ToolId.Claude, Meter(4, Window - TimeSpan.FromSeconds(61)));
        var assessment = BestTool.Assess(early, Now);

        Assert.True(assessment.Endangered);
        Assert.True(assessment.LowConfidence);
        Assert.Null(BestTool.Recommend(States(early, Healthy()), Now));
    }

    [Fact]
    public void Without_eta_the_air_is_the_time_to_reset()
    {
        var meter = new ProviderMeter("premium", "Premium", MeterKind.Percent) { Used = 40, ResetAt = Now.AddDays(3) };

        Assert.Equal(TimeSpan.FromDays(3), BestTool.Assess(State(ToolId.Copilot, meter), Now).Air);
    }

    [Fact]
    public void Without_reset_the_air_is_unlimited()
    {
        var meter = new ProviderMeter("premium", "Premium", MeterKind.Percent) { Used = 40 };
        var assessment = BestTool.Assess(State(ToolId.Copilot, meter), Now);

        Assert.Null(assessment.Air);
        Assert.True(assessment.Healthy);
    }

    [Fact]
    public void Tool_without_a_percent_value_is_unavailable()
    {
        var meter = new ProviderMeter("premium", "Premium", MeterKind.Text) { Text = "Unlimited" };

        Assert.False(BestTool.Assess(State(ToolId.Copilot, meter), Now).Available);
    }

    [Fact]
    public void With_three_tools_the_one_with_most_air_wins()
    {
        var codex = State(ToolId.Codex, Meter(UsedForEta(TimeSpan.FromMinutes(120))));
        var copilot = new ProviderMeter("premium", "Premium", MeterKind.Percent) { Used = 40, ResetAt = Now.AddDays(3) };

        var hint = BestTool.Recommend(States(Tight(), codex, State(ToolId.Copilot, copilot)), Now);

        Assert.Equal(ToolId.Copilot, hint?.To);
    }

    [Fact]
    public void Equal_air_falls_back_to_tool_order()
    {
        var hint = BestTool.Recommend(
            States(State(ToolId.Claude, Meter(100)), Healthy(ToolId.Copilot), Healthy(ToolId.Codex)),
            Now);

        Assert.Equal(ToolId.Codex, hint?.To);
    }

    [Fact]
    public void Three_tools_all_endangered_say_all_tight()
    {
        var hint = BestTool.Recommend(States(Tight(), Tight(ToolId.Codex), State(ToolId.Copilot, Meter(100))), Now);

        Assert.Equal(RecommendationKind.AllTight, hint?.Kind);
    }

    [Fact]
    public void The_tightest_tool_is_named_as_source()
    {
        var hint = BestTool.Recommend(
            States(Tight(), State(ToolId.Codex, Meter(100)), Healthy(ToolId.Copilot)),
            Now);

        Assert.Equal(new ToolRecommendation(RecommendationKind.Switch, ToolId.Codex, ToolId.Copilot, FromBlocked: true), hint);
    }

    [Fact]
    public void Tray_meter_is_judged_not_the_fullest()
    {
        var five = Meter(20);
        var week = new ProviderMeter("seven_day", "Woche", MeterKind.Percent) { Used = 100, ResetAt = Now.AddDays(2) };
        var snapshot = new ProviderUsageSnapshot("pro", [five, week], Now, five.Id);
        var state = new ProviderState(ToolId.Claude, snapshot, RefreshOutcomeKind.Changed, null, Now, null, true);

        Assert.False(BestTool.Assess(state, Now).Blocked);
    }
}
