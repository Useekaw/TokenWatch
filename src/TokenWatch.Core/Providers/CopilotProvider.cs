using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Providers;

public sealed class CopilotProvider(
    Language language = Language.German,
    IGhCli? gh = null,
    Func<string, string?>? environment = null) : IUsageProvider
{
    private const string UsageUrl = "https://api.github.com/copilot_internal/user";

    // A rejected token stays rejected for a while, no need to ask again each minute. A new token asks at once.
    public static readonly TimeSpan RejectedHold = TimeSpan.FromMinutes(15);

    private readonly UiText _text = UiText.For(language);
    private (string Token, DateTimeOffset At, RefreshOutcome Refusal)? _rejected;

    public CopilotCredentials Credentials { get; } =
        new(gh ?? new GhCli(), environment ?? Environment.GetEnvironmentVariable);

    public ToolId Id => ToolId.Copilot;

    public bool IsConfigured(ProviderContext context) => Credentials.Detect(context) is not null;

    public async Task<RefreshOutcome> RefreshAsync(
        ProviderContext context,
        ProviderUsageSnapshot? previous,
        CancellationToken ct)
    {
        var token = await Credentials.GetAsync(context, ct);
        if (token is null)
        {
            context.Log.LogDebug("Copilot: no token found");
            return RefreshOutcome.NeedsCredential();
        }

        context.Log.LogDebug("Copilot: token from {Source}", token.Source);
        var now = context.Clock.GetUtcNow();
        if (_rejected is { } rejected && rejected.Token == token.Value && now - rejected.At < RejectedHold && now >= rejected.At)
        {
            context.Log.LogDebug("Copilot: token rejected at {At:O}, no request sent", rejected.At);
            return rejected.Refusal;
        }

        using var request = BuildRequest(token.Value);

        try
        {
            using var response = await context.Http.SendAsync(request, ct);
            context.Log.LogDebug("Copilot: HTTP {Status}", (int)response.StatusCode);

            switch (response.StatusCode)
            {
                case HttpStatusCode.TooManyRequests:
                    return RefreshOutcome.RateLimited(HttpRetry.After(response, now));

                case HttpStatusCode.Unauthorized:
                    Credentials.Forget();
                    return Reject(token, now, _text.CopilotTokenRejected);

                case HttpStatusCode.Forbidden:
                    Credentials.Forget();
                    return Reject(token, now, _text.CopilotForbidden);

                case HttpStatusCode.NotFound:
                    return Reject(token, now, _text.CopilotNoSubscription);
            }

            if (!response.IsSuccessStatusCode)
            {
                return RefreshOutcome.Failed(_text.ServerError(((int)response.StatusCode).ToString()));
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var usage = CopilotUsagePayload.Parse(json, language);
            if (usage is null)
            {
                context.Log.LogWarning("Copilot: usage response unreadable: {Skeleton}", LogSafety.Skeleton(json));
                return RefreshOutcome.Failed(_text.ResponseUnreadable);
            }

            if (usage.SubscriptionEnded)
            {
                return RefreshOutcome.NeedsCredential(_text.CopilotSubscriptionEnded);
            }

            if (usage.Meters.Count == 0)
            {
                context.Log.LogWarning("Copilot: response without quota data");
                return RefreshOutcome.Failed(_text.CopilotNoQuota);
            }

            var snapshot = new ProviderUsageSnapshot(usage.Plan, usage.Meters, now, usage.Meters[0].Id);
            return snapshot.HasSameValues(previous) ? RefreshOutcome.Unchanged() : RefreshOutcome.Changed(snapshot);
        }
        catch (Exception exception) when (
            exception is HttpRequestException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            context.Log.LogWarning("Copilot: request failed: {Error}", LogSafety.Describe(exception));
            return RefreshOutcome.Failed(_text.NetworkFailed);
        }
    }

    private RefreshOutcome Reject(CopilotToken token, DateTimeOffset now, string message)
    {
        var refusal = RefreshOutcome.NeedsCredential(message);
        _rejected = (token.Value, now, refusal);
        return refusal;
    }

    private static HttpRequestMessage BuildRequest(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(UserAgents.TokenWatch);
        return request;
    }
}
