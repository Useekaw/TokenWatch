using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Scheduling;
using TokenWatch.Core.Storage;

using States = System.Collections.Generic.IReadOnlyDictionary<TokenWatch.Core.Models.ToolId, TokenWatch.Core.Models.ProviderState>;

namespace TokenWatch.Core.Tests;

public sealed class UsageCoordinatorTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClaudeInterval = TimeSpan.FromSeconds(120);

    private readonly DelayWatchingClock _clock = new(Start);
    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);
    private readonly HttpClient _http = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<States> _updates = Channel.CreateUnbounded<States>();
    private Task? _run;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_run is not null)
        {
            await _run.WaitAsync(TestTimeout);
        }

        _stop.Dispose();
        _http.Dispose();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private static ProviderUsageSnapshot Snapshot(DateTimeOffset at, double used = 40) =>
        new("Plan", [new ProviderMeter("five", "5 h", MeterKind.Percent) { Used = used }], at, "five");

    private UsageCoordinator Coordinator(params FakeProvider[] providers)
    {
        var context = new ProviderContext(_http, _paths, _clock);
        var coordinator = new UsageCoordinator(providers, context, new SnapshotCache(_paths));
        coordinator.Updated += states => _updates.Writer.TryWrite(states);
        return coordinator;
    }

    private UsageCoordinator Run(params FakeProvider[] providers)
    {
        var coordinator = Coordinator(providers);
        _run = coordinator.RunAsync(_stop.Token);
        return coordinator;
    }

    private async Task<States> NextUpdate() => await _updates.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout);

    private async Task AdvanceAfterSleep(TimeSpan sleep)
    {
        await _clock.WaitForDelay(sleep);
        _clock.Advance(sleep);
    }

    [Fact]
    public async Task Due_providers_run_in_parallel()
    {
        var claude = new FakeProvider(ToolId.Claude).Hold();
        var codex = new FakeProvider(ToolId.Codex).Hold();

        Run(claude, codex);

        await claude.Started.WaitAsync(TestTimeout);
        await codex.Started.WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task Provider_that_blocks_its_thread_does_not_stop_the_others()
    {
        using var release = new ManualResetEventSlim();
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => { release.Wait(); return Task.FromResult(RefreshOutcome.Unchanged()); } };
        var codex = new FakeProvider(ToolId.Codex);

        Run(claude, codex);

        var states = await NextUpdate();
        release.Set();
        Assert.Equal(RefreshOutcomeKind.Changed, states[ToolId.Codex].LastOutcome);
    }

    [Fact]
    public async Task Slow_provider_does_not_hold_back_the_update_of_another()
    {
        var claude = new FakeProvider(ToolId.Claude).Hold();
        var codex = new FakeProvider(ToolId.Codex);

        Run(claude, codex);

        var states = await NextUpdate();
        Assert.Equal(RefreshOutcomeKind.Changed, states[ToolId.Codex].LastOutcome);
        Assert.Null(states[ToolId.Claude].LastOutcome);
    }

    [Fact]
    public async Task Update_carries_the_state_of_all_tools_and_matches_States()
    {
        var coordinator = Run(new FakeProvider(ToolId.Claude), new FakeProvider(ToolId.Codex));

        await NextUpdate();
        var states = await NextUpdate();

        Assert.Equal(2, states.Count);
        Assert.Same(states[ToolId.Claude], coordinator.States[ToolId.Claude]);
    }

    [Fact]
    public async Task Update_comes_from_the_coordinator_loop_in_order()
    {
        var claude = new FakeProvider(ToolId.Claude);

        Run(claude);
        await NextUpdate();
        await AdvanceAfterSleep(ClaudeInterval);
        var second = await NextUpdate();

        Assert.Equal(Start + ClaudeInterval, second[ToolId.Claude].LastUpdated);
    }

    [Fact]
    public async Task Changed_stores_snapshot_and_time()
    {
        var snapshot = Snapshot(Start);

        Run(new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.Changed(snapshot)) });

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Same(snapshot, state.Snapshot);
        Assert.Equal(RefreshOutcomeKind.Changed, state.LastOutcome);
        Assert.Equal(Start, state.LastUpdated);
        Assert.Null(state.Message);
        Assert.Null(state.RetryAt);
    }

    [Fact]
    public async Task Unchanged_keeps_snapshot_and_moves_the_time()
    {
        var snapshot = Snapshot(Start);
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.Changed(snapshot)) };
        Run(claude);
        await NextUpdate();

        claude.Respond = _ => Task.FromResult(RefreshOutcome.Unchanged());
        await AdvanceAfterSleep(ClaudeInterval);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Same(snapshot, state.Snapshot);
        Assert.Equal(RefreshOutcomeKind.Unchanged, state.LastOutcome);
        Assert.Equal(Start + ClaudeInterval, state.LastUpdated);
    }

    [Fact]
    public async Task Failed_keeps_snapshot_and_time()
    {
        var claude = new FakeProvider(ToolId.Claude);
        Run(claude);
        var first = (await NextUpdate())[ToolId.Claude];

        claude.Respond = _ => Task.FromResult(RefreshOutcome.Failed("HTTP 500"));
        await AdvanceAfterSleep(ClaudeInterval);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Same(first.Snapshot, state.Snapshot);
        Assert.Equal(Start, state.LastUpdated);
        Assert.Equal("HTTP 500", state.Message);
    }

    [Fact]
    public async Task Rate_limit_sets_retry_time_and_keeps_update_time()
    {
        var claude = new FakeProvider(ToolId.Claude);
        Run(claude);
        await NextUpdate();

        claude.Respond = _ => Task.FromResult(RefreshOutcome.RateLimited(TimeSpan.FromMinutes(3)));
        await AdvanceAfterSleep(ClaudeInterval);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Equal(Start, state.LastUpdated);
        Assert.Equal(Start + ClaudeInterval + TimeSpan.FromMinutes(3), state.RetryAt);
    }

    [Fact]
    public async Task Previous_snapshot_reaches_the_provider()
    {
        var claude = new FakeProvider(ToolId.Claude);
        Run(claude);
        var first = (await NextUpdate())[ToolId.Claude];

        await AdvanceAfterSleep(ClaudeInterval);
        await NextUpdate();

        Assert.Null(claude.Previous[0]);
        Assert.Same(first.Snapshot, claude.Previous[1]);
    }

    [Fact]
    public async Task Provider_exception_becomes_failed_and_keeps_the_loop_running()
    {
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => throw new InvalidOperationException("Bearer geheim") };
        Run(claude);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Equal(RefreshOutcomeKind.Failed, state.LastOutcome);
        Assert.DoesNotContain("geheim", state.Message);

        claude.Respond = null;
        await AdvanceAfterSleep(ClaudeInterval);

        Assert.Equal(RefreshOutcomeKind.Changed, (await NextUpdate())[ToolId.Claude].LastOutcome);
    }

    [Fact]
    public async Task Hanging_provider_times_out_as_failed_and_loses_its_token()
    {
        var claude = new FakeProvider(ToolId.Claude).Hold();
        Run(claude);
        await claude.Started.WaitAsync(TestTimeout);

        await AdvanceAfterSleep(UsageCoordinator.RefreshTimeout);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Equal(RefreshOutcomeKind.Failed, state.LastOutcome);
        Assert.NotNull(state.Message);
        Assert.True(claude.LastToken.IsCancellationRequested);
    }

    [Fact]
    public async Task Provider_still_hanging_is_not_started_twice()
    {
        var claude = new FakeProvider(ToolId.Claude).Hold(ignoreToken: true);
        Run(claude);
        await claude.Started.WaitAsync(TestTimeout);

        await AdvanceAfterSleep(UsageCoordinator.RefreshTimeout);
        await NextUpdate();
        await AdvanceAfterSleep(ClaudeInterval);

        var state = (await NextUpdate())[ToolId.Claude];
        Assert.Equal(RefreshOutcomeKind.Failed, state.LastOutcome);
        Assert.Equal(1, claude.Calls);
    }

    [Fact]
    public async Task Shutdown_ends_the_loop_without_a_failed_result()
    {
        var claude = new FakeProvider(ToolId.Claude).Hold(ignoreToken: true);
        Run(claude);
        await claude.Started.WaitAsync(TestTimeout);

        await _stop.CancelAsync();
        await _run!.WaitAsync(TestTimeout);

        Assert.False(_updates.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Throwing_handler_keeps_the_loop_and_later_handlers_running()
    {
        var claude = new FakeProvider(ToolId.Claude);
        var coordinator = new UsageCoordinator([claude], new ProviderContext(_http, _paths, _clock), new SnapshotCache(_paths));
        coordinator.Updated += _ => throw new InvalidOperationException();
        coordinator.Updated += states => _updates.Writer.TryWrite(states);

        _run = coordinator.RunAsync(_stop.Token);
        await NextUpdate();
        await AdvanceAfterSleep(ClaudeInterval);
        await NextUpdate();

        Assert.Equal(2, claude.Calls);
    }

    [Fact]
    public async Task Cache_write_error_keeps_the_loop_running()
    {
        Directory.CreateDirectory(_paths.Snapshots);
        var claude = new FakeProvider(ToolId.Claude);

        Run(claude);
        await NextUpdate();
        await AdvanceAfterSleep(ClaudeInterval);
        await NextUpdate();

        Assert.Equal(2, claude.Calls);
    }

    [Fact]
    public async Task Wake_during_a_loop_pass_is_not_lost()
    {
        UsageCoordinator? coordinator = null;
        var checks = 0;
        var claude = new FakeProvider(ToolId.Claude);
        claude.Configured = () =>
        {
            // The first check inside the loop wakes it right before it would sleep.
            if (++checks == 2)
            {
                coordinator!.Wake();
                return false;
            }

            return checks > 2;
        };

        coordinator = Coordinator(claude);
        _run = coordinator.RunAsync(_stop.Token);

        await claude.Started.WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task Unconfigured_provider_is_not_called_and_shows_as_such()
    {
        var claude = new FakeProvider(ToolId.Claude) { Configured = () => false };

        var coordinator = Run(claude);
        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));

        Assert.Equal(0, claude.Calls);
        Assert.False(coordinator.States[ToolId.Claude].IsConfigured);
    }

    [Fact]
    public async Task Configuration_is_checked_again_after_the_longest_sleep()
    {
        var configured = false;
        var claude = new FakeProvider(ToolId.Claude) { Configured = () => configured };
        Run(claude);

        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));
        configured = true;
        _clock.Advance(TimeSpan.FromMinutes(15));

        await claude.Started.WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task Newly_configured_provider_raises_an_update()
    {
        var configured = false;
        var claude = new FakeProvider(ToolId.Claude) { Configured = () => configured };
        claude.Hold();
        var coordinator = Run(claude);

        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));
        configured = true;
        coordinator.Wake();

        Assert.True((await NextUpdate())[ToolId.Claude].IsConfigured);
    }

    [Fact]
    public async Task Throwing_configuration_check_counts_as_not_configured()
    {
        var claude = new FakeProvider(ToolId.Claude) { Configured = () => throw new IOException() };

        var coordinator = Run(claude);
        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));

        Assert.False(coordinator.States[ToolId.Claude].IsConfigured);
    }

    [Fact]
    public async Task Popover_refreshes_a_stale_tool_at_once()
    {
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.Unchanged()) };
        var coordinator = Run(claude);
        await NextUpdate();

        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));
        _clock.Advance(ClaudeInterval + TimeSpan.FromSeconds(1));
        coordinator.PopoverOpened();

        await NextUpdate();
        Assert.Equal(2, claude.Calls);
    }

    [Fact]
    public async Task Clearing_a_pause_wakes_the_loop_for_stale_tools()
    {
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.Unchanged()) };
        var coordinator = Run(claude);
        await NextUpdate();
        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));

        coordinator.SetPause(SchedulerPause.Standby, true);
        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));
        _clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(1, claude.Calls);

        coordinator.SetPause(SchedulerPause.Standby, false);

        await NextUpdate();
        Assert.Equal(2, claude.Calls);
    }

    [Fact]
    public async Task Paused_coordinator_does_not_call_due_providers()
    {
        var claude = new FakeProvider(ToolId.Claude);
        var coordinator = Coordinator(claude);
        coordinator.SetPause(SchedulerPause.Offline, true);

        _run = coordinator.RunAsync(_stop.Token);
        await _clock.WaitForDelay(TimeSpan.FromMinutes(15));

        Assert.Equal(0, claude.Calls);
    }

    [Fact]
    public async Task Changed_values_reach_the_cache()
    {
        Run(new FakeProvider(ToolId.Claude));
        await NextUpdate();

        var cached = new SnapshotCache(_paths).Load(Start)[ToolId.Claude];

        Assert.Equal(40, cached.Snapshot!.Meters[0].Used);
    }

    [Fact]
    public async Task Cached_values_are_the_start_state()
    {
        new SnapshotCache(_paths).Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(Snapshot(Start.AddHours(-1))),
        });

        var claude = new FakeProvider(ToolId.Claude).Hold();
        var coordinator = Coordinator(claude);

        var state = coordinator.States[ToolId.Claude];
        Assert.Equal(40, state.Snapshot!.Meters[0].Used);
        Assert.Null(state.LastUpdated);
        Assert.Null(state.LastOutcome);
        Assert.True(state.IsConfigured);

        _run = coordinator.RunAsync(_stop.Token);
        await claude.Started.WaitAsync(TestTimeout);
        Assert.Same(state.Snapshot, claude.Previous[0]);
    }

    [Fact]
    public async Task Cached_snapshot_time_continues_the_silence()
    {
        new SnapshotCache(_paths).Save(new Dictionary<ToolId, CachedProvider>
        {
            [ToolId.Claude] = new(Snapshot(Start.AddMinutes(-1))),
        });

        Run(new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.Unchanged()) });

        await NextUpdate();
        await _clock.WaitForDelay(ClaudeInterval);
    }

    [Fact]
    public async Task Rate_limit_survives_a_restart()
    {
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.RateLimited(TimeSpan.FromMinutes(4))) };
        Run(claude);
        await NextUpdate();
        await _stop.CancelAsync();
        await _run!.WaitAsync(TestTimeout);
        _run = null;

        var restarted = new FakeProvider(ToolId.Claude);
        var coordinator = Coordinator(restarted);
        var state = coordinator.States[ToolId.Claude];

        Assert.Equal(RefreshOutcomeKind.RateLimited, state.LastOutcome);
        Assert.Equal(Start.AddMinutes(4), state.RetryAt);

        using var stop = new CancellationTokenSource();
        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForDelay(TimeSpan.FromMinutes(4));
        Assert.Equal(0, restarted.Calls);

        _clock.Advance(TimeSpan.FromMinutes(4));
        await restarted.Started.WaitAsync(TestTimeout);

        await stop.CancelAsync();
        await run.WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task End_of_a_rate_limit_clears_it_from_the_cache()
    {
        var claude = new FakeProvider(ToolId.Claude) { Respond = _ => Task.FromResult(RefreshOutcome.RateLimited(TimeSpan.FromMinutes(2))) };
        Run(claude);
        await NextUpdate();

        claude.Respond = _ => Task.FromResult(RefreshOutcome.Unchanged());
        await AdvanceAfterSleep(TimeSpan.FromMinutes(2));
        await NextUpdate();

        var cached = new SnapshotCache(_paths).Load(_clock.GetUtcNow());
        Assert.False(cached.TryGetValue(ToolId.Claude, out var entry) && entry.RateLimitHits > 0);
    }

    [Fact]
    public async Task Disabled_tool_is_neither_polled_nor_shown()
    {
        var claude = new FakeProvider(ToolId.Claude);
        var copilot = new FakeProvider(ToolId.Copilot);
        var coordinator = Coordinator(claude, copilot);
        coordinator.SetDisabled([ToolId.Copilot]);
        _run = coordinator.RunAsync(_stop.Token);

        var states = await NextUpdate();

        Assert.Equal([ToolId.Claude], states.Keys);
        Assert.Equal([ToolId.Claude], coordinator.States.Keys);
        Assert.Equal(0, copilot.Calls);
    }

    [Fact]
    public async Task Disabled_tool_is_missing_from_every_view()
    {
        var coordinator = Coordinator(new FakeProvider(ToolId.Claude), new FakeProvider(ToolId.Codex), new FakeProvider(ToolId.Copilot));
        coordinator.SetDisabled([ToolId.Codex]);
        _run = coordinator.RunAsync(_stop.Token);
        await NextUpdate();
        var states = await NextUpdate();
        var options = new DisplayOptions(Language.German, TimeZoneInfo.Utc);
        var now = _clock.GetUtcNow();

        Assert.Equal([ToolId.Claude, ToolId.Copilot], TrayDisplay.VisibleTools(states));
        Assert.Equal(
            [ToolId.Claude, ToolId.Copilot],
            ReadoutDisplay.Describe(states, new ReadoutOptions(), options, now).Segments.Select(segment => segment.Tool));
        Assert.Equal([ToolId.Claude, ToolId.Copilot], OverviewContent.Describe(states, options, now).Cards.Select(card => card.Tool));
        Assert.Null(BestTool.Recommend(states, now));
    }

    [Fact]
    public async Task Enabling_a_tool_again_polls_it_without_a_restart()
    {
        var claude = new FakeProvider(ToolId.Claude);
        var copilot = new FakeProvider(ToolId.Copilot);
        var coordinator = Coordinator(claude, copilot);
        coordinator.SetDisabled([ToolId.Copilot]);
        _run = coordinator.RunAsync(_stop.Token);
        await NextUpdate();

        coordinator.SetDisabled([]);

        await copilot.Started.WaitAsync(TestTimeout);
        var states = await NextUpdate();
        Assert.Equal(RefreshOutcomeKind.Changed, states[ToolId.Copilot].LastOutcome);
    }

    [Fact]
    public async Task Disabling_a_tool_hides_it_at_once()
    {
        var coordinator = Run(new FakeProvider(ToolId.Claude), new FakeProvider(ToolId.Codex));
        await NextUpdate();
        await NextUpdate();

        coordinator.SetDisabled([ToolId.Codex]);

        Assert.Equal([ToolId.Claude], coordinator.States.Keys);
    }

    private sealed class FakeProvider(ToolId id) : IUsageProvider
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public ToolId Id { get; } = id;

        public Func<CancellationToken, Task<RefreshOutcome>>? Respond { get; set; }

        public Func<bool> Configured { get; set; } = () => true;

        public int Calls => Volatile.Read(ref _calls);

        public List<ProviderUsageSnapshot?> Previous { get; } = [];

        public CancellationToken LastToken { get; private set; }

        public Task Started => _started.Task;

        public FakeProvider Hold(bool ignoreToken = false)
        {
            Respond = async token =>
            {
                await Task.Delay(Timeout.Infinite, ignoreToken ? CancellationToken.None : token);
                return RefreshOutcome.Unchanged();
            };
            return this;
        }

        public bool IsConfigured(ProviderContext context) => Configured();

        public Task<RefreshOutcome> RefreshAsync(ProviderContext context, ProviderUsageSnapshot? previous, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            Previous.Add(previous);
            LastToken = ct;
            _started.TrySetResult();
            return Respond?.Invoke(ct)
                ?? Task.FromResult(RefreshOutcome.Changed(Snapshot(context.Clock.GetUtcNow())));
        }
    }

    // Lets a test wait until the loop really sits in its delay, otherwise Advance could run too early.
    private sealed class DelayWatchingClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly List<TimeSpan> _delays = [];
        private readonly Lock _gate = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_gate)
            {
                _delays.Add(dueTime);
            }

            return base.CreateTimer(callback, state, dueTime, period);
        }

        public async Task WaitForDelay(TimeSpan delay)
        {
            var deadline = DateTime.UtcNow + TestTimeout;
            while (!TryTake(delay))
            {
                Assert.True(DateTime.UtcNow < deadline, $"Kein Delay von {delay} entstanden");
                await Task.Delay(1);
            }
        }

        private bool TryTake(TimeSpan delay)
        {
            lock (_gate)
            {
                return _delays.Remove(delay);
            }
        }
    }
}
