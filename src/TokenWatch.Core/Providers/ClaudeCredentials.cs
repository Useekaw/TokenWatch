using System.Text.Json;

namespace TokenWatch.Core.Providers;

internal sealed record ClaudeCredentials(string AccessToken, string? Plan, DateTimeOffset? ExpiresAt)
{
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
            return FromJson(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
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

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Records print their fields, the token must not reach a log that way.
    public override string ToString() => nameof(ClaudeCredentials);
}
