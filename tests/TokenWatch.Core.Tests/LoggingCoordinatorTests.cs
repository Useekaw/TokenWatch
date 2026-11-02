using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Scheduling;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class LoggingCoordinatorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);
    private readonly RecordingLogger _log = new();
    private readonly HttpClient _http = new();

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private async Task<IReadOnlyDictionary<ToolId, ProviderState>> RunOnce(
        Func<RefreshOutcome> outcome,
        ProviderUsageSnapshot? previous = null)
    {
        var context = new ProviderContext(_http, _paths, new FakeTimeProvider(Now)) { Log = _log };
        var coordinator = new UsageCoordinator([new OneShotProvider(outcome)], context, new SnapshotCache(_paths));
        using var stop = new CancellationTokenSource();
        var done = new TaskCompletionSource();
        coordinator.Updated += states =>
        {
            if (states[ToolId.Codex].LastOutcome is not null)
            {
                done.TrySetResult();
            }
        };

        var run = coordinator.RunAsync(stop.Token);
        await done.Task.WaitAsync(TestTimeout);
        await stop.CancelAsync();
        await run.WaitAsync(TestTimeout);
        return coordinator.States;
    }

    [Fact]
    public async Task Unchanged_with_a_date_keeps_the_real_read_time()
    {
        var readAt = Now.AddMinutes(-5);

        var states = await RunOnce(() => RefreshOutcome.Unchanged(readAt));

        Assert.Equal(readAt, states[ToolId.Codex].LastUpdated);
    }

    [Fact]
    public async Task Unchanged_without_a_date_counts_as_now()
    {
        var states = await RunOnce(() => RefreshOutcome.Unchanged());

        Assert.Equal(Now, states[ToolId.Codex].LastUpdated);
    }

    [Fact]
    public async Task Success_logs_information()
    {
        await RunOnce(() => RefreshOutcome.Unchanged());

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Information && entry.Text.Contains("Codex: refresh ended Unchanged"));
    }

    [Fact]
    public async Task Failure_logs_a_warning_without_its_text()
    {
        await RunOnce(() => RefreshOutcome.Failed("detail"));

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Warning && entry.Text.Contains("Failed"));
        Assert.DoesNotContain("detail", _log.AllText);
    }

    [Fact]
    public async Task Crash_logs_an_error_without_message_or_exception_object()
    {
        await RunOnce(() => throw new InvalidOperationException("secret detail"));

        var entry = Assert.Single(_log.Entries, item => item.Level == LogLevel.Error);
        Assert.Contains("InvalidOperationException", entry.Text);
        Assert.Null(entry.Exception);
        Assert.DoesNotContain("secret detail", _log.AllText);
    }

    [Fact]
    public async Task Broken_subscriber_logs_an_error()
    {
        var context = new ProviderContext(_http, _paths, new FakeTimeProvider(Now)) { Log = _log };
        var coordinator = new UsageCoordinator(
            [new OneShotProvider(() => RefreshOutcome.Unchanged())],
            context,
            new SnapshotCache(_paths));
        using var stop = new CancellationTokenSource();
        var done = new TaskCompletionSource();
        coordinator.Updated += _ => throw new InvalidOperationException("secret detail");
        coordinator.Updated += _ => done.TrySetResult();

        var run = coordinator.RunAsync(stop.Token);
        await done.Task.WaitAsync(TestTimeout);
        await stop.CancelAsync();
        await run.WaitAsync(TestTimeout);

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Error && entry.Text.Contains("InvalidOperationException"));
        Assert.DoesNotContain("secret detail", _log.AllText);
    }

    [Fact]
    public async Task End_of_the_loop_by_an_exception_is_fatal()
    {
        var clock = new BreakingClock();
        var context = new ProviderContext(_http, _paths, clock) { Log = _log };
        var coordinator = new UsageCoordinator(
            [new OneShotProvider(() => RefreshOutcome.Unchanged())],
            context,
            new SnapshotCache(_paths));
        clock.Broken = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RunAsync(CancellationToken.None).WaitAsync(TestTimeout));

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private sealed class BreakingClock : TimeProvider
    {
        public bool Broken { get; set; }

        public override DateTimeOffset GetUtcNow() => Broken ? throw new InvalidOperationException("clock") : Now;
    }

    private sealed class OneShotProvider(Func<RefreshOutcome> outcome) : IUsageProvider
    {
        public ToolId Id => ToolId.Codex;

        public bool IsConfigured(ProviderContext context) => true;

        public Task<RefreshOutcome> RefreshAsync(ProviderContext context, ProviderUsageSnapshot? previous, CancellationToken ct) =>
            Task.FromResult(outcome());
    }
}
