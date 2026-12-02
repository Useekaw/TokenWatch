using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TokenWatch.Core.Logging;

// Turns data that may hold secrets into something a user can forward. Strings never pass through.
public static class LogSafety
{
    private const string Masked = "<masked>";
    private const int MaxFrames = 8;
    private const int MaxArrayItems = 20;

    private static readonly HashSet<string> MapFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "rateLimitsByLimitId",
    };

    private static readonly HashSet<string> OpaqueFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "rateLimitUpsell",
        "rate_limit_upsell",

        // Codex credit balance, masked wherever it appears, it can arrive as a number.
        "balance",
    };

    // Type and method frames only. Never hand the exception itself to a logger.
    public static string Describe(Exception exception)
    {
        var text = new StringBuilder(exception.GetType().FullName);

        if (exception.InnerException is { } inner)
        {
            text.Append(" <- ").Append(inner.GetType().FullName);
        }

        var frames = new StackTrace(exception, fNeedFileInfo: false).GetFrames()
            .Select(frame => frame.GetMethod())
            .Where(method => method is not null)
            .Take(MaxFrames)
            .Select(method => $"{method!.DeclaringType?.Name}.{method.Name}");

        return text.Append(" at ").AppendJoin(" < ", frames).ToString();
    }

    public static string Skeleton(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return Skeleton(document.RootElement);
        }
        catch (JsonException)
        {
            // Expected: the probe asks whether the text is JSON at all. LogSafety must not log itself.
            return $"<not json, {json.Length} chars>";
        }
    }

    public static string Skeleton(JsonElement element)
    {
        var text = new StringBuilder();
        Write(element, text);
        return text.ToString();
    }

    private static void Write(JsonElement element, StringBuilder text)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(element, text, mapKeys: false);
                break;
            case JsonValueKind.Array:
                WriteArray(element, text);
                break;
            case JsonValueKind.String:
                text.Append(CultureInfo.InvariantCulture, $"<string:{element.GetString()?.Length ?? 0}>");
                break;
            default:
                text.Append(element.GetRawText());
                break;
        }
    }

    private static void WriteObject(JsonElement element, StringBuilder text, bool mapKeys)
    {
        text.Append('{');
        var index = 0;

        foreach (var property in element.EnumerateObject())
        {
            if (index > 0)
            {
                text.Append(',');
            }

            text.Append(mapKeys ? $"<key{index}>" : property.Name).Append(':');
            index++;

            if (MapFields.Contains(property.Name) && property.Value.ValueKind == JsonValueKind.Object)
            {
                WriteObject(property.Value, text, mapKeys: true);
            }
            else if (OpaqueFields.Contains(property.Name) || IsIdentifier(property.Name))
            {
                text.Append(property.Value.ValueKind == JsonValueKind.Null ? "null" : Masked);
            }
            else
            {
                Write(property.Value, text);
            }
        }

        text.Append('}');
    }

    private static void WriteArray(JsonElement element, StringBuilder text)
    {
        text.Append('[');
        var index = 0;

        foreach (var item in element.EnumerateArray())
        {
            if (index == MaxArrayItems)
            {
                text.Append(CultureInfo.InvariantCulture, $",<{element.GetArrayLength() - index} more>");
                break;
            }

            if (index > 0)
            {
                text.Append(',');
            }

            Write(item, text);
            index++;
        }

        text.Append(']');
    }

    // Matches id, account_id and accountId, not valid or individual_limit.
    private static bool IsIdentifier(string name)
    {
        foreach (var part in name.Split('_'))
        {
            if (part.Equals("id", StringComparison.OrdinalIgnoreCase)
                || (part.Length > 2 && part.EndsWith("Id", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }
}
