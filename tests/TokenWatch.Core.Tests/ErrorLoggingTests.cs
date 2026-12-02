using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Scheduling;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

// Every failure the code survives leaves a line, and a cause that persists leaves one line, not one per pass.
public sealed class ErrorLoggingTests : IDisposable
{
    private const string Token = "sk-ant-secret-token-4711";

    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly StoragePaths _paths;
    private readonly string _config;
    private readonly RecordingLogger _log = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly HttpClient _http = new();

    public ErrorLoggingTests()
    {
        _paths = new StoragePaths(Path.Combine(_root, "data"));
        _config = Path.Combine(_root, "config");
        Directory.CreateDirectory(_paths.Root);
        Directory.CreateDirectory(_config);
    }

    public void Dispose()
    {
        _http.Dispose();

        // Files made unreadable by a test must be removable.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    private ProviderContext Context() =>
        new(_http, _paths, _clock, _config) { Log = _log };

    private int Warnings(string containing) =>
        _log.Entries.Count(entry => entry.Level == LogLevel.Warning && entry.Text.Contains(containing));

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void Unreadable(string path)
    {
        File.SetUnixFileMode(path, UnixFileMode.None);
    }

    private static ProviderState State(DateTimeOffset now, double used = 40) =>
        new(
            ToolId.Claude,
            new ProviderUsageSnapshot(
                "Plan",
                [new ProviderMeter("five", "five", MeterKind.Percent) { Used = used, ResetAt = now.AddHours(2.5), WindowLength = TimeSpan.FromHours(5) }],
                now,
                "five"),
            RefreshOutcomeKind.Changed,
            null,
            now,
            null,
            IsConfigured: true);

    // JsonFile

    [Fact]
    public void Corrupt_settings_file_logs_its_name_and_the_corrupt_copy()
    {
        File.WriteAllText(_paths.Settings, $"{{ \"token\": \"{Token}\"");

        new SettingsStore(_paths, _log).Load();

        var line = Assert.Single(_log.Entries, entry => entry.Level == LogLevel.Warning).Text;
        Assert.Contains("settings.json", line);
        Assert.Contains(".corrupt", line);
        Assert.DoesNotContain(_root, line);
        Assert.DoesNotContain(Token, line);
    }

    [Fact]
    public void Corrupt_file_read_three_times_logs_once()
    {
        File.WriteAllText(_paths.Settings, "{ kaputt");
        var store = new SettingsStore(_paths, _log);

        store.Load();
        store.Load();
        store.Load();

        Assert.Equal(1, Warnings("settings.json"));
    }

    [Fact]
    public void Unreadable_settings_file_logs_a_warning_once()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        File.WriteAllText(_paths.Settings, "{}");
        Unreadable(_paths.Settings);
        var store = new SettingsStore(_paths, _log);

        store.Load();
        store.Load();
        store.Load();

        Assert.Equal(1, Warnings("settings.json not readable"));
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public void Unreadable_history_file_logs_a_warning()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        var rate = _paths.History(ToolId.Claude);
        File.WriteAllText(rate, "[]");
        Unreadable(rate);

        _ = new UsageHistory(ToolId.Claude, _paths, TimeZoneInfo.Utc, _log);

        Assert.Equal(1, Warnings(Path.GetFileName(rate) + " not readable"));
    }

    [Fact]
    public void A_file_that_reads_again_logs_the_recovery()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        File.WriteAllText(_paths.Settings, "{}");
        Unreadable(_paths.Settings);
        var store = new SettingsStore(_paths, _log);
        store.Load();

