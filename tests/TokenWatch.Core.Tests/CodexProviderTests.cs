using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class CodexProviderTests : IDisposable
{
    private const string Token = "test-access-token-secret";
    private const string AccountId = "acct-secret-123";
    private const string Usage = """{"plan_type":"plus","rate_limit":{"primary_window":{"used_percent":41,"limit_window_seconds":18000}}}""";
    private const string RpcLimits = """{"rateLimits":{"primary":{"usedPercent":41,"windowDurationMins":300}}}""";

    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly StubHandler _handler = new();
    private readonly StubAppServer _appServer = new();
    private readonly RecordingLogger _log = new();
    private readonly HttpClient _http;
    private readonly ProviderContext _context;
    private readonly CodexProvider _provider;
    private string? _executable = "/usr/bin/codex";
    private int _searches;

    public CodexProviderTests()
    {
        _http = new HttpClient(_handler);
        Directory.CreateDirectory(Home);
        _context = new ProviderContext(_http, new StoragePaths(Path.Combine(_root, "data")), _clock, Home) { Log = _log };
        _provider = new CodexProvider(appServer: _appServer, findExecutable: () =>
        {
            _searches++;
            return _executable;
        });
    }

    private string Home => Path.Combine(_root, "codex");

    private string AuthPath => Path.Combine(Home, "auth.json");

    private string SecurePath => Path.Combine(Home, "secrets", "codex_auth.age");

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void WriteToken(string? accountId = AccountId) =>
        File.WriteAllText(AuthPath, JsonSerializer.Serialize(new
        {
            tokens = new { access_token = Token, refresh_token = "must-stay-unused", account_id = accountId },
        }));

    private void WriteSecureStore()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SecurePath)!);
        File.WriteAllText(SecurePath, "encrypted");
    }

    private Task<RefreshOutcome> Refresh(ProviderUsageSnapshot? previous = null) =>
        _provider.RefreshAsync(_context, previous, CancellationToken.None);

    [Fact]
    public void Not_configured_without_any_sign_in() => Assert.False(_provider.IsConfigured(_context));

    [Fact]
    public void Configured_by_auth_file()
    {
        WriteToken();

        Assert.True(_provider.IsConfigured(_context));
    }

    [Fact]
    public void Configured_by_secure_file()
    {
        WriteSecureStore();

        Assert.True(_provider.IsConfigured(_context));
    }

    [Theory]
    [InlineData("cli_auth_credentials_store = \"keyring\"", true)]
    [InlineData("cli_auth_credentials_store = 'auto'  # comment", true)]
    [InlineData("cli_auth_credentials_store = \"file\"", false)]
    [InlineData("# cli_auth_credentials_store = \"keyring\"", false)]
    public void Keyring_comes_from_the_config(string line, bool configured)
    {
        File.WriteAllText(Path.Combine(Home, "config.toml"), "model = \"x\"\n" + line + "\n");

        Assert.Equal(configured, _provider.IsConfigured(_context));
    }

    [Fact]
    public void Configured_check_starts_nothing_and_sends_nothing()
    {
        WriteSecureStore();
        _provider.IsConfigured(_context);

        Assert.Equal(0, _searches);
        Assert.Equal(0, _appServer.Reads);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Request_uses_endpoint_and_headers()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();

        var request = _handler.Requests.Single();
        Assert.Equal("https://chatgpt.com/backend-api/wham/usage", request.RequestUri?.ToString());
        Assert.Equal(new AuthenticationHeaderValue("Bearer", Token), request.Headers.Authorization);
        Assert.Equal("https://chatgpt.com", request.Headers.GetValues("Origin").Single());
        Assert.Equal("https://chatgpt.com/", request.Headers.Referrer?.ToString());
        Assert.Equal(AccountId, request.Headers.GetValues("ChatGPT-Account-Id").Single());
        Assert.Contains("TokenWatch", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Account_header_stays_away_without_an_id()
    {
        WriteToken(accountId: null);
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();

        Assert.False(_handler.Requests.Single().Headers.Contains("ChatGPT-Account-Id"));
    }

    [Fact]
    public async Task Good_response_gives_changed_with_plan_and_tray_meter()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.OK, Usage);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal("plus", outcome.Snapshot?.Plan);
        Assert.Equal(CodexUsagePayload.SessionMeter, outcome.Snapshot?.TrayMeterId);
        Assert.Equal(Now, outcome.Snapshot?.RefreshedAt);
    }

    [Fact]
    public async Task Week_only_uses_it_as_tray_meter()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.OK, """{"rate_limit":{"primary_window":{"used_percent":1,"limit_window_seconds":604800}}}""");

        var outcome = await Refresh();

        Assert.Equal(CodexUsagePayload.WeekMeter, outcome.Snapshot?.TrayMeterId);
    }

    [Fact]
    public async Task Same_values_give_unchanged_without_a_date()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.OK, Usage);
        var first = await Refresh();

        var outcome = await Refresh(first.Snapshot);

        Assert.Equal(RefreshOutcomeKind.Unchanged, outcome.Kind);
        Assert.Null(outcome.AsOf);
    }

    [Fact]
    public async Task Too_many_requests_gives_rate_limited()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.TooManyRequests, "", TimeSpan.FromMinutes(7));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.RateLimited, outcome.Kind);
        Assert.Equal(TimeSpan.FromMinutes(7), outcome.RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "Serverfehler (500)")]
    [InlineData(HttpStatusCode.BadGateway, "Serverfehler (502)")]
    public async Task Server_errors_fail(HttpStatusCode status, string message)
    {
        WriteToken();
        _handler.Reply(status, "");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(message, outcome.Message);
    }

    [Fact]
    public async Task Unreadable_response_fails()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.OK, "<html>");

        var outcome = await Refresh();

        Assert.Equal("Antwort nicht lesbar", outcome.Message);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task Network_problems_fail(Type exception)
    {
        WriteToken();
        _handler.Fail((Exception)Activator.CreateInstance(exception)!);

        var outcome = await Refresh();

        Assert.Equal("Netzwerkfehler", outcome.Message);
    }

    [Fact]
    public async Task Cancellation_is_passed_on()
    {
        WriteToken();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _handler.Fail(new OperationCanceledException(stop.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _provider.RefreshAsync(_context, null, stop.Token));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"OPENAI_API_KEY":"sk-test"}""")]
    [InlineData("""{"tokens":{"access_token":""}}""")]
    [InlineData("broken")]
    public async Task Auth_file_without_token_and_store_needs_credentials(string json)
    {
        File.WriteAllText(AuthPath, json);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal(0, _appServer.Reads);
    }

    [Fact]
    public async Task Secure_store_reads_through_codex()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal("pro", outcome.Snapshot?.Plan);
        Assert.Equal(_executable, _appServer.Executable);
        Assert.Equal(Home, _appServer.Home);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Missing_binary_needs_credentials()
    {
        WriteSecureStore();
        _executable = null;

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal("Codex-CLI nicht gefunden", outcome.Message);
    }

    [Fact]
    public async Task Throttled_success_keeps_its_read_time()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);
        var first = await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(5));

        var outcome = await Refresh(first.Snapshot);

        Assert.Equal(RefreshOutcomeKind.Unchanged, outcome.Kind);
        Assert.Equal(Now, outcome.AsOf);
        Assert.Equal(1, _appServer.Reads);
    }

    [Fact]
    public async Task Throttled_success_after_a_restart_hands_out_the_snapshot()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);
        var first = await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(1));

        var outcome = await Refresh(previous: null);

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal(first.Snapshot, outcome.Snapshot);
    }

    [Fact]
    public async Task Read_runs_again_after_the_gap()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);
        await Refresh();
        _clock.Advance(CodexReadGate.SameFingerprintGap);

        await Refresh();

        Assert.Equal(2, _appServer.Reads);
    }

    [Fact]
    public async Task Throttled_failure_stays_a_failure()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(null, null, false);
        await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(5));

        var outcome = await Refresh(new ProviderUsageSnapshot("old", [], Now, null));

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("Codex lieferte keine Werte", outcome.Message);
        Assert.Equal(1, _appServer.Reads);
    }

    [Fact]
    public async Task Sign_out_stays_for_six_hours_with_same_files()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(null, null, true);
        var first = await Refresh();
        Assert.Equal("Bei Codex abgemeldet", first.Message);
        _clock.Advance(TimeSpan.FromHours(5.9));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal(1, _appServer.Reads);

        _clock.Advance(TimeSpan.FromHours(0.1));
        await Refresh();

        Assert.Equal(2, _appServer.Reads);
    }

    [Fact]
    public async Task Held_sign_out_logs_a_warning()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(null, null, true);
        await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(5));

        await Refresh();

        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Warning && entry.Text.Contains("read throttled"));
    }

    [Fact]
    public async Task Sign_out_in_keyring_mode_holds_only_15_minutes()
    {
        File.WriteAllText(Path.Combine(Home, "config.toml"), "cli_auth_credentials_store = \"keyring\"\n");
        _appServer.Answer = new CodexRpcReading(null, null, true);
        await Refresh();
        _clock.Advance(CodexReadGate.SameFingerprintGap);

        await Refresh();

        Assert.Equal(2, _appServer.Reads);
    }

    [Fact]
    public async Task New_sign_in_ends_the_sign_out_hold()
    {
        WriteSecureStore();
        _appServer.Answer = new CodexRpcReading(null, null, true);
        await Refresh();
        File.WriteAllText(SecurePath, "encrypted again");
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);
        _clock.Advance(CodexReadGate.MinGap);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(System.ComponentModel.Win32Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task Process_problems_fail_without_throwing(Type exception)
    {
        WriteSecureStore();
        _appServer.Failure = (Exception)Activator.CreateInstance(exception)!;

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
    }

    [Fact]
    public async Task Caller_cancellation_passes_through_the_app_server_path()
    {
        WriteSecureStore();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _appServer.Failure = new OperationCanceledException(stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _provider.RefreshAsync(_context, null, stop.Token));
    }

    [Fact]
    public async Task Second_read_during_a_read_is_refused()
    {
        WriteSecureStore();
        var release = new TaskCompletionSource();
        _appServer.Gate = release.Task;
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);

        var running = Refresh();
        var outcome = await Refresh();
        release.SetResult();
        await running;

        Assert.Equal("Codex wird bereits abgefragt", outcome.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Rejected_token_falls_back_to_codex(HttpStatusCode status)
    {
        WriteToken();
        _handler.Reply(status, "");
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal(1, _appServer.Reads);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Rejected_token_without_binary_needs_credentials(HttpStatusCode status)
    {
        WriteToken();
        _handler.Reply(status, "");
        _executable = null;

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal("Sitzung abgelaufen", outcome.Message);
    }

    [Fact]
    public async Task Rejected_token_is_not_sent_again_during_the_hold()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.Unauthorized, "");
        _appServer.Answer = new CodexRpcReading(null, null, true);
        await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(5));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task Refreshed_token_is_used_after_the_fallback()
    {
        WriteToken();
        _handler.Reply(HttpStatusCode.Unauthorized, "");
        _appServer.Answer = new CodexRpcReading(RpcLimits, "pro", false);
        await Refresh();
        File.WriteAllText(AuthPath, """{"tokens":{"access_token":"renewed-by-codex"}}""");
        _handler.Reply(HttpStatusCode.OK, Usage);
        _clock.Advance(CodexReadGate.MinGap);

        var outcome = await Refresh();

        Assert.Equal("renewed-by-codex", _handler.Requests[^1].Headers.Authorization?.Parameter);
        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
    }

    [Fact]
    public async Task Auth_file_is_never_rewritten()
    {
        WriteToken();
        var before = File.ReadAllText(AuthPath);
        _handler.Reply(HttpStatusCode.Unauthorized, "");
        _appServer.Answer = new CodexRpcReading(null, null, true);

        await Refresh();

        Assert.Equal(before, File.ReadAllText(AuthPath));
        Assert.DoesNotContain(_handler.Requests, request => request.RequestUri?.AbsolutePath.Contains("token") == true);
    }

    [Fact]
    public async Task Logs_hold_structure_but_no_secrets()
    {
        WriteToken();
        var response = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "codex-usage.json")));
        _handler.Reply(HttpStatusCode.OK, response.RootElement.GetRawText());

        await Refresh();

        var text = _log.AllText;
        Assert.Contains("HTTP 200", text);
        Assert.Contains("used_percent:42", text);
        Assert.DoesNotContain(Token, text);
        Assert.DoesNotContain(AccountId, text);
        Assert.DoesNotContain("user-secret", text);
        Assert.DoesNotContain("someone@example.com", text);
        Assert.DoesNotContain("Upgrade now", text);
        Assert.DoesNotContain("workspace_spend_controls", text);
        Assert.DoesNotContain(_root, text);
    }

    [Fact]
    public async Task Failure_paths_log_no_exception_objects_or_messages()
    {
        WriteSecureStore();
        _appServer.Failure = new IOException("/home/someone/secret-path");

        await Refresh();

        WriteToken();
        _handler.Fail(new HttpRequestException($"failed with {Token}"));
        await Refresh();

        Assert.All(_log.Entries, entry => Assert.Null(entry.Exception));
        Assert.Contains(_log.Entries, entry => entry.Level == LogLevel.Warning && entry.Text.Contains("IOException"));
        Assert.DoesNotContain("secret-path", _log.AllText);
        Assert.DoesNotContain(Token, _log.AllText);
    }

    private sealed class StubAppServer : ICodexAppServer
    {
        public CodexRpcReading Answer { get; set; } = new(null, null, false);

        public Exception? Failure { get; set; }

        public Task? Gate { get; set; }

        public int Reads { get; private set; }

        public string? Executable { get; private set; }

        public string? Home { get; private set; }

        public async Task<CodexRpcReading> ReadAsync(string executable, string home, ILogger log, CancellationToken ct)
        {
            Reads++;
            Executable = executable;
            Home = home;

            if (Gate is not null)
            {
                await Gate;
            }

            return Failure is null ? Answer : throw Failure;
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _reply = () => new HttpResponseMessage(HttpStatusCode.OK);

        public List<HttpRequestMessage> Requests { get; } = [];

        public void Reply(HttpStatusCode status, string body, TimeSpan? delta = null) =>
            _reply = () =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
                if (delta is not null)
                {
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(delta.Value);
                }

                return response;
            };

        public void Fail(Exception exception) => _reply = () => throw exception;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_reply());
        }
    }
}
