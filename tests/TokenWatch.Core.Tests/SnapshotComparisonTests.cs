using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class SnapshotComparisonTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private static ProviderUsageSnapshot Snapshot(double used = 40, string? plan = "Plan", DateTimeOffset? refreshedAt = null) =>
        new(plan, [new ProviderMeter("five", "5 h", MeterKind.Percent) { Used = used }], refreshedAt ?? Now, "five");

    [Fact]
    public void Refresh_time_does_not_matter() =>
        Assert.True(Snapshot().HasSameValues(Snapshot(refreshedAt: Now.AddMinutes(5))));

    [Fact]
    public void Separate_lists_with_equal_meters_match() =>
        Assert.True(Snapshot().HasSameValues(Snapshot()));

    [Fact]
    public void Meter_value_matters() =>
        Assert.False(Snapshot().HasSameValues(Snapshot(used: 41)));

    [Fact]
    public void Plan_matters() =>
        Assert.False(Snapshot().HasSameValues(Snapshot(plan: "Max")));

    [Fact]
    public void Meter_count_matters()
    {
        var other = Snapshot() with { Meters = [] };

        Assert.False(Snapshot().HasSameValues(other));
    }

    [Fact]
    public void Missing_snapshot_differs() =>
        Assert.False(Snapshot().HasSameValues(null));
}
