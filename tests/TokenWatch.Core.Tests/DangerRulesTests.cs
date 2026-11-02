using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class DangerRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Now.AddHours(2);

    private static UsagePace OverPace(TimeSpan? eta, double used = 60, double elapsed = 50, double? projected = 120) =>
        new(used, elapsed, projected, null, null, null, OnTrack: false, eta);

    [Fact]
    public void Missing_credential_is_idle_even_at_limit() =>
        Assert.Equal(DangerLevel.Idle, DangerRules.Evaluate(120, OverPace(TimeSpan.FromMinutes(1)), Reset, Now, isConfigured: false));

    [Fact]
    public void Missing_value_is_idle() =>
        Assert.Equal(DangerLevel.Idle, DangerRules.Evaluate(null, null, Reset, Now));

    [Fact]
    public void Zero_used_is_idle() =>
        Assert.Equal(DangerLevel.Idle, DangerRules.Evaluate(0, null, Reset, Now));

    [Fact]
    public void Negative_used_is_idle() =>
        Assert.Equal(DangerLevel.Idle, DangerRules.Evaluate(-1, null, Reset, Now));

    [Fact]
    public void Smallest_positive_used_is_not_idle() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(0.01, null, Reset, Now));

    [Fact]
    public void At_100_is_alert() =>
        Assert.Equal(DangerLevel.Alert, DangerRules.Evaluate(100, null, null, Now));

    [Fact]
    public void Over_100_is_alert() =>
        Assert.Equal(DangerLevel.Alert, DangerRules.Evaluate(130, null, null, Now));

    [Fact]
    public void Just_below_100_without_pace_is_normal() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(99.9, null, Reset, Now));

    [Fact]
    public void At_100_is_alert_below_forecast_limit()
    {
        var pace = OverPace(null, used: 100, elapsed: 1, projected: null);

        Assert.Equal(DangerLevel.Alert, DangerRules.Evaluate(100, pace, Reset, Now));
    }

    [Fact]
    public void Below_forecast_limit_is_normal_despite_short_eta()
    {
        var pace = OverPace(TimeSpan.FromMinutes(5), used: 4, elapsed: 1, projected: null);

        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(4, pace, Reset, Now));
    }

    [Fact]
    public void Under_pace_is_normal()
    {
        var pace = OverPace(TimeSpan.FromMinutes(5), used: 40, elapsed: 50, projected: 80);

        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(40, pace, Reset, Now));
    }

    [Fact]
    public void Exactly_on_pace_is_normal()
    {
        var pace = OverPace(TimeSpan.FromMinutes(5), used: 50, elapsed: 50, projected: 100);

        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(50, pace, Reset, Now));
    }

    [Fact]
    public void Just_over_pace_with_short_eta_is_alert()
    {
        var pace = OverPace(TimeSpan.FromMinutes(5), used: 50.01, elapsed: 50, projected: 100.02);

        Assert.Equal(DangerLevel.Alert, DangerRules.Evaluate(50.01, pace, Reset, Now));
    }

    [Fact]
    public void No_eta_is_normal() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(60, OverPace(null), Reset, Now));

    [Fact]
    public void No_reset_is_normal() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(60, OverPace(TimeSpan.FromMinutes(5)), null, Now));

    [Fact]
    public void Eta_exactly_at_reset_is_normal() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(60, OverPace(TimeSpan.FromHours(2)), Reset, Now));

    [Fact]
    public void Eta_after_reset_is_normal() =>
        Assert.Equal(DangerLevel.Normal, DangerRules.Evaluate(60, OverPace(TimeSpan.FromHours(3)), Reset, Now));

    [Fact]
    public void Eta_just_before_reset_is_caution() =>
        Assert.Equal(DangerLevel.Caution, DangerRules.Evaluate(60, OverPace(TimeSpan.FromHours(2) - TimeSpan.FromSeconds(1)), Reset, Now));

    [Fact]
    public void Eta_exactly_30_minutes_is_caution() =>
        Assert.Equal(DangerLevel.Caution, DangerRules.Evaluate(60, OverPace(TimeSpan.FromMinutes(30)), Reset, Now));

    [Fact]
    public void Eta_just_under_30_minutes_is_alert() =>
        Assert.Equal(DangerLevel.Alert, DangerRules.Evaluate(60, OverPace(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1)), Reset, Now));
}
