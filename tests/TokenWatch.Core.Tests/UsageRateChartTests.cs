using TokenWatch.Core.Charts;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public class UsageRateChartTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private static RatePoint Point(double secondsAgo, double deviation) => new(Now.AddSeconds(-secondsAgo), deviation);

    [Theory]
    [InlineData(0, 5)]
    [InlineData(4.9, 5)]
    [InlineData(5, 5)]
    [InlineData(5.01, 10)]
    [InlineData(10, 10)]
    [InlineData(10.5, 15)]
    [InlineData(-12, 15)]
    [InlineData(-15, 15)]
    [InlineData(-15.1, 20)]
    public void Axis_rounds_the_largest_magnitude_up_to_a_multiple_of_5(double extreme, double axis) =>
        Assert.Equal(axis, UsageRateChart.Axis([0.5, extreme, -0.5]));

    [Fact]
    public void Axis_is_5_without_values() => Assert.Equal(5, UsageRateChart.Axis([]));

    [Fact]
    public void One_point_is_not_enough() =>
        Assert.Null(UsageRateChart.Describe([Point(60, 1)], Now));

    [Theory]
    [InlineData(29.999, false)]
    [InlineData(30, true)]
    public void Two_points_need_30_seconds_between_them(double seconds, bool shown)
    {
        var chart = UsageRateChart.Describe([Point(seconds + 10, 1), Point(10, 2)], Now);

        Assert.Equal(shown, chart is not null);
    }

    [Fact]
    public void Points_older_than_5_hours_are_dropped()
    {
        var old = Point(TimeSpan.FromHours(5).TotalSeconds + 1, 40);
        var edge = Point(TimeSpan.FromHours(5).TotalSeconds, 3);
        var recent = Point(60, 2);

        var chart = UsageRateChart.Describe([old, edge, recent], Now);

        Assert.NotNull(chart);
        Assert.Equal([edge, recent], chart.Points);
        Assert.Equal(5, chart.Axis);
    }

    [Fact]
    public void Only_stale_points_give_no_chart()
    {
        var chart = UsageRateChart.Describe([Point(6 * 3600, 1), Point(6 * 3600 - 60, 2)], Now);

        Assert.Null(chart);
    }

    [Fact]
    public void Points_after_now_are_dropped()
    {
        var chart = UsageRateChart.Describe([Point(120, 1), Point(60, 2), Point(-60, 30)], Now);

        Assert.NotNull(chart);
        Assert.Equal(2, chart.Points.Count);
        Assert.Equal(5, chart.Axis);
    }

    [Fact]
    public void Span_runs_from_the_oldest_point_to_now()
    {
        var chart = UsageRateChart.Describe([Point(7800, 1), Point(600, 2)], Now);

        Assert.NotNull(chart);
        Assert.Equal(TimeSpan.FromSeconds(7800), chart.Span);
    }

    [Fact]
    public void Axis_labels_carry_a_sign()
    {
        Assert.Equal("+15", UsageRateChart.UpperLabel(15));
        Assert.Equal("−15", UsageRateChart.LowerLabel(15));
    }
}
