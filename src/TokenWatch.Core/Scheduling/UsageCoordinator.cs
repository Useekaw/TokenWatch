using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Scheduling;

public sealed class UsageCoordinator
{
    public static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(60);

    private const string SaveKey = "save:snapshot-cache";

    private readonly IReadOnlyList<IUsageProvider> _providers;
    private readonly ProviderContext _context;
    private readonly SnapshotCache _cache;
    private readonly UiText _text;
    private readonly RefreshScheduler _scheduler;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly ConcurrentQueue<(ToolId Tool, RefreshOutcome Outcome)> _results = new();
    private readonly Dictionary<ToolId, Task> _calls = [];
    private readonly List<Task> _refreshes = [];
    private readonly Lock _wakeGate = new();
    private TaskCompletionSource _wake = NewWake();
    private IReadOnlyDictionary<ToolId, CachedProvider> _saved;
    private volatile ImmutableDictionary<ToolId, ProviderState> _states;
    private volatile ImmutableHashSet<ToolId> _disabled = [];

    public UsageCoordinator(
        IEnumerable<IUsageProvider> providers,
        ProviderContext context,
        SnapshotCache cache,
        Language language = Language.German)
    {
        _providers = providers.ToList();
        _context = context;
        _cache = cache;
        _text = UiText.For(language);
        _clock = context.Clock;
        _log = context.Log;
        _scheduler = new RefreshScheduler(_providers.Select(provider => provider.Id));

        var now = _clock.GetUtcNow();
        _saved = cache.Load(now);
        _states = _providers.ToImmutableDictionary(provider => provider.Id, provider => StartState(provider, now));
    }

    public event Action<IReadOnlyDictionary<ToolId, ProviderState>>? Updated;

    // Disabled tools are neither polled nor shown, their saved values stay for a later enable.
    public IReadOnlyDictionary<ToolId, ProviderState> States => _states.RemoveRange(_disabled);

    public void SetDisabled(IEnumerable<ToolId> tools)
    {
        var disabled = tools.ToImmutableHashSet();
        if (disabled.SetEquals(_disabled))
        {
            return;
        }

        _disabled = disabled;
        foreach (var state in _states.Values)
        {
            _scheduler.SetConfigured(state.Id, IsActive(state.Id, state.IsConfigured));
        }

        _log.LogInformation("Disabled tools: {Tools}", string.Join(", ", disabled.Order()));
        Wake();
    }

    public void Wake()
    {
        lock (_wakeGate)
        {
            _wake.TrySetResult();
        }
    }

    public void PopoverOpened()
    {
        _scheduler.PopoverOpened(_clock.GetUtcNow());
        Wake();
    }

