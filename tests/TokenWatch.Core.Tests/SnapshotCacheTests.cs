using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class SnapshotCacheTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private static ProviderMeter Meter(string id, DateTimeOffset? resetAt = null) =>
        new(id, id, MeterKind.Percent) { Used = 40, ResetAt = resetAt, WindowLength = TimeSpan.FromHours(5) };

    private static ProviderUsageSnapshot Snapshot(DateTimeOffset refreshedAt, params ProviderMeter[] meters) =>
        new("Plan", meters, refreshedAt, meters.FirstOrDefault()?.Id);

    private IReadOnlyDictionary<ToolId, CachedProvider> SaveAndLoad(ProviderUsageSnapshot snapshot, DateTimeOffset now)
    {
        var cache = new SnapshotCache(_paths);
        cache.Save(new Dictionary<ToolId, CachedProvider> { [ToolId.Claude] = new(snapshot) });
        return cache.Load(now);
    }

    [Fact]
    public void Missing_file_loads_empty() =>
        Assert.Empty(new SnapshotCache(_paths).Load(Now));

    [Fact]
    public void Values_round_trip()
    {
        var snapshot = Snapshot(Now.AddHours(-1), Meter("five", Now.AddHours(1)), Meter("week"));

        var loaded = SaveAndLoad(snapshot, Now)[ToolId.Claude].Snapshot!;

        Assert.True(snapshot.HasSameValues(loaded));
        Assert.Equal(snapshot.RefreshedAt, loaded.RefreshedAt);
    }

    [Fact]
    public void Exactly_12_hours_old_is_kept() =>
        Assert.True(SaveAndLoad(Snapshot(Now.AddHours(-12), Meter("week")), Now).ContainsKey(ToolId.Claude));

    [Fact]
    public void Older_than_12_hours_is_dropped() =>
        Assert.Empty(SaveAndLoad(Snapshot(Now.AddHours(-12).AddSeconds(-1), Meter("week")), Now));

    [Fact]
    public void Time_in_the_future_is_dropped() =>
        Assert.Empty(SaveAndLoad(Snapshot(Now.AddSeconds(1), Meter("week")), Now));

    [Fact]
    public void Expired_reset_drops_only_that_meter()
    {
        var snapshot = Snapshot(Now.AddHours(-2), Meter("five", Now.AddMinutes(-1)), Meter("week", Now.AddDays(3)));

        var loaded = SaveAndLoad(snapshot, Now)[ToolId.Claude].Snapshot!;

        Assert.Equal(["week"], loaded.Meters.Select(meter => meter.Id));
    }

    [Fact]
    public void Reset_at_this_moment_counts_as_expired()
    {
        var snapshot = Snapshot(Now.AddHours(-2), Meter("five", Now), Meter("week"));

        var loaded = SaveAndLoad(snapshot, Now)[ToolId.Claude].Snapshot!;

        Assert.Equal(["week"], loaded.Meters.Select(meter => meter.Id));
    }

    [Fact]
    public void Meter_without_reset_stays()
    {
        var snapshot = Snapshot(Now.AddHours(-2), Meter("text"));

        Assert.Single(SaveAndLoad(snapshot, Now)[ToolId.Claude].Snapshot!.Meters);
    }

    [Fact]
    public void No_meter_left_drops_the_snapshot() =>
        Assert.Empty(SaveAndLoad(Snapshot(Now.AddHours(-2), Meter("five", Now.AddMinutes(-1))), Now));

    [Fact]
    public void Tray_meter_id_survives_when_its_meter_expired()
    {
        var snapshot = Snapshot(Now.AddHours(-2), Meter("five", Now.AddMinutes(-1)), Meter("week", Now.AddDays(3)));

        var loaded = SaveAndLoad(snapshot, Now)[ToolId.Claude].Snapshot!;

        Assert.Equal("week", TokenWatch.Core.Display.UsageDisplay.SelectTrayMeter(loaded)!.Id);
    }

    [Fact]
    public void Retry_time_and_hits_round_trip()
    {
        var cache = new SnapshotCache(_paths);
        cache.Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(null, Now.AddMinutes(4), 2),
        });

        var loaded = cache.Load(Now)[ToolId.Claude];

        Assert.Null(loaded.Snapshot);
        Assert.Equal(Now.AddMinutes(4), loaded.RetryAt);
        Assert.Equal(2, loaded.RateLimitHits);
    }

    [Fact]
    public void Rate_limit_survives_a_dropped_snapshot()
    {
        var cache = new SnapshotCache(_paths);
        cache.Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(Snapshot(Now.AddDays(-1), Meter("week")), Now.AddMinutes(4), 1),
        });

        var loaded = cache.Load(Now)[ToolId.Claude];

        Assert.Null(loaded.Snapshot);
        Assert.Equal(1, loaded.RateLimitHits);
    }

    [Fact]
    public void Passed_retry_time_ends_the_rate_limit()
    {
        var cache = new SnapshotCache(_paths);
        cache.Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(Snapshot(Now.AddHours(-1), Meter("week")), Now.AddMinutes(-1), 2),
        });

        var loaded = cache.Load(Now)[ToolId.Claude];

        Assert.Null(loaded.RetryAt);
        Assert.Equal(0, loaded.RateLimitHits);
    }

    [Fact]
    public void Retry_time_is_capped_at_one_hour()
    {
        var cache = new SnapshotCache(_paths);
        cache.Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(null, Now.AddDays(3), 1),
        });

        Assert.Equal(Now.AddHours(1), cache.Load(Now)[ToolId.Claude].RetryAt);
    }

    [Theory]
    [InlineData("{ kaputt")]
    [InlineData("""{ "Claude": { "Snapshot": { "Plan": null, "Meters": null, "RefreshedAt": "2026-11-02T12:00:00+00:00", "TrayMeterId": null }, "RetryAt": null, "RateLimitHits": 0 } }""")]
    [InlineData("""{ "Gemini": { "Snapshot": null, "RetryAt": null, "RateLimitHits": 0 } }""")]
    public void Broken_file_loads_empty_and_is_kept_as_corrupt_copy(string content)
    {
        File.WriteAllText(_paths.Snapshots, content);

        Assert.Empty(new SnapshotCache(_paths).Load(Now));
        Assert.Equal(content, File.ReadAllText(_paths.Snapshots + ".corrupt"));
    }
}
