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

    private static readonly ProductInfoHeaderValue UserAgent = new(
        "TokenWatch",
        typeof(CopilotProvider).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    private readonly UiText _text = UiText.For(language);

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
                    return RefreshOutcome.NeedsCredential(_text.CopilotTokenRejected);

                case HttpStatusCode.Forbidden:
                    Credentials.Forget();
                    return RefreshOutcome.NeedsCredential(_text.CopilotForbidden);

                case HttpStatusCode.NotFound:
                    return RefreshOutcome.NeedsCredential(_text.CopilotNoSubscription);
            }

            if (!response.IsSuccessStatusCode)
            {
                return RefreshOutcome.Failed(_text.ServerError(((int)response.StatusCode).ToString()));
            }

            var usage = CopilotUsagePayload.Parse(await response.Content.ReadAsStringAsync(ct), language);
            if (usage is null)
            {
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

            var snapshot = new ProviderUsageSnapshot(usage.Plan, usage.Meters, now, CopilotUsagePayload.PremiumMeter);
            return snapshot.HasSameValues(previous) ? RefreshOutcome.Unchanged() : RefreshOutcome.Changed(snapshot);
        }
        catch (Exception exception) when (
            exception is HttpRequestException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            context.Log.LogWarning("Copilot: request failed: {Error}", LogSafety.Describe(exception));
            return RefreshOutcome.Failed(_text.NetworkFailed);
        }
    }

    private static HttpRequestMessage BuildRequest(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(UserAgent);
        return request;
    }
}