    public void SetPause(SchedulerPause pause, bool active)
    {
        _scheduler.SetPause(pause, active, _clock.GetUtcNow());
        Wake();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _log.LogInformation("Coordinator started with {Count} providers", _providers.Count);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Rearm before looking at any work, so a wake from here on ends the sleep below.
                var wake = RearmWake();
                ApplyResults();
                CheckConfiguration();

                var now = _clock.GetUtcNow();
                StartDue(_scheduler.Plan(now).Due, ct);
                await SleepAsync(_scheduler.Plan(now).Sleep, wake, ct);
            }
        }
        catch (Exception exception)
        {
            _log.LogCritical("Coordinator loop ended: {Error}", LogSafety.Describe(exception));
            throw;
        }

        _log.LogInformation("Coordinator stopped");
        await Task.WhenAll(_refreshes);
        ApplyResults();
    }

    private static TaskCompletionSource NewWake() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ProviderState StartState(IUsageProvider provider, DateTimeOffset now)
    {
        var entry = _saved.GetValueOrDefault(provider.Id);
        var configured = IsConfigured(provider);

        _scheduler.SetConfigured(provider.Id, IsActive(provider.Id, configured));
        _scheduler.Restore(provider.Id, entry?.Snapshot?.RefreshedAt, entry?.RetryAt, entry?.RateLimitHits ?? 0, now);

        return new ProviderState(
            provider.Id,
            entry?.Snapshot,
            entry?.RetryAt is null ? null : RefreshOutcomeKind.RateLimited,
            null,
            null,
            entry?.RetryAt,
            configured);
    }

    private bool IsActive(ToolId tool, bool configured) => configured && !_disabled.Contains(tool);

    private TaskCompletionSource RearmWake()
    {
        lock (_wakeGate)
        {
            if (_wake.Task.IsCompleted)
            {
                _wake = NewWake();
            }

            return _wake;
        }
    }

    private bool IsConfigured(IUsageProvider provider)
    {
        var key = $"configured:{provider.Id}";

        try
        {
            var configured = provider.IsConfigured(_context);
            if (FailureMemory.End(_log, key))
            {
                _log.LogInformation("{Tool}: configuration check works again", provider.Id);
            }

            return configured;
        }
        catch (Exception exception)
        {
            // Asked on every loop, so a persistent failure is logged once until the check works again.
            if (FailureMemory.Begin(_log, key))
            {
                _log.LogError("{Tool}: configuration check failed: {Error}", provider.Id, LogSafety.Describe(exception));
            }

            return false;
        }
    }

    private void CheckConfiguration()
    {
        foreach (var provider in _providers)
        {
            var configured = IsConfigured(provider);
            var state = _states[provider.Id];

            if (configured != state.IsConfigured)
            {
                _scheduler.SetConfigured(provider.Id, IsActive(provider.Id, configured));
                _states = _states.SetItem(provider.Id, state with { IsConfigured = configured });
                Publish();
            }
        }
    }

    private void StartDue(IReadOnlyList<ToolId> due, CancellationToken ct)
    {
        _refreshes.RemoveAll(refresh => refresh.IsCompleted);

        foreach (var tool in due)
        {
            if (_calls.TryGetValue(tool, out var call) && !call.IsCompleted)
            {
                _log.LogWarning("{Tool}: previous refresh still running", tool);
                Apply(tool, RefreshOutcome.Failed(_text.RefreshTimedOut));
                continue;
            }

            _scheduler.Begin(tool);
            var provider = _providers.First(candidate => candidate.Id == tool);
            _refreshes.Add(RefreshAsync(provider, _states[tool].Snapshot, ct));
        }
    }

    private async Task RefreshAsync(IUsageProvider provider, ProviderUsageSnapshot? previous, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // Task.Run keeps a provider that blocks before its first await from stalling the loop.
        var call = Task.Run(() => provider.RefreshAsync(_context, previous, limit.Token), CancellationToken.None);
        _calls[provider.Id] = call;

        RefreshOutcome outcome;
        try
        {
            outcome = await call.WaitAsync(RefreshTimeout, _clock, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.LogDebug("{Tool}: refresh cancelled, the app is stopping", provider.Id);
            return;
        }
        catch (TimeoutException)
        {
            await limit.CancelAsync();
            _log.LogWarning("{Tool}: refresh timed out after {Seconds} s", provider.Id, RefreshTimeout.TotalSeconds);
            outcome = RefreshOutcome.Failed(_text.RefreshTimedOut);
        }
        catch (Exception exception)
        {
            // Only the type: a provider's message could carry a token.
            _log.LogError("{Tool}: refresh crashed: {Error}", provider.Id, LogSafety.Describe(exception));
            outcome = RefreshOutcome.Failed(_text.RefreshCrashed(exception.GetType().Name));
        }

        _results.Enqueue((provider.Id, outcome));
        Wake();
    }

    private void ApplyResults()
    {
        while (_results.TryDequeue(out var result))
        {
            Apply(result.Tool, result.Outcome);
        }
    }

    private void Apply(ToolId tool, RefreshOutcome outcome)
    {
        var now = _clock.GetUtcNow();
        var nextDue = _scheduler.Record(tool, outcome, now);
        _log.Log(LevelOf(outcome.Kind), "{Tool}: refresh ended {Outcome}, next at {NextDue:O}", tool, outcome.Kind, nextDue);
        var state = _states[tool];

        _states = _states.SetItem(tool, outcome.Kind switch
        {
            RefreshOutcomeKind.Changed => state with
            {
                Snapshot = outcome.Snapshot,
                LastOutcome = outcome.Kind,
                Message = null,
                LastUpdated = now,
                RetryAt = null,
            },
            RefreshOutcomeKind.Unchanged => state with
            {
                LastOutcome = outcome.Kind,
                Message = null,
                LastUpdated = outcome.AsOf ?? now,
                RetryAt = null,
            },
            RefreshOutcomeKind.RateLimited => state with
            {
                LastOutcome = outcome.Kind,
                Message = outcome.Message,
                RetryAt = nextDue,
            },
            _ => state with
            {
                LastOutcome = outcome.Kind,
                Message = outcome.Message,
                RetryAt = null,
            },
        });

        SaveCache();
        Publish();
    }

    private void SaveCache()
    {
        var entries = _states.Values
            .Select(state => (state.Id, Entry: new CachedProvider(state.Snapshot, state.RetryAt, _scheduler.RateLimitHits(state.Id))))
            .Where(item => item.Entry.Snapshot is not null || item.Entry.RateLimitHits > 0)
            .ToDictionary(item => item.Id, item => item.Entry);

        if (entries.Count == _saved.Count && entries.All(pair => _saved.GetValueOrDefault(pair.Key) == pair.Value))
        {
            return;
        }

        try
        {
            _cache.Save(entries);
            _saved = entries;
            if (FailureMemory.End(_log, SaveKey))
            {
                _log.LogInformation("Snapshot cache saved again");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next result tries again, the running app does not depend on the cache. Results come
            // every few minutes, so only the first failure of a series is logged.
            if (FailureMemory.Begin(_log, SaveKey))
            {
                _log.LogWarning("Snapshot cache not saved, will retry: {Error}", LogSafety.Describe(exception));
            }
        }
    }

    private void Publish()
    {
        if (Updated is not { } updated)
        {
            return;
        }

        foreach (var handler in updated.GetInvocationList().Cast<Action<IReadOnlyDictionary<ToolId, ProviderState>>>())
        {
            try
            {
                handler(States);
            }
            catch (Exception exception)
            {
                // A broken subscriber must not stop polling or the other subscribers.
                _log.LogError("Update subscriber failed: {Error}", LogSafety.Describe(exception));
            }
        }
    }

    private static LogLevel LevelOf(RefreshOutcomeKind kind) =>
        kind is RefreshOutcomeKind.Changed or RefreshOutcomeKind.Unchanged ? LogLevel.Information : LogLevel.Warning;

    private async Task SleepAsync(TimeSpan sleep, TaskCompletionSource wake, CancellationToken ct)
    {
        using var cancelDelay = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(sleep, _clock, cancelDelay.Token);

        await Task.WhenAny(delay, wake.Task);
        await cancelDelay.CancelAsync();
    }
}
