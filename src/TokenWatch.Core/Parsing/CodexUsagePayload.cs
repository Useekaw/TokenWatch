using System.Globalization;
using System.Text.Json;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Parsing;

public sealed record CodexUsage(string? Plan, IReadOnlyList<ProviderMeter> Meters);

public sealed record CodexWindow(double UsedPercent, int? Minutes, DateTimeOffset? ResetAt);

public static class CodexUsagePayload
{
    public const string SessionMeter = "session";
    public const string WeekMeter = "weekly";
    public const string CreditMeter = "credit";
    public const string ResetsMeter = "resets";
    public const string BalanceMeter = "credit_balance";

    private const int WeekMinutes = 10080;
    private const int FiveHourMinutes = 300;
    private const int MinutesPerDay = 1440;

    // Response of GET wham/usage, field names in snake_case.
    public static CodexUsage? ParseHttp(string json, Language language) =>
        Parse(json, root =>
        {
            var limits = Child(root, "rate_limit");
            var spend = Child(Child(root, "spend_control"), "individual_limit");

            return new Fields(
                Text(root, "plan_type"),
                [HttpWindow(Child(limits, "primary_window")), HttpWindow(Child(limits, "secondary_window"))],
                Number(spend, "used_percent"),
                spend,
                Time(spend, "reset_at"),
                Number(Child(root, "rate_limit_reset_credits"), "available_count"),
                Credits(Child(root, "credits"), "has_credits"));
        }, language);

    // Result of account/rateLimits/read, field names in camelCase.
    public static CodexUsage? ParseRpc(string json, string? plan, Language language) =>
        Parse(json, root =>
        {
            var limits = Child(root, "rateLimits");
            var spend = Child(limits, "individualLimit");

            return new Fields(
                plan ?? Text(limits, "planType"),
                [RpcWindow(Child(limits, "primary")), RpcWindow(Child(limits, "secondary"))],
                100 - Number(spend, "remainingPercent"),
                spend,
                Time(spend, "resetsAt"),
                Number(Child(root, "rateLimitResetCredits"), "availableCount"),
                Credits(Child(limits, "credits"), "hasCredits"));
        }, language);

    // A window of a week or longer is the week, even when it arrives as primary.
    public static (CodexWindow? Session, CodexWindow? Week) ByLength(CodexWindow? primary, CodexWindow? secondary)
    {
        if (primary is null || secondary is null)
        {
            var only = primary ?? secondary;
            return only?.Minutes >= WeekMinutes || (only is not null && primary is null && only.Minutes is null)
                ? (null, only)
                : (only, null);
        }

        return secondary.Minutes < primary.Minutes ? (secondary, primary) : (primary, secondary);
    }

    private static CodexUsage? Parse(string json, Func<JsonElement, Fields> read, Language language)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var fields = read(document.RootElement);
            var meters = ToMeters(fields, UiText.For(language));
            return meters.Any(meter => meter.Kind == MeterKind.Percent) ? new CodexUsage(fields.Plan, meters) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<ProviderMeter> ToMeters(Fields fields, UiText text)
    {
        var meters = new List<ProviderMeter>();
        var (session, week) = ByLength(fields.Windows[0], fields.Windows[1]);

        if (session is not null)
        {
            meters.Add(WindowMeter(SessionMeter, session, text.FiveHours, text));
        }

        if (week is not null)
        {
            meters.Add(WindowMeter(WeekMeter, week, text.Week, text));
        }

        if (fields.SpendPercent is { } spent)
        {
            meters.Add(new ProviderMeter(CreditMeter, text.CreditLimit, MeterKind.Percent)
            {
                Used = spent,
                ResetAt = fields.SpendReset,
                Text = SpendText(fields.Spend),
            });
        }

        if (fields.ResetCredits is { } credits)
        {
            var count = (int)credits;
            meters.Add(new ProviderMeter(ResetsMeter, text.SavedResets, MeterKind.Count)
            {
                Used = count,
                Text = text.SavedResetCount(count),
            });
        }

        if (Balance(fields.Credits, text) is { } balance)
        {
            meters.Add(balance);
        }

        return meters;
    }

    private static ProviderMeter WindowMeter(string id, CodexWindow window, string fallback, UiText text) =>
        new(id, Label(window.Minutes, fallback, text), MeterKind.Percent)
        {
            Used = window.UsedPercent,
            ResetAt = window.ResetAt,
            WindowLength = window.Minutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
        };

    private static string Label(int? minutes, string fallback, UiText text) =>
        minutes switch
        {
            null or <= 0 => fallback,
            FiveHourMinutes => text.FiveHours,
            WeekMinutes => text.Week,
            >= MinutesPerDay and var length when length % MinutesPerDay == 0 => text.WindowDays(length / MinutesPerDay),
            >= 60 and var length when length % 60 == 0 => text.WindowHours(length / 60),
            _ => fallback,
        };

    // Same rules as the Codex TUI: unlimited first, then a positive balance, otherwise only available.
    private static ProviderMeter? Balance(CodexCredits credits, UiText text)
    {
        if (credits.Unlimited)
        {
            return new ProviderMeter(BalanceMeter, text.PremiumTokens, MeterKind.Text) { Text = text.Unlimited };
        }

        if (!credits.HasCredits)
        {
            return null;
        }

        return credits.Balance is { } balance && double.IsFinite(balance) && balance > 0
            ? new ProviderMeter(BalanceMeter, text.PremiumTokens, MeterKind.Count)
            {
                Used = Math.Round(balance, MidpointRounding.AwayFromZero),
            }
            : new ProviderMeter(BalanceMeter, text.PremiumTokens, MeterKind.Text) { Text = text.Available };
    }

    private static CodexCredits Credits(JsonElement credits, string hasCredits) =>
        new(Flag(credits, hasCredits), Flag(credits, "unlimited"), Amount(credits, "balance"));

    private static string? SpendText(JsonElement spend) =>
        Amount(spend, "used") is { } used && Amount(spend, "limit") is { } limit
            ? string.Create(CultureInfo.InvariantCulture, $"{used:0.##} / {limit:0.##}")
            : null;

    private static CodexWindow? HttpWindow(JsonElement window) =>
        Number(window, "used_percent") is { } used
            ? new CodexWindow(used, (int?)(Number(window, "limit_window_seconds") / 60), Time(window, "reset_at"))
            : null;

    private static CodexWindow? RpcWindow(JsonElement window) =>
        Number(window, "usedPercent") is { } used
            ? new CodexWindow(used, (int?)Number(window, "windowDurationMins"), Time(window, "resetsAt"))
            : null;

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    private static double? Number(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.Number ? child.GetDouble() : null;
    }

    private static bool Flag(JsonElement element, string name) =>
        Child(element, name).ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.String ? child.GetString() : null;
    }

    // Spend amounts are strings on the wire, a number is accepted as well.
    private static double? Amount(JsonElement element, string name) =>
        Number(element, name)
        ?? (double.TryParse(Text(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null);

    private static DateTimeOffset? Time(JsonElement element, string name)
    {
        if (Number(element, name) is not { } seconds)
        {
            return null;
        }

        try
        {
            return ClaudeUsagePayload.NearestMinute(DateTimeOffset.FromUnixTimeSeconds((long)seconds));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private sealed record Fields(
        string? Plan,
        CodexWindow?[] Windows,
        double? SpendPercent,
        JsonElement Spend,
        DateTimeOffset? SpendReset,
        double? ResetCredits,
        CodexCredits Credits);

    private sealed record CodexCredits(bool HasCredits, bool Unlimited, double? Balance);
}
