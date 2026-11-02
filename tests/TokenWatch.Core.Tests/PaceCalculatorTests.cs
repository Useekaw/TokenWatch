using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class PaceCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);

    private static UsagePace Calculate(double used, double elapsedPercent)
    {
        var remaining = Window * (1 - elapsedPercent / 100);
        return PaceCalculator.Calculate(used, Now + remaining, Window, Now)!;
    }

    private static UsagePace CalculateAfter(double used, TimeSpan elapsed) =>
        PaceCalculator.Calculate(used, Now + Window - elapsed, Window, Now)!;

    [Fact]
    public void Returns_null_without_reset() =>
        Assert.Null(PaceCalculator.Calculate(50, null, Window, Now));

    [Fact]
    public void Returns_null_without_window() =>
        Assert.Null(PaceCalculator.Calculate(50, Now.AddHours(1), null, Now));

    [Fact]
    public void Returns_null_for_empty_window() =>
        Assert.Null(PaceCalculator.Calculate(50, Now.AddHours(1), TimeSpan.Zero, Now));

    [Fact]
    public void Returns_null_when_reset_is_now() =>
        Assert.Null(PaceCalculator.Calculate(50, Now, Window, Now));

    [Fact]
    public void Returns_null_when_reset_has_passed() =>
        Assert.Null(PaceCalculator.Calculate(50, Now.AddSeconds(-1), Window, Now));

    [Fact]
    public void Returns_null_when_remaining_exceeds_window() =>
        Assert.Null(PaceCalculator.Calculate(50, Now + Window + TimeSpan.FromSeconds(1), Window, Now));

    [Fact]
    public void Remaining_equal_to_window_is_valid_without_forecast()
    {
        var pace = PaceCalculator.Calculate(50, Now + Window, Window, Now);

        Assert.NotNull(pace);
        Assert.Equal(0, pace.ElapsedPercent);
        Assert.Null(pace.Projected);
        Assert.Null(pace.BurnRateEta);
        Assert.True(pace.OnTrack);
    }

    [Fact]
    public void Smallest_remaining_time_is_valid()
    {
        var pace = PaceCalculator.Calculate(50, Now.AddTicks(1), Window, Now);

        Assert.NotNull(pace);
    }

    [Fact]
    public void Calculates_projection_and_band()
    {
        var pace = Calculate(50, 25);

        Assert.Equal(25, pace.ElapsedPercent, 9);
        Assert.Equal(200, pace.Projected!.Value, 9);
        Assert.Equal(170, pace.Low!.Value, 9);
        Assert.Equal(230, pace.High!.Value, 9);
    }

    [Fact]
    public void Below_pace_is_positive_under_pace()
    {
        Assert.Equal(30, Calculate(20, 50).BelowPace, 9);
        Assert.Equal(-30, Calculate(50, 20).BelowPace, 9);
    }

    [Fact]
    public void No_forecast_just_below_five_percent_used() =>
        Assert.Null(Calculate(4.99, 50).Projected);

    [Fact]
    public void Forecast_at_five_percent_used() =>
        Assert.Equal(10, Calculate(5, 50).Projected!.Value, 9);

    [Fact]
    public void No_forecast_just_below_two_percent_elapsed()
    {
        var pace = Calculate(50, 1.99);

        Assert.Null(pace.Projected);
        Assert.Null(pace.Low);
        Assert.Null(pace.High);
        Assert.Null(pace.Headroom);
    }

    [Fact]
    public void Forecast_at_two_percent_elapsed()
    {
        var pace = Calculate(5, 2);

        Assert.Equal(250, pace.Projected!.Value, 9);
        Assert.Equal(201, pace.Low!.Value, 9);
        Assert.Equal(299, pace.High!.Value, 9);
    }

    [Fact]
    public void Lower_bound_stays_positive_at_smallest_forecast() =>
        Assert.True(Calculate(5, 99.99).Low > 0);

    [Fact]
    public void Headroom_for_projection_under_100() =>
        Assert.Equal(1.25, Calculate(40, 50).Headroom!.Value, 9);

    [Fact]
    public void Headroom_just_below_projection_of_100() =>
        Assert.NotNull(Calculate(49.99, 50).Headroom);

    [Fact]
    public void No_headroom_at_projection_of_100() =>
        Assert.Null(Calculate(50, 50).Headroom);

    [Fact]
    public void No_headroom_over_projection_of_100() =>
        Assert.Null(Calculate(60, 50).Headroom);

    [Fact]
    public void Burn_eta_uses_rate_since_window_start()
    {
        var pace = CalculateAfter(50, TimeSpan.FromMinutes(75));

        Assert.Equal(TimeSpan.FromMinutes(75), pace.BurnRateEta);
    }

    [Fact]
    public void No_burn_eta_at_exactly_60_seconds_elapsed() =>
        Assert.Null(CalculateAfter(10, TimeSpan.FromSeconds(60)).BurnRateEta);

    [Fact]
    public void Burn_eta_just_after_60_seconds_elapsed() =>
        Assert.Equal(549, CalculateAfter(10, TimeSpan.FromSeconds(61)).BurnRateEta!.Value.TotalSeconds, 6);

    [Fact]
    public void No_burn_eta_at_zero_used() =>
        Assert.Null(Calculate(0, 50).BurnRateEta);

    [Fact]
    public void No_burn_eta_at_100_used() =>
        Assert.Null(Calculate(100, 50).BurnRateEta);

    [Fact]
    public void Burn_eta_just_below_100_used() =>
        Assert.NotNull(Calculate(99.9, 50).BurnRateEta);

    [Fact]
    public void No_burn_eta_when_it_exceeds_time_span() =>
        Assert.Null(Calculate(1e-12, 50).BurnRateEta);

    [Fact]
    public void Burn_eta_exists_below_forecast_limit()
    {
        var pace = Calculate(1, 50);

        Assert.Null(pace.Projected);
        Assert.NotNull(pace.BurnRateEta);
    }

    [Fact]
    public void On_track_below_forecast_limit_even_when_over_pace() =>
        Assert.True(Calculate(4, 3).OnTrack);

    [Fact]
    public void On_track_under_pace() =>
        Assert.True(Calculate(20, 50).OnTrack);

    [Fact]
    public void On_track_exactly_on_pace() =>
        Assert.True(Calculate(50, 50).OnTrack);

    [Fact]
    public void Not_on_track_over_pace() =>
        Assert.False(Calculate(60, 50).OnTrack);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(5, 0)]
    [InlineData(120, 0.001)]
    [InlineData(0, 99.999)]
    public void Results_stay_finite(double used, double elapsedPercent)
    {
        var pace = Calculate(used, elapsedPercent);

        double?[] values =
        [
            pace.ElapsedPercent, pace.Projected, pace.Low, pace.High, pace.Headroom, pace.BelowPace,
        ];
        Assert.All(values, value => Assert.True(value is null || double.IsFinite(value.Value)));
    }
}
