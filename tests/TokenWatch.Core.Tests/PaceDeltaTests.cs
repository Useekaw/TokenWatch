using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class PaceDeltaTests
{
    private static UsagePace Pace(double used, double elapsed) =>
        new(used, elapsed, null, null, null, null, OnTrack: true, null);

    [Fact]
    public void No_pace_has_no_delta() =>
        Assert.Equal(PaceDirection.None, PaceDelta.From(null).Direction);

    [Theory]
    [InlineData(50.99)]
    [InlineData(49.01)]
    [InlineData(50)]
    public void Less_than_one_point_has_no_arrow(double used)
    {
        var delta = PaceDelta.From(Pace(used, 50));

        Assert.Equal(PaceDirection.None, delta.Direction);
        Assert.Null(delta.Arrow);
    }

    [Fact]
    public void One_point_over_pace_points_up()
    {
        var delta = PaceDelta.From(Pace(51, 50));

        Assert.Equal(PaceDirection.Over, delta.Direction);
        Assert.Equal(1, delta.Points, 9);
        Assert.Equal("▲", delta.Arrow);
    }

    [Fact]
    public void One_point_survives_rounding_of_elapsed_time()
    {
        var now = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        var pace = PaceCalculator.Calculate(8, now.AddMinutes(93), TimeSpan.FromMinutes(100), now);

        Assert.Equal(PaceDirection.Over, PaceDelta.From(pace).Direction);
    }

    [Fact]
    public void One_point_under_pace_points_down()
    {
        var delta = PaceDelta.From(Pace(49, 50));

        Assert.Equal(PaceDirection.Under, delta.Direction);
        Assert.Equal(1, delta.Points, 9);
        Assert.Equal("▼", delta.Arrow);
    }
}
