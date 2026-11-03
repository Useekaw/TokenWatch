using TokenWatch.Core.Display;

namespace TokenWatch.Core.Tests;

public class UsageFormatterTests
{
    private static readonly UsageFormatter De = new(Language.German);
    private static readonly UsageFormatter En = new(Language.English);
    private static readonly TimeZoneInfo PlusTwo =
        TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test");

    [Fact]
    public void Percent_rounds_half_away_from_zero()
    {
        Assert.Equal("42 %", De.Percent(42.4));
        Assert.Equal("43 %", De.Percent(42.5));
        Assert.Equal("42%", En.Percent(42.4));
        Assert.Equal("43%", En.Percent(42.5));
    }

    [Fact]
    public void Count_groups_thousands()
    {
        Assert.Equal("1.234.567", De.Count(1234567));
        Assert.Equal("1,234,567", En.Count(1234567));
    }

    [Fact]
    public void Money_uses_two_decimals_and_symbol()
    {
        Assert.Equal("1.234,50 $", De.Money(1234.5m, "USD"));
        Assert.Equal("$1,234.50", En.Money(1234.5m, "USD"));
        Assert.Equal("12,00 €", De.Money(12m, "EUR"));
        Assert.Equal("€12.00", En.Money(12m, "EUR"));
    }

    [Fact]
    public void Money_defaults_to_usd()
    {
        Assert.Equal("1,00 $", De.Money(1m, null));
        Assert.Equal("$1.00", En.Money(1m, null));
    }

    [Fact]
    public void Money_keeps_unknown_currency_code()
    {
        Assert.Equal("12,00 GBP", De.Money(12m, "GBP"));
        Assert.Equal("GBP 12.00", En.Money(12m, "GBP"));
    }

    [Fact]
    public void Negative_money_keeps_sign_in_front()
    {
        Assert.Equal("-1,00 $", De.Money(-1m, "USD"));
        Assert.Equal("-$1.00", En.Money(-1m, "USD"));
    }

    [Fact]
    public void Estimated_cost_is_marked()
    {
        Assert.Equal("≈ 1,23 $", De.EstimatedCost(1.234m));
        Assert.Equal("≈ $1.23", En.EstimatedCost(1.234m));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(59)]
    public void Duration_under_a_minute(int seconds)
    {
        Assert.Equal("unter 1 Min.", De.Duration(TimeSpan.FromSeconds(seconds)));
        Assert.Equal("under 1m", En.Duration(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Duration_in_minutes()
    {
        Assert.Equal("1 Min.", De.Duration(TimeSpan.FromSeconds(60)));
        Assert.Equal("59m", En.Duration(TimeSpan.FromMinutes(59)));
    }

    [Fact]
    public void Duration_in_hours_and_minutes()
    {
        Assert.Equal("1 Std. 5 Min.", De.Duration(TimeSpan.FromMinutes(65)));
        Assert.Equal("1h 5m", En.Duration(TimeSpan.FromMinutes(65)));
    }

    [Fact]
    public void Duration_drops_empty_minutes()
    {
        Assert.Equal("2 Std.", De.Duration(TimeSpan.FromHours(2)));
        Assert.Equal("2h", En.Duration(TimeSpan.FromHours(2)));
    }

    [Fact]
    public void Duration_in_days_drops_minutes()
    {
        var duration = new TimeSpan(1, 4, 30, 0);

        Assert.Equal("1 T. 4 Std.", De.Duration(duration));
        Assert.Equal("1d 4h", En.Duration(duration));
    }

    [Fact]
    public void Age_under_a_minute_is_just_now()
    {
        Assert.Equal("gerade eben", De.Age(TimeSpan.FromSeconds(59)));
        Assert.Equal("just now", En.Age(TimeSpan.FromSeconds(59)));
    }

    [Fact]
    public void Age_from_one_minute()
    {
        Assert.Equal("vor 5 Min.", De.Age(TimeSpan.FromMinutes(5)));
        Assert.Equal("5m ago", En.Age(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Clock_uses_given_time_zone()
    {
        var time = new DateTimeOffset(2026, 11, 2, 12, 5, 0, TimeSpan.Zero);

        Assert.Equal("14:05", De.Clock(time, PlusTwo));
        Assert.Equal("2:05 PM", En.Clock(time, PlusTwo));
    }

    [Fact]
    public void English_clock_shows_twelve_after_midnight()
    {
        var time = new DateTimeOffset(2026, 11, 2, 22, 5, 0, TimeSpan.Zero);

        Assert.Equal("00:05", De.Clock(time, PlusTwo));
        Assert.Equal("12:05 AM", En.Clock(time, PlusTwo));
    }

    [Theory]
    [InlineData(0, "0", "0")]
    [InlineData(999, "999", "999")]
    [InlineData(1_000, "1.0k", "1,0k")]
    [InlineData(9_949, "9.9k", "9,9k")]
    [InlineData(9_950, "10k", "10k")]
    [InlineData(123_456, "123k", "123k")]
    [InlineData(999_499, "999k", "999k")]
    [InlineData(999_500, "1.0M", "1,0M")]
    [InlineData(12_345_678, "12M", "12M")]
    [InlineData(2_500_000_000, "2.5B", "2,5B")]
    public void Compact_count_uses_one_decimal_below_10(long value, string english, string german)
    {
        Assert.Equal(english, En.CompactCount(value));
        Assert.Equal(german, De.CompactCount(value));
    }
}
