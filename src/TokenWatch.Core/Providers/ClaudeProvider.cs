using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Providers;

public sealed class ClaudeProvider(Language language = Language.German) : IUsageProvider
{
    private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    private const string BetaHeader = "anthropic-beta";
    private const string BetaValue = "oauth-2025-04-20";

    private static readonly TimeSpan BlockTime = TimeSpan.FromHours(1);

    private readonly UiText _text = UiText.For(language);

    public ToolId Id => ToolId.Claude;

    public bool IsConfigured(ProviderContext context) => File.Exists(ClaudeCredentials.PathOf(context));

    public async Task<RefreshOutcome> RefreshAsync(
        ProviderContext context,
        ProviderUsageSnapshot? previous,
        CancellationToken ct)
    {
        var credentials = ClaudeCredentials.Read(context);
        if (credentials is null)
        {
            context.Log.LogDebug("Claude: no usable credentials file");
            return RefreshOutcome.NeedsCredential();
        }

        var now = context.Clock.GetUtcNow();
        var gate = new ClaudeTokenGate(context.Paths, context.Log);

        if (credentials.IsExpired(now) || gate.IsBlocked(credentials.AccessToken, now))
        {
            context.Log.LogDebug("Claude: token expired or blocked, no request sent");
            return RefreshOutcome.NeedsCredential(_text.SessionExpired);
        }

        using var request = BuildRequest(credentials.AccessToken);

        try
        {
            using var response = await context.Http.SendAsync(request, ct);
            context.Log.LogDebug("Claude: HTTP {Status}", (int)response.StatusCode);

            switch (response.StatusCode)
            {
                case HttpStatusCode.TooManyRequests:
                    return RefreshOutcome.RateLimited(HttpRetry.After(response, now));

                case HttpStatusCode.Unauthorized:
                    context.Log.LogWarning("Claude: token rejected, blocked for {Hours} h", BlockTime.TotalHours);
                    gate.Block(credentials.AccessToken, now, now + BlockTime);
                    return RefreshOutcome.NeedsCredential(_text.SessionExpired);
            }

            if (!response.IsSuccessStatusCode)
            {
                return RefreshOutcome.Failed(_text.ServerError(((int)response.StatusCode).ToString()));
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var meters = ClaudeUsagePayload.Parse(json, language);
            if (meters is null)
            {
                context.Log.LogWarning("Claude: usage response unreadable: {Skeleton}", LogSafety.Skeleton(json));
                return RefreshOutcome.Failed(_text.ResponseUnreadable);
            }

            return ToOutcome(meters, credentials.Plan, now, previous);
        }
        catch (Exception exception) when (
            exception is HttpRequestException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            context.Log.LogWarning("Claude: request failed: {Error}", LogSafety.Describe(exception));
            return RefreshOutcome.Failed(_text.NetworkFailed);
        }
    }

    private static HttpRequestMessage BuildRequest(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add(BetaHeader, BetaValue);
        request.Headers.UserAgent.Add(UserAgents.TokenWatch);
        return request;
    }

    private static RefreshOutcome ToOutcome(
        IReadOnlyList<ProviderMeter> meters,
        string? plan,
        DateTimeOffset now,
        ProviderUsageSnapshot? previous)
    {
        var tray = meters.Any(meter => meter.Id == ClaudeUsagePayload.FiveHourMeter)
            ? ClaudeUsagePayload.FiveHourMeter
            : meters[0].Id;
        var snapshot = new ProviderUsageSnapshot(plan, meters, now, tray);

        return snapshot.HasSameValues(previous) ? RefreshOutcome.Unchanged() : RefreshOutcome.Changed(snapshot);
    }
}
