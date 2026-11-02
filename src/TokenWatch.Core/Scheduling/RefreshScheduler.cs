using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Scheduling;

[Flags]
public enum SchedulerPause
{
    None = 0,
    SessionLocked = 1,
    Standby = 2,
    PowerSaving = 4,
    Offline = 8,
}

public sealed record RefreshPlan(IReadOnlyList<ToolId> Due, TimeSpan Sleep);

public sealed class RefreshScheduler
{
    private const int MaxFailureDoublings = 6;
    private const int MaxRateLimitDoublings = 3;
    private static readonly TimeSpan MinSleep = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RiseLength = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan BackoffCeiling = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FailureStep = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RateLimitStep = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinRetryAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<ToolId, Entry> _entries;
    private SchedulerPause _pause;

    public RefreshScheduler(IEnumerable<ToolId> tools) =>
        _entries = tools.ToDictionary(tool => tool, _ => new Entry());

    public static TimeSpan ActiveInterval(ToolId tool) =>
        tool == ToolId.Claude ? TimeSpan.FromSeconds(120) : TimeSpan.FromSeconds(60);

    public void SetConfigured(ToolId tool, bool configured)
    {
        lock (_gate)
        {
            _entries[tool].Configured = configured;
        }
    }

    public void Restore(ToolId tool, DateTimeOffset? lastChangeAt, DateTimeOffset? retryAt, int rateLimitHits, DateTimeOffset now)
    {
        lock (_gate)
        {
            var entry = _entries[tool];
            entry.LastChangeAt = lastChangeAt;
            entry.RateLimitHits = rateLimitHits;

            if (retryAt > now)
            {
                var latest = now + MaxRetryAfter;
                entry.RetryAt = retryAt < latest ? retryAt : latest;
                entry.NextDue = entry.RetryAt.Value;
            }
        }
    }

    public int RateLimitHits(ToolId tool)
    {
        lock (_gate)
        {
            return _entries[tool].RateLimitHits;
        }
    }

    public RefreshPlan Plan(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_pause != SchedulerPause.None)
            {
                return new RefreshPlan([], MaxInterval);
            }

            var waiting = _entries.Where(pair => pair.Value.Configured && !pair.Value.Running).ToList();
            var due = waiting.Where(pair => pair.Value.NextDue <= now).Select(pair => pair.Key).ToList();
            return new RefreshPlan(due, Sleep(waiting.Select(pair => pair.Value), now));
        }
    }

    public void Begin(ToolId tool)
    {
        lock (_gate)
        {
            _entries[tool].Running = true;
        }
    }

    public DateTimeOffset Record(ToolId tool, RefreshOutcome outcome, DateTimeOffset now)
    {
        lock (_gate)
        {
            var entry = _entries[tool];
            entry.Running = false;
            entry.LastResultAt = now;
            entry.Failures = outcome.Kind == RefreshOutcomeKind.Failed ? entry.Failures + 1 : 0;
            entry.RateLimitHits = outcome.Kind == RefreshOutcomeKind.RateLimited ? entry.RateLimitHits + 1 : 0;

            if (outcome.Kind == RefreshOutcomeKind.Changed)
            {
                entry.LastChangeAt = now;
            }

            entry.NextDue = now + NextDelay(tool, entry, outcome, now);
            entry.RetryAt = outcome.Kind == RefreshOutcomeKind.RateLimited ? entry.NextDue : null;
            return entry.NextDue;
        }
    }

    public void PopoverOpened(DateTimeOffset now)
    {
        lock (_gate)
        {
            // A pause blocks Plan anyway, and its end pulls stale tools by itself.
            PullStale(now);
        }
    }

    public void SetPause(SchedulerPause pause, bool active, DateTimeOffset now)
    {
        lock (_gate)
        {
            var wasPaused = _pause != SchedulerPause.None;
            _pause = active ? _pause | pause : _pause & ~pause;

            if (wasPaused && _pause == SchedulerPause.None)
            {
                PullStale(now);
            }
        }
    }

    private void PullStale(DateTimeOffset now)
    {
        foreach (var (tool, entry) in _entries)
        {
            var stale = now - entry.LastResultAt > ActiveInterval(tool);
            var rateLimited = entry.RetryAt > now;

            if (entry.Configured && stale && !rateLimited && entry.NextDue > now)
            {
                entry.NextDue = now;
            }
        }
    }

    private static TimeSpan Sleep(IEnumerable<Entry> waiting, DateTimeOffset now)
    {
        var next = waiting.Select(entry => (TimeSpan?)(entry.NextDue - now)).Min();
        return next is { } delay ? Clamp(delay, MinSleep, MaxInterval) : MaxInterval;
    }

    private static TimeSpan NextDelay(ToolId tool, Entry entry, RefreshOutcome outcome, DateTimeOffset now)
    {
        var active = ActiveInterval(tool);

        return outcome.Kind switch
        {
            RefreshOutcomeKind.Unchanged => UnchangedDelay(entry, active, now),
            RefreshOutcomeKind.Failed => FailedDelay(entry, active),
            RefreshOutcomeKind.RateLimited => RateLimitDelay(entry, outcome.RetryAfter),
            _ => active,
        };
    }

    private static TimeSpan UnchangedDelay(Entry entry, TimeSpan active, DateTimeOffset now)
    {
        if (entry.LastChangeAt is not { } lastChange)
        {
            return MaxInterval;
        }

        var rise = (now - lastChange - QuietAfter) / RiseLength;
        return active + (MaxInterval - active) * Math.Clamp(rise, 0, 1);
    }

    private static TimeSpan FailedDelay(Entry entry, TimeSpan active)
    {
        var doublings = Math.Min(entry.Failures - 1, MaxFailureDoublings);
        var backoff = Min(FailureStep * (1 << doublings), BackoffCeiling);
        return backoff > active ? backoff : active;
    }

    private static TimeSpan RateLimitDelay(Entry entry, TimeSpan? retryAfter)
    {
        if (retryAfter is { } wait && (entry.RateLimitHits == 1 || wait >= MinRetryAfter))
        {
            return Clamp(wait, MinRetryAfter, MaxRetryAfter);
        }

        var doublings = Math.Min(entry.RateLimitHits - 1, MaxRateLimitDoublings);
        return Min(RateLimitStep * (1 << doublings), BackoffCeiling);
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

    private static TimeSpan Clamp(TimeSpan value, TimeSpan low, TimeSpan high) =>
        value < low ? low : value > high ? high : value;

    private sealed class Entry
    {
        public bool Configured { get; set; }

        public bool Running { get; set; }

        public DateTimeOffset NextDue { get; set; } = DateTimeOffset.MinValue;

        public DateTimeOffset? LastResultAt { get; set; }

        public DateTimeOffset? LastChangeAt { get; set; }

        public DateTimeOffset? RetryAt { get; set; }

        public int Failures { get; set; }

        public int RateLimitHits { get; set; }
    }
}
