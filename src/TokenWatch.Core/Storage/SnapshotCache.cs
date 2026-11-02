using TokenWatch.Core.Models;

namespace TokenWatch.Core.Storage;

public sealed record CachedProvider(
    ProviderUsageSnapshot? Snapshot,
    DateTimeOffset? RetryAt = null,
    int RateLimitHits = 0);

public sealed class SnapshotCache(StoragePaths paths)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    public IReadOnlyDictionary<ToolId, CachedProvider> Load(DateTimeOffset now)
    {
        var stored = JsonFile.Read<Dictionary<ToolId, CachedProvider>>(paths.Snapshots) ?? [];
        var loaded = new Dictionary<ToolId, CachedProvider>();

        foreach (var (tool, entry) in stored)
        {
            var kept = new CachedProvider(
                Usable(entry.Snapshot, now),
                entry.RetryAt > now ? entry.RetryAt : null,
                entry.RateLimitHits);

            if (kept.Snapshot is not null || kept.RateLimitHits > 0)
            {
                loaded[tool] = kept;
            }
        }

        return loaded;
    }

    public void Save(IReadOnlyDictionary<ToolId, CachedProvider> entries) => JsonFile.Write(paths.Snapshots, entries);

    private static ProviderUsageSnapshot? Usable(ProviderUsageSnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot is null || snapshot.RefreshedAt > now || now - snapshot.RefreshedAt > MaxAge)
        {
            return null;
        }

        var meters = snapshot.Meters.Where(meter => !(meter.ResetAt <= now)).ToList();
        return meters.Count == 0 ? null : snapshot with { Meters = meters };
    }
}
