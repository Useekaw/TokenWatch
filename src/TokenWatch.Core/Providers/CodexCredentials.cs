using System.Text.Json;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;
using static TokenWatch.Core.Parsing.JsonFields;

namespace TokenWatch.Core.Providers;

internal sealed record CodexCredentials(string AccessToken, string? AccountId)
{
    private const string ReadKey = "read:codex-auth";

    // Not JsonFile: its copy of a corrupt file would duplicate the token.
    public static CodexCredentials? Read(string home, ILogger log)
    {
        try
        {
            using var stream = new FileStream(
                CodexHome.AuthFile(home),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var credentials = FromJson(document.RootElement);
            if (FailureMemory.End(log, ReadKey))
            {
                log.LogInformation("Codex: auth.json readable again");
            }

            return credentials;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Without auth.json the secure store may hold the sign-in, the caller decides.
            log.LogDebug("Codex: auth.json missing");
            return null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // Read on every refresh, so a persistent cause is logged once until a read works again.
            if (FailureMemory.Begin(log, ReadKey))
            {
                log.LogWarning("Codex: auth.json not usable: {Error}", LogSafety.Describe(exception));
            }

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

    // Records print their fields, the token must not reach a log that way.
    public override string ToString() => nameof(CodexCredentials);
}
