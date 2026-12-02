using System.Text.Json;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Providers;

public sealed record CodexRpcReading(string? LimitsJson, string? Plan, bool SignedOut);

// Line-delimited JSON-RPC without a jsonrpc field. Notifications arrive in between,
// answers arrive in any order, so everything is matched by id.
public static class CodexRpc
{
    private const int InitializeId = 1;
    private const int LimitsId = 2;
    private const int AccountId = 3;

    public static async Task<CodexRpcReading> ExchangeAsync(
        TextWriter input,
        TextReader output,
        ILogger log,
        CancellationToken ct)
    {
        var version = typeof(CodexRpc).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        await SendAsync(input, new
        {
            id = InitializeId,
            method = "initialize",
            @params = new { clientInfo = new { name = "tokenwatch", title = "TokenWatch", version } },
        }, ct);
        await ReadUntilAsync(output, [InitializeId], log, ct);

        await SendAsync(input, new { method = "initialized" }, ct);
        await SendAsync(input, new { id = LimitsId, method = "account/rateLimits/read" }, ct);
        await SendAsync(input, new { id = AccountId, method = "account/read", @params = new { } }, ct);

        var answers = await ReadUntilAsync(output, [LimitsId, AccountId], log, ct);
        return ToReading(answers.GetValueOrDefault(LimitsId), answers.GetValueOrDefault(AccountId));
    }

    private static async Task SendAsync(TextWriter input, object message, CancellationToken ct)
    {
        await input.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
        await input.FlushAsync(ct);
    }

    private static async Task<Dictionary<int, string>> ReadUntilAsync(
        TextReader output,
        int[] ids,
        ILogger log,
        CancellationToken ct)
    {
        var answers = new Dictionary<int, string>();

        while (answers.Count < ids.Length)
        {
            var line = await output.ReadLineAsync(ct);
            if (line is null)
            {
                log.LogWarning("Codex: app-server closed stdout with {Count} of {Total} answers", answers.Count, ids.Length);
                break;
            }

            if (AnswerId(line, ids) is { } id)
            {
                answers[id] = line;
                log.LogDebug("Codex: answer {Id}: {Skeleton}", id, LogSafety.Skeleton(line));
            }
        }

        return answers;
    }

    private static int? AnswerId(string line, int[] ids)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;

            // A method makes it a notification or a server request, even with an id.
            return root.ValueKind == JsonValueKind.Object
                && !root.TryGetProperty("method", out _)
                && root.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.Number
                && id.TryGetInt32(out var value)
                && ids.Contains(value)
                ? value
                : null;
        }
        catch (JsonException)
        {
            // A line that is no JSON is no answer, the read loop goes on to the next line. Static helper
            // without a logger, the loop logs the answers it takes and a closed stdout.
            return null;
        }
    }

    private static CodexRpcReading ToReading(string? limits, string? account)
    {
        var (signedOut, plan) = ReadAccount(account);
        return new CodexRpcReading(Result(limits), plan, signedOut);
    }

    // The limits error for a signed-out account shares its code with protocol errors,
    // only account/read tells them apart.
    private static (bool SignedOut, string? Plan) ReadAccount(string? answer)
    {
        if (Result(answer) is not { } result)
        {
            return (false, null);
        }

        using var document = JsonDocument.Parse(result);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("account", out var account))
        {
            return (false, null);
        }

        var needsAuth = root.TryGetProperty("requiresOpenaiAuth", out var flag) && flag.ValueKind == JsonValueKind.True;
        var plan = account.ValueKind == JsonValueKind.Object
            && account.TryGetProperty("planType", out var type)
            && type.ValueKind == JsonValueKind.String
                ? type.GetString()
                : null;

        return (account.ValueKind == JsonValueKind.Null && needsAuth, plan);
    }

    private static string? Result(string? answer)
    {
        if (answer is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(answer);
        return document.RootElement.TryGetProperty("result", out var result) ? result.GetRawText() : null;
    }
}