        File.SetUnixFileMode(_paths.Settings, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        store.Load();

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Information && entry.Text.Contains("readable again"));
    }

    // Writers

    [Fact]
    public void History_that_cannot_be_written_logs_a_warning_once_for_three_tries()
    {
        var blocked = _paths.History(ToolId.Claude);
        Directory.CreateDirectory(blocked);
        var history = new UsageHistory(ToolId.Claude, _paths, TimeZoneInfo.Utc, _log);

        history.Record(State(Now), Now);
        history.Flush();
        history.Flush();
        history.Flush();

        Assert.Equal(1, Warnings("history not saved"));
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public void History_logs_again_after_a_save_worked_in_between()
    {
        var blocked = _paths.History(ToolId.Claude);
        Directory.CreateDirectory(blocked);
        var history = new UsageHistory(ToolId.Claude, _paths, TimeZoneInfo.Utc, _log);
        history.Record(State(Now), Now);
        history.Flush();

        Directory.Delete(blocked);
        history.Flush();
        File.Delete(blocked);
        Directory.CreateDirectory(blocked);
        history.Record(State(Now, 50), Now.AddMinutes(5));
        history.Flush();

        Assert.Equal(2, Warnings("history not saved"));
    }

    [Fact]
    public void Readout_holds_that_cannot_be_written_log_a_warning_once()
    {
        Directory.CreateDirectory(_paths.ReadoutHolds);
        var holds = new ReadoutHolds(_paths, _log);

        holds.Hide(ToolId.Claude, State(Now));
        holds.Hide(ToolId.Codex, State(Now));
        holds.Hide(ToolId.Copilot, State(Now));

        Assert.Equal(1, Warnings("readout-holds.json not saved"));
    }

    [Fact]
    public void Token_gate_that_cannot_be_written_logs_a_warning_without_the_token()
    {
        Directory.CreateDirectory(_paths.ClaudeTokenGate);
        var gate = new ClaudeTokenGate(_paths, _log);

        gate.Block(Token, Now, Now.AddHours(1));
        gate.Block(Token, Now, Now.AddHours(1));

        Assert.Equal(1, Warnings("not saved"));
        Assert.DoesNotContain(Token, _log.AllText);
    }

    [Fact]
    public async Task Snapshot_cache_that_cannot_be_written_logs_a_warning()
    {
        Directory.CreateDirectory(_paths.Snapshots);
        var coordinator = new UsageCoordinator([new ChangedProvider(State(Now).Snapshot!)], Context(), new SnapshotCache(_paths, _log));
        using var stop = new CancellationTokenSource();
        var done = new TaskCompletionSource();
        coordinator.Updated += states =>
        {
            if (states[ToolId.Claude].LastOutcome is not null)
            {
                done.TrySetResult();
            }
        };

        var run = coordinator.RunAsync(stop.Token);
        await done.Task.WaitAsync(TestTimeout);
        await stop.CancelAsync();
        await run.WaitAsync(TestTimeout);

        Assert.Equal(1, Warnings("Snapshot cache not saved"));
    }

    [Fact]
    public void Parse_cache_that_cannot_be_written_logs_a_warning()
    {
        Directory.CreateDirectory(_paths.ClaudeParseCache);
        var projects = Path.Combine(_config, "projects");
        Directory.CreateDirectory(projects);
        File.WriteAllText(
            Path.Combine(projects, "a.jsonl"),
            "{\"type\":\"assistant\",\"timestamp\":\"2026-11-02T10:00:00Z\",\"requestId\":\"r1\","
            + "\"message\":{\"id\":\"m1\",\"model\":\"claude-opus-5-5\",\"usage\":{\"output_tokens\":10}}}\n");
        var scanner = new ClaudeLogScanner(Context());

        scanner.ScanIfDue();

        Assert.Equal(1, Warnings(Path.GetFileName(_paths.ClaudeParseCache) + " not saved"));
    }

    [Fact]
    public void Leftover_temp_file_that_cannot_be_deleted_is_logged_by_name()
    {
        var target = Path.Combine(_paths.Root, "x.json");
        var temp = target + ".tmp";

        // The move takes the temp file away, so the leftover is deleted only when the move failed.
        Assert.Throws<IOException>(() => AtomicFile.Write(
            target,
            stream => stream.WriteByte(1),
            (_, _) =>
            {
                if (!Directory.Exists(temp))
                {
                    File.Delete(temp);
                    Directory.CreateDirectory(temp);
                    File.WriteAllText(Path.Combine(temp, "keep"), "x");
                }

                throw new IOException("locked");
            },
            _log));

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Debug && entry.Text.Contains("attempt 1"));
        Assert.Equal(1, Warnings("x.json.tmp could not be deleted"));
        Assert.DoesNotContain(_root, _log.AllText);
    }

    // Credentials

    [Fact]
    public async Task Broken_claude_credentials_log_a_warning_without_token_or_path()
    {
        File.WriteAllText(Path.Combine(_config, ".credentials.json"), $"{{\"claudeAiOauth\":{{\"accessToken\":\"{Token}\"");
        var provider = new ClaudeProvider();

        for (var pass = 0; pass < 3; pass++)
        {
            await provider.RefreshAsync(Context(), null, CancellationToken.None);
        }

        Assert.Equal(1, Warnings("Claude: credentials file not usable"));
        Assert.DoesNotContain(Token, _log.AllText);
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public async Task Unreadable_claude_credentials_log_a_warning()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        var file = Path.Combine(_config, ".credentials.json");
        File.WriteAllText(file, "{}");
        Unreadable(file);

        await new ClaudeProvider().RefreshAsync(Context(), null, CancellationToken.None);

        Assert.Equal(1, Warnings("Claude: credentials file not usable"));
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public async Task Broken_codex_credentials_log_a_warning_without_token_or_path()
    {
        File.WriteAllText(Path.Combine(_config, "auth.json"), $"{{\"tokens\":{{\"access_token\":\"{Token}\"");
        var provider = new CodexProvider();

        for (var pass = 0; pass < 3; pass++)
        {
            await provider.RefreshAsync(Context(), null, CancellationToken.None);
        }

        Assert.Equal(1, Warnings("Codex: auth.json not usable"));
        Assert.DoesNotContain(Token, _log.AllText);
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public void Unreadable_codex_config_is_logged_once_for_every_loop()
    {
        // Root reads a file whatever its mode says, as in CI containers.
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        var config = Path.Combine(_config, "config.toml");
        File.WriteAllText(config, "cli_auth_credentials_store = \"keyring\"");
        Unreadable(config);
        var provider = new CodexProvider();

        for (var pass = 0; pass < 3; pass++)
        {
            Assert.False(provider.IsConfigured(Context()));
        }

        Assert.Equal(1, Warnings("Codex: config.toml not readable"));
        Assert.DoesNotContain(_root, _log.AllText);
    }

    [Fact]
    public async Task Failing_configuration_check_is_logged_once_for_every_loop()
    {
        var provider = new BrokenCheckProvider();
        var coordinator = new UsageCoordinator([provider], Context(), new SnapshotCache(_paths, _log));
        using var stop = new CancellationTokenSource();

        var run = coordinator.RunAsync(stop.Token);
        var deadline = DateTime.UtcNow + TestTimeout;
        while (provider.Checks < 3 && DateTime.UtcNow < deadline)
        {
            coordinator.Wake();
            await Task.Delay(20);
        }

        await stop.CancelAsync();
        await run.WaitAsync(TestTimeout);

        Assert.True(provider.Checks >= 3);
        Assert.Equal(1, _log.Entries.Count(entry => entry.Level == LogLevel.Error && entry.Text.Contains("configuration check failed")));
    }

    // Safety

    [Fact]
    public async Task No_new_line_carries_the_temp_directory_or_a_token()
    {
        File.WriteAllText(_paths.Settings, $"{{ \"token\": \"{Token}\"");
        new SettingsStore(_paths, _log).Load();

        Directory.CreateDirectory(_paths.History(ToolId.Claude));
        var history = new UsageHistory(ToolId.Claude, _paths, TimeZoneInfo.Utc, _log);
        history.Record(State(Now), Now);
        history.Flush();

        Directory.CreateDirectory(_paths.ReadoutHolds);
        new ReadoutHolds(_paths, _log).Hide(ToolId.Claude, State(Now));

        Directory.CreateDirectory(_paths.ClaudeTokenGate);
        new ClaudeTokenGate(_paths, _log).Block(Token, Now, Now.AddHours(1));

        File.WriteAllText(Path.Combine(_config, ".credentials.json"), $"{{\"claudeAiOauth\":{{\"accessToken\":\"{Token}\"");
        await new ClaudeProvider().RefreshAsync(Context(), null, CancellationToken.None);

        File.WriteAllText(Path.Combine(_config, "auth.json"), $"{{\"tokens\":{{\"access_token\":\"{Token}\"");
        await new CodexProvider().RefreshAsync(Context(), null, CancellationToken.None);

        Assert.True(_log.Entries.Count(entry => entry.Level == LogLevel.Warning) >= 5);
        Assert.DoesNotContain(_root, _log.AllText);
        Assert.DoesNotContain(Token, _log.AllText);
        Assert.DoesNotContain("tokenwatch-", _log.AllText);
    }

    private sealed class ChangedProvider(ProviderUsageSnapshot snapshot) : IUsageProvider
    {
        public ToolId Id => ToolId.Claude;

        public bool IsConfigured(ProviderContext context) => true;

        public Task<RefreshOutcome> RefreshAsync(ProviderContext context, ProviderUsageSnapshot? previous, CancellationToken ct) =>
            Task.FromResult(RefreshOutcome.Changed(snapshot));
    }

    private sealed class BrokenCheckProvider : IUsageProvider
    {
        public ToolId Id => ToolId.Claude;

        private int _checks;

        public int Checks => Volatile.Read(ref _checks);

        public bool IsConfigured(ProviderContext context)
        {
            Interlocked.Increment(ref _checks);
            throw new IOException("denied");
        }

        public Task<RefreshOutcome> RefreshAsync(ProviderContext context, ProviderUsageSnapshot? previous, CancellationToken ct) =>
            Task.FromResult(RefreshOutcome.Unchanged());
    }
}
