using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class ProviderMeterTests
{
    private static ProviderMeter Meter(MeterKind kind, double? used, double? limit) =>
        new("m", "Meter", kind) { Used = used, Limit = limit };

    [Fact]
    public void Percent_uses_limit() =>
        Assert.Equal(25, Meter(MeterKind.Percent, 50, 200).UsedPercent);

    [Fact]
    public void Percent_without_limit_is_the_value_itself() =>
        Assert.Equal(42, Meter(MeterKind.Percent, 42, null).UsedPercent);

    [Fact]
    public void Percent_with_zero_limit_is_the_value_itself() =>
        Assert.Equal(42, Meter(MeterKind.Percent, 42, 0).UsedPercent);

    [Fact]
    public void Count_uses_limit() =>
        Assert.Equal(75, Meter(MeterKind.Count, 3, 4).UsedPercent);

    [Fact]
    public void Count_without_limit_has_no_percent() =>
        Assert.Null(Meter(MeterKind.Count, 3, null).UsedPercent);

    [Fact]
    public void Money_uses_limit() =>
        Assert.Equal(50, Meter(MeterKind.Money, 5, 10).UsedPercent);

    [Fact]
    public void Money_without_limit_has_no_percent() =>
        Assert.Null(Meter(MeterKind.Money, 5, null).UsedPercent);

    [Fact]
    public void Text_has_no_percent() =>
        Assert.Null(Meter(MeterKind.Text, 5, 10).UsedPercent);

    [Fact]
    public void Missing_value_has_no_percent() =>
        Assert.Null(Meter(MeterKind.Percent, null, 100).UsedPercent);
}
