using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Tests;

public sealed class CopilotUsagePayloadTests
{
    private static readonly DateTimeOffset December = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static CopilotUsage Parse(string json, Language language = Language.German) =>
        CopilotUsagePayload.Parse(json, language) ?? throw new Xunit.Sdk.XunitException("payload not parsed");

    private static string Premium(string snapshot, string extra = "") =>
        $$$"""{"copilot_plan":"pro","quota_reset_date_utc":"2026-12-01T00:00:00.000Z"{{{extra}}},"quota_snapshots":{"premium_interactions":{{{snapshot}}}}}""";

    [Fact]
    public void Real_business_response_gives_the_premium_quota()
    {
        var usage = Parse(Fixture("copilot-user-business.json"));

        Assert.Equal("business", usage.Plan);
        Assert.False(usage.SubscriptionEnded);
        var meter = Assert.Single(usage.Meters);
        Assert.Equal(CopilotUsagePayload.PremiumMeter, meter.Id);
        Assert.Equal("Premium-Kontingent", meter.Label);
        Assert.Equal(MeterKind.Percent, meter.Kind);
        Assert.Equal(6058, meter.Used);
        Assert.Equal(55000, meter.Limit);
        Assert.Equal(11.01, meter.UsedPercent!.Value, 2);
        Assert.Equal("6.058 / 55.000", meter.Text);
        Assert.Equal(December, meter.ResetAt);
        Assert.Equal(TimeSpan.FromDays(30), meter.WindowLength);
        Assert.True(meter.ContinuesPastLimit);
    }

    [Fact]
    public void English_label_and_separators() =>
        Assert.Equal(
            ("Premium quota", "6,058 / 55,000"),
            (Parse(Fixture("copilot-user-business.json"), Language.English).Meters[0].Label,
                Parse(Fixture("copilot-user-business.json"), Language.English).Meters[0].Text));

    [Fact]
    public void Unlimited_quota_is_a_text_meter()
    {
        var meter = Assert.Single(Parse(Premium("""{"unlimited":true,"entitlement":0,"remaining":0}""")).Meters);

        Assert.Equal(MeterKind.Text, meter.Kind);
        Assert.Equal("Unbegrenzt", meter.Text);
        Assert.Null(meter.UsedPercent);
    }

    [Fact]
    public void Zero_entitlement_is_a_placeholder_and_shows_the_credits_used()
    {
        var meter = Assert.Single(Parse(Premium(
            """{"unlimited":false,"entitlement":0,"remaining":0,"credits_used":5724,"token_based_billing":true}""")).Meters);

        Assert.Equal(MeterKind.Count, meter.Kind);
        Assert.Equal("Genutzte Credits", meter.Label);
        Assert.Equal(5724, meter.Used);
        Assert.Null(meter.Limit);
        Assert.Null(meter.UsedPercent);
        Assert.Equal(December, meter.ResetAt);
    }

    [Fact]
    public void Placeholder_without_credits_gives_no_meter() =>
        Assert.Empty(Parse(Premium("""{"unlimited":false,"entitlement":0,"remaining":0}""")).Meters);

    [Fact]
    public void Remaining_falls_back_to_quota_remaining_then_percent()
    {
        Assert.Equal(1000, Parse(Premium("""{"entitlement":3000,"quota_remaining":2000}""")).Meters[0].Used);
        Assert.Equal(750, Parse(Premium("""{"entitlement":3000,"percent_remaining":75}""")).Meters[0].Used);
        Assert.Empty(Parse(Premium("""{"entitlement":3000}""")).Meters);
    }

    [Fact]
    public void Negative_remaining_counts_as_use_past_the_limit() =>
        Assert.Equal(320, Parse(Premium("""{"entitlement":300,"remaining":-20}""")).Meters[0].Used);

    [Fact]
    public void Remaining_above_the_entitlement_gives_zero_use() =>
        Assert.Equal(0, Parse(Premium("""{"entitlement":300,"remaining":310}""")).Meters[0].Used);

    [Fact]
    public void Without_overage_the_meter_stops_at_the_limit() =>
        Assert.False(Parse(Premium("""{"entitlement":300,"remaining":0,"overage_permitted":false}""")).Meters[0].ContinuesPastLimit);

    [Fact]
    public void Window_is_the_calendar_month_before_the_reset()
    {
        var json = """{"quota_reset_date_utc":"2026-03-01T00:00:00Z","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""";

        Assert.Equal(TimeSpan.FromDays(28), Parse(json).Meters[0].WindowLength);
    }

    [Fact]
    public void Without_reset_there_is_no_window() =>
        Assert.Null(Parse("""{"quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""").Meters[0].WindowLength);

    [Fact]
    public void Bare_reset_date_counts_as_utc()
    {
        var json = """{"quota_reset_date":"2026-12-01","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""";

        Assert.Equal(December, Parse(json).Meters[0].ResetAt);
    }

    [Fact]
    public void Utc_reset_wins_over_the_bare_date()
    {
        var json = """{"quota_reset_date":"2026-11-30","quota_reset_date_utc":"2026-12-01T00:00:00Z","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""";

        Assert.Equal(December, Parse(json).Meters[0].ResetAt);
    }

    [Fact]
    public void Iso_reset_with_offset_is_kept_as_instant()
    {
        var json = """{"quota_reset_date_utc":"2026-12-01T01:00:00+01:00","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""";

        Assert.Equal(December, Parse(json).Meters[0].ResetAt);
    }

    [Fact]
    public void Unreadable_reset_is_left_out()
    {
        var json = """{"quota_reset_date_utc":"soon","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":100}}}""";

        Assert.Null(Parse(json).Meters[0].ResetAt);
    }

    [Fact]
    public void Plan_falls_back_to_the_sku() =>
        Assert.Equal(
            "copilot_for_business_seat_quota",
            Parse("""{"access_type_sku":"copilot_for_business_seat_quota","quota_snapshots":{}}""").Plan);

    [Fact]
    public void Ended_subscription_is_flagged() =>
        Assert.True(Parse("""{"access_type_sku":"subscription_ended","copilot_plan":"individual"}""").SubscriptionEnded);

    [Fact]
    public void Free_plan_counts_chat_requests()
    {
        var json = """{"copilot_plan":"free","limited_user_reset_date":"2026-12-01","monthly_quotas":{"chat":50,"completions":2000},"limited_user_quotas":{"chat":40,"completions":1900}}""";

        var meter = Assert.Single(Parse(json).Meters);

        Assert.Equal(CopilotUsagePayload.ChatMeter, meter.Id);
        Assert.Equal("Chat", meter.Label);
        Assert.Equal(10, meter.Used);
        Assert.Equal(50, meter.Limit);
        Assert.Equal("10 / 50", meter.Text);
        Assert.Equal(December, meter.ResetAt);
    }

    [Fact]
    public void Response_without_any_quota_gives_no_meter() =>
        Assert.Empty(Parse("""{"copilot_plan":"business"}""").Meters);

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("42")]
    public void Unreadable_response_gives_null(string json) =>
        Assert.Null(CopilotUsagePayload.Parse(json, Language.German));
}
