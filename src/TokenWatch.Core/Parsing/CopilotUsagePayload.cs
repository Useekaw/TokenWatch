using System.Globalization;
using System.Text.Json;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Parsing;

public sealed record CopilotUsage(string? Plan, IReadOnlyList<ProviderMeter> Meters, bool SubscriptionEnded);

// Since June 2026 GitHub bills in AI credits, the quota still arrives as premium_interactions.
// The window of a quota runs from the reset one calendar month earlier to the next reset, so pace works per month.
public static class CopilotUsagePayload
{
    public const string PremiumMeter = "premium";

    public const string ChatMeter = "chat";
    private const string EndedSku = "subscription_ended";

    public static CopilotUsage? Parse(string json, Language language)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var text = UiText.For(language);
            var formatter = new UsageFormatter(language);
            var sku = Text(root, "access_type_sku");
            var reset = ResetOf(root);

            var premium = Child(Child(root, "quota_snapshots"), "premium_interactions");
            var meter = premium is { } snapshot
                ? Premium(snapshot, reset, text, formatter)
                : FreeChat(root, reset, text, formatter);

            return new CopilotUsage(
                Text(root, "copilot_plan") ?? sku,
                meter is null ? [] : [meter],
                sku == EndedSku);
        }
        catch (JsonException)
        {
            // Static parser without a logger, CopilotProvider logs the skeleton when this returns null.
            return null;
        }
    }

    private static ProviderMeter? Premium(JsonElement snapshot, DateTimeOffset? reset, UiText text, UsageFormatter formatter)
    {
        if (IsTrue(snapshot, "unlimited"))
        {
            return new ProviderMeter(PremiumMeter, text.PremiumQuota, MeterKind.Text) { Text = text.Unlimited, ResetAt = reset };
        }

        // A zero entitlement is a placeholder: billing runs on credits without a published cap.
        if (Number(snapshot, "entitlement") is not { } entitlement || entitlement <= 0)
        {
            return Number(snapshot, "credits_used") is { } credits
                ? new ProviderMeter(PremiumMeter, text.CreditsUsed, MeterKind.Count) { Used = credits, ResetAt = reset }
                : null;
        }

        var remaining = Number(snapshot, "remaining")
            ?? Number(snapshot, "quota_remaining")
            ?? (Number(snapshot, "percent_remaining") is { } percent ? entitlement * percent / 100 : null);
        if (remaining is not { } left)
        {
            return null;
        }

        // credits_used is not used here, it does not match entitlement minus remaining in real responses.
        var used = Math.Max(0, entitlement - left);
        return new ProviderMeter(PremiumMeter, text.PremiumQuota, MeterKind.Percent)
        {
            Used = used,
            Limit = entitlement,
            ResetAt = reset,
            WindowLength = MonthBefore(reset),
            Text = $"{formatter.Count(used)} / {formatter.Count(entitlement)}",
            ContinuesPastLimit = IsTrue(snapshot, "overage_permitted"),
        };
    }

    // The free plan reports remaining and total chat requests in two flat objects.
    private static ProviderMeter? FreeChat(JsonElement root, DateTimeOffset? reset, UiText text, UsageFormatter formatter)
    {
        if (Number(Child(root, "monthly_quotas"), ChatMeter) is not { } total
            || total <= 0
            || Number(Child(root, "limited_user_quotas"), ChatMeter) is not { } left)
        {
            return null;
        }

        var used = Math.Max(0, total - left);
        var chatReset = reset ?? DateOf(Text(root, "limited_user_reset_date"));
        return new ProviderMeter(ChatMeter, text.ChatQuota, MeterKind.Percent)
        {
            Used = used,
            Limit = total,
            ResetAt = chatReset,
            WindowLength = MonthBefore(chatReset),
            Text = $"{formatter.Count(used)} / {formatter.Count(total)}",
        };
    }

    // From 2026-12-01 back to 2026-11-01 is 30 days, back from 2026-03-01 it is 28.
    private static TimeSpan? MonthBefore(DateTimeOffset? reset) => reset - reset?.AddMonths(-1);

    private static DateTimeOffset? ResetOf(JsonElement root) =>
        DateOf(Text(root, "quota_reset_date_utc")) ?? DateOf(Text(root, "quota_reset_date"));

    // ISO time or a bare yyyy-MM-dd, both in UTC.
    private static DateTimeOffset? DateOf(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var time)
            ? time
            : null;
    }

    private static JsonElement? Child(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } parent
        && parent.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static double? Number(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } parent
        && parent.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var number)
            ? number
            : null;

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
