using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class UsageDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);
    private static readonly DisplayOptions En = new(Language.English, TimeZoneInfo.Utc);

    private static ProviderMeter Percent(double used, double elapsedPercent) =>
        new("five_hour", "5h", MeterKind.Percent)
        {
            Used = used,
            ResetAt = Now + Window * (1 - elapsedPercent / 100),
            WindowLength = Window,
        };

    [Fact]
    public void Default_language_is_german() =>
        Assert.Equal(Language.German, new DisplayOptions(default, TimeZoneInfo.Utc).Language);

    [Fact]
    public void Percent_meter_shows_percent()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 42 };

        Assert.Equal("42 %", UsageDisplay.Describe(meter, De, Now).Value);
        Assert.Equal("42%", UsageDisplay.Describe(meter, En, Now).Value);
    }

    [Fact]
    public void Count_meter_shows_used_and_limit()
    {
        var meter = new ProviderMeter("c", "C", MeterKind.Count) { Used = 1200, Limit = 3000 };

        Assert.Equal("1.200 / 3.000", UsageDisplay.Describe(meter, De, Now).Value);
        Assert.Equal("1,200 / 3,000", UsageDisplay.Describe(meter, En, Now).Value);
    }

    [Fact]
    public void Count_meter_without_limit_shows_used()
    {
        var meter = new ProviderMeter("c", "C", MeterKind.Count) { Used = 1200 };

        Assert.Equal("1.200", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void Money_meter_shows_used_and_limit()
    {
        var meter = new ProviderMeter("m", "M", MeterKind.Money) { Used = 1.5, Limit = 5, Unit = "EUR" };

        Assert.Equal("1,50 € / 5,00 €", UsageDisplay.Describe(meter, De, Now).Value);
        Assert.Equal("€1.50 / €5.00", UsageDisplay.Describe(meter, En, Now).Value);
    }

    [Fact]
    public void Money_meter_defaults_to_usd()
    {
        var meter = new ProviderMeter("m", "M", MeterKind.Money) { Used = 1.5 };

        Assert.Equal("$1.50", UsageDisplay.Describe(meter, En, Now).Value);
    }

    [Fact]
    public void Text_meter_shows_text_without_percent_or_danger()
    {
        var meter = new ProviderMeter("t", "T", MeterKind.Text) { Text = "Frei" };

        var display = UsageDisplay.Describe(meter, De, Now);

        Assert.Equal("Frei", display.Value);
        Assert.Null(display.SecondaryText);
        Assert.Equal(DangerLevel.Idle, display.Danger);
    }

    [Theory]
    [InlineData(MeterKind.Percent)]
    [InlineData(MeterKind.Count)]
    [InlineData(MeterKind.Money)]
    [InlineData(MeterKind.Text)]
    public void Meter_without_value_shows_placeholder(MeterKind kind)
    {
        var meter = new ProviderMeter("x", "X", kind);

        Assert.Equal("—", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void Percent_meter_keeps_text_as_secondary()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 42, Text = "126 / 300" };

        Assert.Equal("126 / 300", UsageDisplay.Describe(meter, De, Now).SecondaryText);
    }

    [Fact]
    public void Describe_derives_pace_danger_and_delta()
    {
        var display = UsageDisplay.Describe(Percent(60, 50), De, Now);

        Assert.NotNull(display.Pace);
        Assert.Equal(DangerLevel.Caution, display.Danger);
        Assert.Equal(PaceDirection.Over, display.Delta.Direction);
        Assert.Equal(10, display.Delta.Points, 9);
    }

    [Fact]
    public void Missing_credential_keeps_meter_idle()
    {
        var display = UsageDisplay.Describe(Percent(100, 50), De, Now, isConfigured: false);

        Assert.Equal(DangerLevel.Idle, display.Danger);
    }

    [Fact]
    public void Meter_without_window_has_no_pace_or_forecast_line()
    {
        var meter = new ProviderMeter("premium", "Premium", MeterKind.Percent)
        {
            Used = 80,
            ResetAt = Now.AddDays(3),
        };

        var display = UsageDisplay.Describe(meter, De, Now);

        Assert.Null(display.Pace);
        Assert.Null(display.ForecastLine);
        Assert.Equal(DangerLevel.Normal, display.Danger);
    }

    [Fact]
    public void Reset_line_shows_remaining_time()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 10, ResetAt = Now.AddMinutes(125) };

        Assert.Equal("Reset in 2 Std. 5 Min.", UsageDisplay.Describe(meter, De, Now).ResetLine);
        Assert.Equal("Resets in 2h 5m", UsageDisplay.Describe(meter, En, Now).ResetLine);
    }

    [Fact]
    public void No_reset_line_without_reset() =>
        Assert.Null(UsageDisplay.Describe(new ProviderMeter("p", "P", MeterKind.Percent) { Used = 10 }, De, Now).ResetLine);

    [Fact]
    public void No_reset_line_when_reset_has_passed()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 10, ResetAt = Now };

        Assert.Null(UsageDisplay.Describe(meter, De, Now).ResetLine);
    }

    [Fact]
    public void Forecast_line_without_forecast_is_on_track_text()
    {
        Assert.Equal("Im Plan", UsageDisplay.Describe(Percent(4, 50), De, Now).ForecastLine);
        Assert.Equal("Within pace", UsageDisplay.Describe(Percent(4, 50), En, Now).ForecastLine);
    }

    [Fact]
    public void Forecast_line_under_limit_shows_headroom()
    {
        Assert.Equal("Prognose 80 % (72–88 %), Reserve 1,3×", UsageDisplay.Describe(Percent(40, 50), De, Now).ForecastLine);
        Assert.Equal("Forecast 80% (72–88%), headroom 1.3×", UsageDisplay.Describe(Percent(40, 50), En, Now).ForecastLine);
    }

    [Fact]
    public void Forecast_line_over_limit_shows_eta()
    {
        Assert.Equal("Prognose 200 % (170–230 %), Limit in 1 Std. 15 Min.", UsageDisplay.Describe(Percent(50, 25), De, Now).ForecastLine);
        Assert.Equal("Forecast 200% (170–230%), limit in 1h 15m", UsageDisplay.Describe(Percent(50, 25), En, Now).ForecastLine);
    }

    [Fact]
    public void At_limit_shows_remaining_time()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 100, ResetAt = Now.AddHours(2) };

        Assert.Equal("2 Std.", UsageDisplay.Describe(meter, De, Now).Value);
        Assert.Equal("2h", UsageDisplay.Describe(meter, En, Now).Value);
    }

    [Fact]
    public void Over_limit_shows_remaining_time()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 104, ResetAt = Now.AddHours(2) };

        Assert.Equal("2 Std.", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void Just_below_limit_shows_percent()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 99, ResetAt = Now.AddHours(2) };

        Assert.Equal("99 %", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void Continuing_past_limit_shows_percent()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent)
        {
            Used = 100,
            ResetAt = Now.AddHours(2),
            ContinuesPastLimit = true,
        };

        Assert.Equal("100 %", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void Disabled_setting_shows_percent_at_limit()
    {
        var meter = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 100, ResetAt = Now.AddHours(2) };

        Assert.Equal("100 %", UsageDisplay.Describe(meter, De with { ShowRemainingAtLimit = false }, Now).Value);
    }

    [Fact]
    public void Count_meter_at_limit_keeps_its_value()
    {
        var meter = new ProviderMeter("c", "C", MeterKind.Count) { Used = 300, Limit = 300, ResetAt = Now.AddHours(2) };

        Assert.Equal("300 / 300", UsageDisplay.Describe(meter, De, Now).Value);
    }

    [Fact]
    public void At_limit_without_future_reset_shows_percent()
    {
        var noReset = new ProviderMeter("p", "P", MeterKind.Percent) { Used = 100 };
        var passedReset = noReset with { ResetAt = Now };

        Assert.Equal("100 %", UsageDisplay.Describe(noReset, De, Now).Value);
        Assert.Equal("100 %", UsageDisplay.Describe(passedReset, De, Now).Value);
    }

    private static readonly ProviderMeter CountMeter = new("count", "Count", MeterKind.Count);
    private static readonly ProviderMeter FirstPercent = new("first", "First", MeterKind.Percent);
    private static readonly ProviderMeter SecondPercent = new("second", "Second", MeterKind.Percent);

    private static ProviderUsageSnapshot Snapshot(string? trayMeterId, params ProviderMeter[] meters) =>
        new("Plan", meters, Now, trayMeterId);

    [Fact]
    public void Tray_meter_prefers_override()
    {
        var snapshot = Snapshot("second", CountMeter, FirstPercent, SecondPercent);

        Assert.Same(CountMeter, UsageDisplay.SelectTrayMeter(snapshot, "count"));
    }

    [Fact]
    public void Tray_meter_ignores_unknown_override()
    {
        var snapshot = Snapshot("second", CountMeter, FirstPercent, SecondPercent);

        Assert.Same(SecondPercent, UsageDisplay.SelectTrayMeter(snapshot, "gone"));
    }

    [Fact]
    public void Tray_meter_uses_snapshot_choice()
    {
        var snapshot = Snapshot("second", FirstPercent, SecondPercent);

        Assert.Same(SecondPercent, UsageDisplay.SelectTrayMeter(snapshot));
    }

    [Fact]
    public void Tray_meter_falls_back_to_first_percent_meter()
    {
        var snapshot = Snapshot("gone", CountMeter, FirstPercent);

        Assert.Same(FirstPercent, UsageDisplay.SelectTrayMeter(snapshot));
    }

    [Fact]
    public void Tray_meter_falls_back_to_first_meter()
    {
        var snapshot = Snapshot(null, CountMeter);

        Assert.Same(CountMeter, UsageDisplay.SelectTrayMeter(snapshot));
    }

    [Fact]
    public void No_tray_meter_without_meters() =>
        Assert.Null(UsageDisplay.SelectTrayMeter(Snapshot(null)));

    [Fact]
    public void No_tray_meter_without_snapshot() =>
        Assert.Null(UsageDisplay.SelectTrayMeter(null));
}
