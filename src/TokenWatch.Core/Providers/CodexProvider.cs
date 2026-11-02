using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Providers;

public sealed class CodexProvider(
    Language language = Language.German,
    ICodexAppServer? appServer = null,
    Func<string?>? findExecutable = null) : IUsageProvider
{
    private const string UsageUrl = "https://chatgpt.com/backend-api/wham/usage";
    private const string Origin = "https://chatgpt.com";
    private const string Referer = "https://chatgpt.com/";
    private const string AccountHeader = "ChatGPT-Account-Id";

    private static readonly ProductInfoHeaderValue UserAgent = new(
        "TokenWatch",
        typeof(CodexProvider).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    private readonly UiText _text = UiText.For(language);
    private readonly ICodexAppServer _appServer = appServer ?? new CodexAppServer();
    private readonly Func<string?> _findExecutable = findExecutable
        ?? (() => CodexExecutable.Find(CodexSearchPaths.Current(), OperatingSystem.IsWindows()));

    private readonly CodexReadGate _gate = new();
    private int _reading;

    public ToolId Id => ToolId.Codex;

    public bool IsConfigured(ProviderContext context)
    {
        var home = CodexHome.Of(context);
        return File.Exists(CodexHome.AuthFile(home)) || CodexHome.UsesSecureStore(home);
    }

    public async Task<RefreshOutcome> RefreshAsync(
        ProviderContext context,
        ProviderUsageSnapshot? previous,
        CancellationToken ct)
    {
        var home = CodexHome.Of(context);
        var credentials = CodexCredentials.Read(home);
        context.Log.LogDebug(
            "Codex: auth.json {AuthFile}, token {Token}, secure store {SecureStore}",
            File.Exists(CodexHome.AuthFile(home)),
            credentials is not null,
            CodexHome.UsesSecureStore(home));

        if (credentials is not null)
        {
            return await ReadFromServiceAsync(context, home, credentials, previous, ct);
        }

        if (CodexHome.UsesSecureStore(home))
        {
            return await ReadThroughCodexAsync(context, home, previous, ct);
        }

        return RefreshOutcome.NeedsCredential();
    }

    private async Task<RefreshOutcome> ReadFromServiceAsync(
        ProviderContext context,
        string home,
        CodexCredentials credentials,
        ProviderUsageSnapshot? previous,
        CancellationToken ct)
    {
        var now = context.Clock.GetUtcNow();

        // A rejected token stays rejected until the sign-in files change, no need to ask again each minute.
        if (_gate.Replay(home, CodexHome.Fingerprint(home), now) is { Refusal.Kind: RefreshOutcomeKind.NeedsCredential } replay)
        {
            context.Log.LogWarning("Codex: sign-in refused since {At:O}, no request sent", replay.At);
            return replay.Refusal;
        }

        using var request = BuildRequest(credentials);

        try
        {
            using var response = await context.Http.SendAsync(request, ct);
            context.Log.LogDebug("Codex: HTTP {Status}", (int)response.StatusCode);

            switch (response.StatusCode)
            {
                case HttpStatusCode.TooManyRequests:
                    return RefreshOutcome.RateLimited(HttpRetry.After(response, now));

                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    context.Log.LogWarning("Codex: token rejected, asking app-server");
                    return await ReadThroughCodexAsync(context, home, previous, ct, _text.SessionExpired);
            }

            if (!response.IsSuccessStatusCode)
            {
                return RefreshOutcome.Failed(_text.ServerError(((int)response.StatusCode).ToString()));
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            context.Log.LogDebug("Codex: usage response: {Skeleton}", LogSafety.Skeleton(json));

            var usage = CodexUsagePayload.ParseHttp(json, language);
            if (usage is null)
            {
                context.Log.LogWarning("Codex: usage response unreadable: {Skeleton}", LogSafety.Skeleton(json));
                return RefreshOutcome.Failed(_text.ResponseUnreadable);
            }

            return ToOutcome(ToSnapshot(usage, now), previous);
        }
        catch (Exception exception) when (
            exception is HttpRequestException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            context.Log.LogWarning("Codex: request failed: {Error}", LogSafety.Describe(exception));
            return RefreshOutcome.Failed(_text.NetworkFailed);
        }
    }

    private async Task<RefreshOutcome> ReadThroughCodexAsync(
        ProviderContext context,
        string home,
        ProviderUsageSnapshot? previous,
        CancellationToken ct,
        string? missingMessage = null)
    {
        var now = context.Clock.GetUtcNow();
        var fingerprint = CodexHome.Fingerprint(home);

        if (_gate.Replay(home, fingerprint, now) is { } replay)
        {
            context.Log.Log(
                replay.Refusal is { Kind: RefreshOutcomeKind.NeedsCredential } ? LogLevel.Warning : LogLevel.Debug,
                "Codex: read throttled, repeating result from {At:O}",
                replay.At);
            return replay.Refusal ?? ToOutcome(replay.Snapshot!, previous, replay.At);
        }

        var executable = _findExecutable();
        if (executable is null)
        {
            context.Log.LogWarning("Codex: no executable found");
            return Remember(RefreshOutcome.NeedsCredential(missingMessage ?? _text.CodexNotFound), home, now);
        }

        if (Interlocked.Exchange(ref _reading, 1) == 1)
        {
            context.Log.LogWarning("Codex: read already running");
            return RefreshOutcome.Failed(_text.CodexBusy);
        }

        try
        {
            var reading = await _appServer.ReadAsync(executable, home, context.Log, ct);
            return Evaluate(context, reading, home, now, previous);
        }
        catch (Exception exception) when (exception is OperationCanceledException && ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException or Win32Exception
                or InvalidOperationException or JsonException or UnauthorizedAccessException)
        {
            context.Log.LogWarning("Codex: app-server read failed: {Error}", LogSafety.Describe(exception));
            return Remember(RefreshOutcome.Failed(_text.CodexReadFailed), home, now);
        }
        finally
        {
            Interlocked.Exchange(ref _reading, 0);
        }
    }

    private RefreshOutcome Evaluate(
        ProviderContext context,
        CodexRpcReading reading,
        string home,
        DateTimeOffset now,
        ProviderUsageSnapshot? previous)
    {
        var fingerprint = CodexHome.Fingerprint(home);

        if (reading.LimitsJson is { } json && CodexUsagePayload.ParseRpc(json, reading.Plan, language) is { } usage)
        {
            var snapshot = ToSnapshot(usage, now);
            _gate.Succeeded(home, fingerprint, now, snapshot);
            return ToOutcome(snapshot, previous);
        }

        if (reading.SignedOut)
        {
            context.Log.LogWarning("Codex: app-server reports no account");
            var refusal = RefreshOutcome.NeedsCredential(_text.CodexSignedOut);
            _gate.SignedOut(home, fingerprint, now, refusal, CodexHome.HasSignInFiles(home));
            return refusal;
        }

        context.Log.LogWarning("Codex: app-server gave no usable limits");
        return Remember(RefreshOutcome.Failed(_text.CodexReadFailed), home, now);
    }

    private RefreshOutcome Remember(RefreshOutcome refusal, string home, DateTimeOffset now)
    {
        _gate.Refused(home, CodexHome.Fingerprint(home), now, refusal);
        return refusal;
    }

    private static HttpRequestMessage BuildRequest(CodexCredentials credentials)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);
        request.Headers.Add("Origin", Origin);
        request.Headers.Referrer = new Uri(Referer);
        request.Headers.UserAgent.Add(UserAgent);

        if (!string.IsNullOrEmpty(credentials.AccountId))
        {
            request.Headers.TryAddWithoutValidation(AccountHeader, credentials.AccountId);
        }

        return request;
    }

    private static ProviderUsageSnapshot ToSnapshot(CodexUsage usage, DateTimeOffset now)
    {
        var tray = usage.Meters.Any(meter => meter.Id == CodexUsagePayload.SessionMeter)
            ? CodexUsagePayload.SessionMeter
            : usage.Meters[0].Id;

        return new ProviderUsageSnapshot(usage.Plan, usage.Meters, now, tray);
    }

    private static RefreshOutcome ToOutcome(
        ProviderUsageSnapshot snapshot,
        ProviderUsageSnapshot? previous,
        DateTimeOffset? readAt = null) =>
        snapshot.HasSameValues(previous) ? RefreshOutcome.Unchanged(readAt) : RefreshOutcome.Changed(snapshot);
}
