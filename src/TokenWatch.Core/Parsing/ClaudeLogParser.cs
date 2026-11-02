using System.Globalization;
using System.Text.Json;
using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Parsing;

public sealed record ClaudeLogEntry(string Model, string? Key, DateTimeOffset Timestamp, TokenUsage Usage);

public static class ClaudeLogParser
{
    private const string UnattributedModel = "<unattributed>";

    public static ClaudeLogEntry? Parse(ReadOnlyMemory<byte> line)
    {
        // Most lines are large and of other types, this spares parsing them.
        if (line.Span.IndexOf("\"assistant\""u8) < 0)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ClaudeLogEntry? Read(JsonElement root)
    {
        if (Text(root, "type") != "assistant"
            || !DateTimeOffset.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp))
        {
            return null;
        }

        var message = Child(root, "message");
        var model = Text(message, "model");
        var usage = Child(message, "usage");

        if (model is null || IsSkipped(model) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new ClaudeLogEntry(model, KeyOf(Text(message, "id"), Text(root, "requestId")), timestamp, ReadUsage(usage));
    }

    private static bool IsSkipped(string model) => model.StartsWith('<') && model != UnattributedModel;

    private static string? KeyOf(string? messageId, string? requestId) =>
        messageId is null || requestId is null ? null : $"{messageId}|{requestId}";

    private static TokenUsage ReadUsage(JsonElement usage)
    {
        var split = Child(usage, "cache_creation");
        var hasSplit = split.ValueKind == JsonValueKind.Object;

        return new TokenUsage(
            Input: Count(usage, "input_tokens"),
            CacheRead: Count(usage, "cache_read_input_tokens"),
            CacheWrite5m: hasSplit ? Count(split, "ephemeral_5m_input_tokens") : Count(usage, "cache_creation_input_tokens"),
            CacheWrite1h: hasSplit ? Count(split, "ephemeral_1h_input_tokens") : 0,
            Output: Count(usage, "output_tokens"));
    }

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    private static string? Text(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.String ? child.GetString() : null;
    }

    private static long Count(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.Number && child.TryGetInt64(out var count) ? count : 0;
    }
}
