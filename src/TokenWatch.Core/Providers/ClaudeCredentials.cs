using System.Text.Json;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;
using static TokenWatch.Core.Parsing.JsonFields;

namespace TokenWatch.Core.Providers;

internal sealed record ClaudeCredentials(string AccessToken, string? Plan, DateTimeOffset? ExpiresAt)
{
    private const string ReadKey = "read:claude-credentials";

    private static readonly TimeSpan ExpiryGrace = TimeSpan.FromMinutes(5);

    public static string PathOf(ProviderContext context) => Path.Combine(ClaudeHome.Of(context), ".credentials.json");

    // Not JsonFile: its copy of a corrupt file would duplicate the token.
    public static ClaudeCredentials? Read(ProviderContext context)
    {
        try
        {
            using var stream = new FileStream(
                PathOf(context),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var credentials = FromJson(document.RootElement);
            if (FailureMemory.End(context.Log, ReadKey))
            {
                context.Log.LogInformation("Claude: credentials file readable again");
            }

            return credentials;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Not signed in is normal, the caller says so.
            context.Log.LogDebug("Claude: credentials file missing");
            return null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // Read on every refresh, so a persistent cause is logged once until a read works again.
            if (FailureMemory.Begin(context.Log, ReadKey))
            {
                context.Log.LogWarning(
                    "Claude: credentials file not usable: {Error}",
                    LogSafety.Describe(exception));
            }

            return null;
        }
    }

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt + ExpiryGrace;

    private static ClaudeCredentials? FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("claudeAiOauth", out var oauth)
            || oauth.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var token = Text(oauth, "accessToken");
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        DateTimeOffset? expiresAt = oauth.TryGetProperty("expiresAt", out var expiry) && expiry.TryGetInt64(out var milliseconds)
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : null;

        return new ClaudeCredentials(token, Text(oauth, "subscriptionType"), expiresAt);
    }

    // Records print their fields, the token must not reach a log that way.
    public override string ToString() => nameof(ClaudeCredentials);
}
