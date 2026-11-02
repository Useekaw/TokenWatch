using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class ClaudeProviderTests : IDisposable
{
    private const string Token = "test-access-token";
    private const string SessionExpired = "Sitzung abgelaufen";
    private const string Usage = """{"five_hour":{"utilization":41},"seven_day":{"utilization":31}}""";

    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly StubHandler _handler = new();
    private readonly HttpClient _http;
    private readonly ProviderContext _context;
    private readonly ClaudeProvider _provider = new();

    public ClaudeProviderTests()
    {
        _http = new HttpClient(_handler);
        Directory.CreateDirectory(ConfigDirectory);
        _context = new ProviderContext(_http, new StoragePaths(Path.Combine(_root, "data")), _clock, ConfigDirectory);
        WriteCredentials(Token, Now.AddHours(1));
    }

    private string ConfigDirectory => Path.Combine(_root, "config");

    private string CredentialsPath => Path.Combine(ConfigDirectory, ".credentials.json");

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void WriteCredentials(string token, DateTimeOffset expiresAt) =>
        File.WriteAllText(CredentialsPath, JsonSerializer.Serialize(new
        {
            claudeAiOauth = new
            {
                accessToken = token,
                refreshToken = "must-stay-unused",
                expiresAt = expiresAt.ToUnixTimeMilliseconds(),
                subscriptionType = "pro",
            },
        }));

    private Task<RefreshOutcome> Refresh(ProviderUsageSnapshot? previous = null) =>
        _provider.RefreshAsync(_context, previous, CancellationToken.None);

    [Fact]
    public void Configured_follows_the_credentials_file()
    {
        Assert.True(_provider.IsConfigured(_context));

        File.Delete(CredentialsPath);

        Assert.False(_provider.IsConfigured(_context));
    }

    [Fact]
    public async Task Request_uses_endpoint_and_headers()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);

        await Refresh();

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.anthropic.com/api/oauth/usage", request.RequestUri!.ToString());
        Assert.Equal($"Bearer {Token}", request.Headers.Authorization!.ToString());
        Assert.Equal("oauth-2025-04-20", Assert.Single(request.Headers.GetValues("anthropic-beta")));
        Assert.StartsWith("TokenWatch/", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Success_gives_snapshot_with_plan_and_tray_meter()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Equal("pro", outcome.Snapshot!.Plan);
        Assert.Equal("five_hour", outcome.Snapshot.TrayMeterId);
        Assert.Equal(Now, outcome.Snapshot.RefreshedAt);
        Assert.Equal(2, outcome.Snapshot.Meters.Count);
    }

    [Fact]
    public async Task Tray_meter_falls_back_to_first_meter()
    {
        _handler.Reply(HttpStatusCode.OK, """{"seven_day":{"utilization":31}}""");

        var outcome = await Refresh();

        Assert.Equal("seven_day", outcome.Snapshot!.TrayMeterId);
    }

    [Fact]
    public async Task Same_values_give_unchanged()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);
        var first = await Refresh();
        _clock.Advance(TimeSpan.FromMinutes(2));

        var second = await Refresh(first.Snapshot);

        Assert.Equal(RefreshOutcomeKind.Unchanged, second.Kind);
    }

    [Fact]
    public async Task New_values_give_changed()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);
        var first = await Refresh();
        _handler.Reply(HttpStatusCode.OK, """{"five_hour":{"utilization":42},"seven_day":{"utilization":31}}""");

        var second = await Refresh(first.Snapshot);

        Assert.Equal(RefreshOutcomeKind.Changed, second.Kind);
    }

    [Fact]
    public async Task Missing_credentials_need_credential_without_request()
    {
        File.Delete(CredentialsPath);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("{}")]
    [InlineData("""{"claudeAiOauth":{"accessToken":""}}""")]
    public async Task Unusable_credentials_need_credential_and_leave_no_copy(string content)
    {
        File.WriteAllText(CredentialsPath, content);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Empty(_handler.Requests);
        Assert.Equal(".credentials.json", Path.GetFileName(Assert.Single(Directory.GetFiles(ConfigDirectory))));
    }

    [Fact]
    public async Task Token_counts_until_five_minutes_after_expiry()
    {
        _handler.Reply(HttpStatusCode.OK, Usage);
        WriteCredentials(Token, Now.AddMinutes(-5).AddSeconds(1));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
    }

    [Fact]
    public async Task Token_is_expired_five_minutes_after_expiry_without_request()
    {
        WriteCredentials(Token, Now.AddMinutes(-5));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Equal(SessionExpired, outcome.Message);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Missing_expiry_still_tries_the_request()
    {
        File.WriteAllText(CredentialsPath, $$$"""{"claudeAiOauth":{"accessToken":"{{{Token}}}"}}""");
        _handler.Reply(HttpStatusCode.OK, Usage);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.Null(outcome.Snapshot!.Plan);
    }

    [Fact]
    public async Task Rate_limit_passes_retry_after_on()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "{}", TimeSpan.FromSeconds(90));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.RateLimited, outcome.Kind);
        Assert.Equal(TimeSpan.FromSeconds(90), outcome.RetryAfter);
    }

    [Fact]
    public async Task Rate_limit_with_date_counts_from_now()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "{}", date: Now.AddMinutes(3));

        var outcome = await Refresh();

        Assert.Equal(TimeSpan.FromMinutes(3), outcome.RetryAfter);
    }

    [Fact]
    public async Task Rate_limit_with_past_date_waits_zero()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "{}", date: Now.AddMinutes(-3));

        var outcome = await Refresh();

        Assert.Equal(TimeSpan.Zero, outcome.RetryAfter);
    }

    [Fact]
    public async Task Rate_limit_without_header_has_no_wait()
    {
        _handler.Reply(HttpStatusCode.TooManyRequests, "{}");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.RateLimited, outcome.Kind);
        Assert.Null(outcome.RetryAfter);
    }

    [Fact]
    public async Task Unauthorized_blocks_this_token_for_one_hour()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");

        var first = await Refresh();
        Assert.Equal(RefreshOutcomeKind.NeedsCredential, first.Kind);
        Assert.Equal(SessionExpired, first.Message);

        _clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1));
        var blocked = await Refresh();
        Assert.Equal(RefreshOutcomeKind.NeedsCredential, blocked.Kind);
        Assert.Single(_handler.Requests);

        _clock.Advance(TimeSpan.FromSeconds(1));
        WriteCredentials(Token, _clock.GetUtcNow().AddHours(1));
        _handler.Reply(HttpStatusCode.OK, Usage);
        Assert.Equal(RefreshOutcomeKind.Changed, (await Refresh()).Kind);
    }

    [Fact]
    public async Task Block_survives_a_restart()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");
        await Refresh();

        var outcome = await new ClaudeProvider().RefreshAsync(_context, null, CancellationToken.None);

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task New_token_is_not_blocked()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");
        await Refresh();
        WriteCredentials("other-token", Now.AddHours(1));
        _handler.Reply(HttpStatusCode.OK, Usage);

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
    }

    [Fact]
    public async Task Gate_file_holds_only_a_hash()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");

        await Refresh();

        var content = File.ReadAllText(_context.Paths.ClaudeTokenGate);
        Assert.DoesNotContain(Token, content);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "Serverfehler (403)")]
    [InlineData(HttpStatusCode.InternalServerError, "Serverfehler (500)")]
    public async Task Other_status_fails(HttpStatusCode status, string message)
    {
        _handler.Reply(status, "{}");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal(message, outcome.Message);
    }

    [Fact]
    public async Task Unreadable_response_fails()
    {
        _handler.Reply(HttpStatusCode.OK, "<html>");

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("Antwort nicht lesbar", outcome.Message);
    }

    [Fact]
    public async Task Network_error_fails_and_shows_no_details()
    {
        _handler.Fail(new HttpRequestException($"boom {Token}"));

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
        Assert.Equal("Netzwerkfehler", outcome.Message);
    }

    [Fact]
    public async Task Client_timeout_fails()
    {
        _handler.Fail(new TaskCanceledException());

        var outcome = await Refresh();

        Assert.Equal(RefreshOutcomeKind.Failed, outcome.Kind);
    }

    [Fact]
    public async Task Cancellation_passes_through()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _handler.Fail(new TaskCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _provider.RefreshAsync(_context, null, stop.Token));
    }

    [Fact]
    public async Task English_messages_follow_the_language()
    {
        _handler.Reply(HttpStatusCode.Unauthorized, "{}");

        var outcome = await new ClaudeProvider(Language.English).RefreshAsync(_context, null, CancellationToken.None);

        Assert.Equal("Session expired", outcome.Message);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _reply = () => new HttpResponseMessage(HttpStatusCode.OK);

        public List<HttpRequestMessage> Requests { get; } = [];

        public void Reply(HttpStatusCode status, string body, TimeSpan? delta = null, DateTimeOffset? date = null) =>
            _reply = () =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
                if (delta is not null)
                {
                    response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(delta.Value);
                }
                else if (date is not null)
                {
                    response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(date.Value);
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
