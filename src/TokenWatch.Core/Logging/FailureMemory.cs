using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace TokenWatch.Core.Logging;

// Remembers which failures are ongoing per logger, so a cause that persists across loops writes one
// line at its start and one when it ends, not one per pass. Keys name the site, e.g. "read:settings.json".
internal static class FailureMemory
{
    private static readonly ConditionalWeakTable<ILogger, HashSet<string>> Ongoing = new();

    // True only for the first failure since the last End.
    public static bool Begin(ILogger log, string key)
    {
        var keys = Ongoing.GetValue(log, _ => []);
        lock (keys)
        {
            return keys.Add(key);
        }
    }

    // True when the failure was ongoing, so the caller can log the recovery once.
    public static bool End(ILogger log, string key)
    {
        if (!Ongoing.TryGetValue(log, out var keys))
        {
            return false;
        }

        lock (keys)
        {
            return keys.Remove(key);
        }
    }
}
