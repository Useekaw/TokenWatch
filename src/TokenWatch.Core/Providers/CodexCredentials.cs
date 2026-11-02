using System.Text.Json;

namespace TokenWatch.Core.Providers;

internal sealed record CodexCredentials(string AccessToken, string? AccountId)
{
    // Not JsonFile: its copy of a corrupt file would duplicate the token.
    public static CodexCredentials? Read(string home)
    {
        try
        {
            using var stream = new FileStream(
                CodexHome.AuthFile(home),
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

    private static CodexCredentials? FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("tokens", out var tokens)
            || tokens.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var token = Text(tokens, "access_token");
        return string.IsNullOrEmpty(token) ? null : new CodexCredentials(token, Text(tokens, "account_id"));
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Records print their fields, the token must not reach a log that way.
    public override string ToString() => nameof(CodexCredentials);
}
