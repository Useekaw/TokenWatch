using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Storage;

public sealed record CachedProvider(
    ProviderUsageSnapshot? Snapshot,
    DateTimeOffset? RetryAt = null,
    int RateLimitHits = 0);

public sealed class SnapshotCache(StoragePaths paths, ILogger? log = null)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromHours(1);

    private readonly ILogger _log = log ?? NullLogger.Instance;

    public IReadOnlyDictionary<ToolId, CachedProvider> Load(DateTimeOffset now)
    {
        var stored = JsonFile.Read<Dictionary<ToolId, CachedProvider>>(paths.Snapshots, _log) ?? [];
        var loaded = new Dictionary<ToolId, CachedProvider>();

        foreach (var (tool, entry) in stored)
        {
            // Hits only count in a row, a passed retry time ends the series.
            var limited = entry.RetryAt > now;
            var kept = new CachedProvider(
                Usable(entry.Snapshot, now),
                limited ? Earlier(entry.RetryAt!.Value, now + MaxRetryWait) : null,
                limited ? entry.RateLimitHits : 0);

            if (kept.Snapshot is not null || kept.RateLimitHits > 0)
            {
                loaded[tool] = kept;
            }
        }

        return loaded;
    }

    public void Save(IReadOnlyDictionary<ToolId, CachedProvider> entries) => JsonFile.Write(paths.Snapshots, entries, _log);

    private static DateTimeOffset Earlier(DateTimeOffset left, DateTimeOffset right) => left < right ? left : right;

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
