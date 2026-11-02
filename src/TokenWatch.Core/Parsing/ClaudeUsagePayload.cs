using System.Globalization;
using System.Text.Json;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Parsing;

public static class ClaudeUsagePayload
{
    public const string FiveHourMeter = "five_hour";

    private const string WeekMeter = "seven_day";
    private const string SonnetMeter = "seven_day_sonnet";
    private const string FableMeter = "seven_day_fable";
    private const string OpusMeter = "seven_day_opus";

    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    private static readonly TimeSpan OneWeek = TimeSpan.FromDays(7);

    private static readonly string[] MeterOrder = [FiveHourMeter, WeekMeter, SonnetMeter, FableMeter, OpusMeter];

    public static IReadOnlyList<ProviderMeter>? Parse(string json, Language language)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var values = FromObjects(root);
            if (values.Count == 0)
            {
                values = FromLimits(root);
            }

            var continues = IsTrue(Child(root, "extra_usage"), "is_enabled");
            var meters = MeterOrder
                .Where(values.ContainsKey)
                .Where(id => IsShown(id, values[id]))
                .Select(id => ToMeter(id, values[id], continues, UiText.For(language)))
                .ToList();

            return meters.Count == 0 ? null : meters;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, Reading> FromObjects(JsonElement root)
    {
        var values = new Dictionary<string, Reading>();

        foreach (var id in MeterOrder)
        {
            var limit = Child(root, id);
            if (Number(limit, "utilization") is { } used)
            {
                values[id] = new Reading(used, Time(limit, "resets_at"));
            }
        }

        return values;
    }

    private static Dictionary<string, Reading> FromLimits(JsonElement root)
    {
        var values = new Dictionary<string, Reading>();

        if (!root.TryGetProperty("limits", out var limits) || limits.ValueKind != JsonValueKind.Array)
        {
            return values;
        }

        foreach (var limit in limits.EnumerateArray())
        {
            if (MeterOf(limit) is { } id && Number(limit, "percent") is { } used)
            {
                values[id] = new Reading(used, Time(limit, "resets_at"));
            }
        }

        return values;
    }

    private static string? MeterOf(JsonElement limit) =>
        Text(limit, "kind") switch
        {
            "session" => FiveHourMeter,
            "weekly_all" => WeekMeter,
            "weekly_scoped" => ScopedMeter(Text(Child(Child(limit, "scope"), "model"), "display_name")),
            _ => null,
        };

    private static string? ScopedMeter(string? model)
    {
        if (model is null)
        {
            return null;
        }

        if (model.Contains("sonnet", StringComparison.OrdinalIgnoreCase))
        {
            return SonnetMeter;
        }

        if (model.Contains("fable", StringComparison.OrdinalIgnoreCase))
        {
            return FableMeter;
        }

        return model.Contains("opus", StringComparison.OrdinalIgnoreCase) ? OpusMeter : null;
    }

    private static bool IsShown(string id, Reading reading) =>
        id switch
        {
            SonnetMeter or FableMeter => reading.Used > 0 || reading.ResetAt is not null,
            OpusMeter => reading.Used > 0,
            _ => true,
        };

    private static ProviderMeter ToMeter(string id, Reading reading, bool continues, UiText text) =>
        new(id, Label(id, text), MeterKind.Percent)
        {
            Used = reading.Used,
            ResetAt = reading.ResetAt,
            WindowLength = id == FiveHourMeter ? FiveHours : OneWeek,
            ContinuesPastLimit = continues,
        };

    private static string Label(string id, UiText text) =>
        id switch
        {
            FiveHourMeter => text.FiveHours,
            WeekMeter => text.Week,
            SonnetMeter => "Sonnet",
            FableMeter => "Fable",
            _ => "Opus",
        };

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    private static double? Number(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.Number ? child.GetDouble() : null;
    }

    private static string? Text(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.String ? child.GetString() : null;
    }

    private static bool IsTrue(JsonElement element, string name) =>
        Child(element, name).ValueKind == JsonValueKind.True;

    // The same reset came back as 21:49:59.65 and 21:50:00.00, the nearest minute keeps snapshots comparable.
    private static DateTimeOffset? Time(JsonElement element, string name) =>
        DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? NearestMinute(time)
            : null;

    internal static DateTimeOffset NearestMinute(DateTimeOffset time)
    {
        var halfUp = time.AddSeconds(30);
        return halfUp.AddTicks(-(halfUp.Ticks % TimeSpan.TicksPerMinute));
    }

    private sealed record Reading(double Used, DateTimeOffset? ResetAt);
}
