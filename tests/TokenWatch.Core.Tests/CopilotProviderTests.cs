using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class CopilotProviderTests : IDisposable
{
    private const string GhToken = "gho_test-token";
    private const string StoredToken = "github_pat_stored";
    private const string Usage = """{"copilot_plan":"business","quota_reset_date_utc":"2026-12-01T00:00:00Z","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":200}}}""";

    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly StubHandler _handler = new();
    private readonly HttpClient _http;
    private readonly FakeGh _gh = new() { Token = GhToken };
    private readonly MemoryCredentialStore _store = new();
    private readonly Dictionary<string, string> _variables = [];
    private readonly RecordingLogger _log = new();
    private readonly ProviderContext _context;
    private readonly CopilotProvider _provider;

    public CopilotProviderTests()
    {
        _http = new HttpClient(_handler);
        _context = new ProviderContext(_http, new StoragePaths(Path.Combine(_root, "data")), _clock)
        {
            Credentials = _store,
            Log = _log,
        };
        _provider = new CopilotProvider(gh: _gh, environment: name => _variables.GetValueOrDefault(name));
    }

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Task<RefreshOutcome> Refresh(ProviderUsageSnapshot? previous = null) =>
        _provider.RefreshAsync(_context, previous, CancellationToken.None);

    [Fact]
    public async Task Request_uses_endpoint_and_headers()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/copilot_internal/user", request.RequestUri!.ToString());
        Assert.Equal($"token {GhToken}", request.Headers.Authorization!.ToString());
        Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
        Assert.StartsWith("TokenWatch/", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Success_gives_the_premium_meter_as_tray_meter()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal("business", outcome.Snapshot!.Plan);
        Assert.Equal("premium", outcome.Snapshot.TrayMeterId);
        Assert.Equal(Now, outcome.Snapshot.RefreshedAt);
        Assert.Equal(100.0 / 3, Assert.Single(outcome.Snapshot.Meters).UsedPercent!.Value, 6);
    }

    [Fact]
    public async Task Same_values_give_unchanged()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);
        var first = await Refresh();

        var second = await Refresh(first.Snapshot);

        Assert.Equal(RefreshOutcomeKind.Unchanged, second.Kind);
    }

    [Fact]
    public async Task Missing_token_needs_a_credential_without_a_request()
    {
        _gh.Path = null;

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Rate_limit_passes_retry_after()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "", TimeSpan.FromMinutes(3));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.RateLimited, outcome.Kind);
        Assert.Equal(TimeSpan.FromMinutes(3), outcome.RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "GitHub-Token abgelehnt")]
    [InlineData(HttpStatusCode.Forbidden, "Token abgelehnt oder kein Zugriff durch Lizenz oder Organisation")]
    [InlineData(HttpStatusCode.NotFound, "Kein Copilot-Abo")]
    public async Task Rejections_need_a_credential(HttpStatusCode status, string message)
    {
        _handler.Reply(status, "{}");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal(message, outcome.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Rejected_gh_token_is_fetched_again(HttpStatusCode status)
    {
        _handler.Reply(status, "{}");
        await Refresh();
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();

        Assert.Equal(2, _gh.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Rejected_token_is_not_sent_again_until_the_hold_ends(HttpStatusCode status)
    {
        _handler.Reply(status, "{}");
        var first = await Refresh();
        _handler.Reply(HttpStatusCode.OK, Usage);

        _clock.Advance(CopilotProvider.RejectedHold - TimeSpan.FromSeconds(1));
        var held = await Refresh();

        Assert.Single(_handler.Requests);
        Assert.Equal(RefreshOutcomeKind.NeedsCredential, held.Kind);
        Assert.Equal(first.Message, held.Message);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(RefreshOutcomeKind.Changed, (await Refresh()).Kind);
    }

    [Fact]
    public async Task New_token_is_sent_at_once_after_a_rejection()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");
        await Refresh();
        _handler.Reply(HttpStatusCode.OK, Usage);
        _gh.Token = "gho_renewed";

        Assert.Equal(RefreshOutcomeKind.Changed, (await Refresh()).Kind);
    }

    [Fact]
    public async Task Gh_token_is_kept_between_refreshes()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();
        await Refresh();

        Assert.Equal(1, _gh.Calls);
    }

    [Fact]
    public async Task Server_error_fails()
    {
        _handler.Reply(HttpStatusCode.BadGateway, "");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("Serverfehler (502)", outcome.Message);
    }

    [Fact]
    public async Task Unreadable_response_fails()
    {
        _handler.Reply(HttpStatusCode.OK, "<html>");

        Assert.Equal("Antwort nicht lesbar", (await Refresh()).Message);
    }

    [Fact]
    public async Task Response_without_quota_fails()
    {
        _handler.Reply(HttpStatusCode.OK, """{"copilot_plan":"business"}""");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("Keine Kontingentdaten", outcome.Message);
    }

    [Fact]
    public async Task Ended_subscription_needs_a_credential()
    {
        _handler.Reply(HttpStatusCode.OK, """{"access_type_sku":"subscription_ended"}""");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal("Copilot-Abo beendet", outcome.Message);
    }

    [Fact]
    public async Task Network_error_fails()
    {
        _handler.Fail(new HttpRequestException("no route"));

        Assert.Equal(RefreshOutcomeKind.Failed, (await Refresh()).Kind);
    }

    [Fact]
    public async Task Token_never_reaches_the_log()
    {
        _store.Write(CredentialKeys.CopilotToken, StoredToken);
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");

        await Refresh();
        _store.Delete(CredentialKeys.CopilotToken);
        await Refresh();

        Assert.NotEmpty(_log.Entries);
        Assert.DoesNotContain(StoredToken, _log.AllText);
        Assert.DoesNotContain(GhToken, _log.AllText);
    }

    [Fact]
    public void Configured_follows_the_token_sources()
    {
        Assert.True(_provider.IsConfigured(_context));

        _gh.Path = null;
        Assert.False(_provider.IsConfigured(_context));

        _variables["GITHUB_TOKEN"] = "ghp_env";
        Assert.True(_provider.IsConfigured(_context));
    }

    [Fact]
    public void Configured_check_never_starts_gh()
    {
        _provider.IsConfigured(_context);

        Assert.Equal(0, _gh.Calls);
    }

    internal sealed class FakeGh : IGhCli
    {
        public string? Path { get; set; } = "/usr/bin/gh";

        public string? Token { get; set; }

        public int Calls { get; private set; }

        public string? Find() => Path;

        public Task<string?> TokenAsync(string executable, ILogger log, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Token);
        }
    }

    internal sealed class MemoryCredentialStore : ICredentialStore
    {
        private readonly Dictionary<string, string> _secrets = [];

        public bool Broken { get; set; }

        public string? Read(string key) =>
            Broken ? throw new InvalidOperationException("store broken") : _secrets.GetValueOrDefault(key);

        public void Write(string key, string secret) => _secrets[key] = secret;

        public void Delete(string key) => _secrets.Remove(key);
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

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(_reply());
        }
    }
}
