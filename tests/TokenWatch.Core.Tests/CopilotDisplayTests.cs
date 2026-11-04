using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Tests;

// Copilot goes through the same display rules as the other tools, its window is the month up to the reset.
public sealed class CopilotDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly DisplayOptions German = new(Language.German, TimeZoneInfo.Utc);

    private static ProviderState State(ProviderMeter meter) =>
        new(ToolId.Copilot, new ProviderUsageSnapshot("business", [meter], Now, CopilotUsagePayload.PremiumMeter), RefreshOutcomeKind.Changed, null, Now, null, true);

    private static ProviderMeter Quota(double used) =>
        new(CopilotUsagePayload.PremiumMeter, "Premium", MeterKind.Percent)
        {
            Used = used,
            Limit = 55000,
            ResetAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            WindowLength = TimeSpan.FromDays(30),
            Text = "6.058 / 55.000",
            ContinuesPastLimit = true,
        };

    private static ProviderMeter Credits() =>
        new(CopilotUsagePayload.PremiumMeter, "Genutzte Credits", MeterKind.Count) { Used = 5724 };

    [Fact]
    public void Quota_shows_percent_and_monthly_pace_on_the_card()
    {
        var card = Assert.Single(PopoverContent.Describe(State(Quota(6058)), German, Now).Cards);

        Assert.Equal("11 %", card.Value);
        Assert.Equal("6.058 / 55.000", card.SecondaryText);
        Assert.Equal(11.67, card.Pace!.ElapsedPercent, 2);
        Assert.Equal("Prognose 94 % (78–111 %)", card.ForecastLine?.Split(',')[0]);
        Assert.NotNull(card.ResetLine);
        Assert.Equal(DangerLevel.Normal, card.Danger);
    }

    [Fact]
    public void Readout_shows_the_percent_and_no_arrow_close_to_pace()
    {
        var states = new Dictionary<ToolId, ProviderState> { [ToolId.Copilot] = State(Quota(6058)) };

        var segment = Assert.Single(ReadoutDisplay.Describe(states, new ReadoutOptions(), German, Now).Segments);

        Assert.Equal(ToolId.Copilot, segment.Tool);
        Assert.Equal("11%", Assert.Single(segment.Values).Value);
        Assert.Equal(PaceDirection.None, segment.Values[0].Direction);
    }

    [Fact]
    public void Quota_ahead_of_the_month_gets_an_arrow_in_the_readout()
    {
        var states = new Dictionary<ToolId, ProviderState> { [ToolId.Copilot] = State(Quota(11000)) };

        Assert.Equal(PaceDirection.Over, ReadoutDisplay.Describe(states, new ReadoutOptions(), German, Now).Segments[0].Values[0].Direction);
    }

    [Fact]
    public void Tray_shows_the_rounded_percent() =>
        Assert.Equal("11", TrayDisplay.Describe(State(Quota(6058)), German, Now).Text);

    [Fact]
    public void Quota_over_the_limit_keeps_showing_the_value_because_overage_continues() =>
        Assert.Equal("101 %", PopoverContent.Describe(State(Quota(55550)), German, Now).Cards[0].Value);

    [Fact]
    public void Credits_placeholder_is_a_number_row_and_not_rated_for_the_best_tool()
    {
        var content = PopoverContent.Describe(State(Credits()), German, Now);

        Assert.Empty(content.Cards);
        Assert.Equal("5.724", Assert.Single(content.Rows).Value);
        Assert.False(BestTool.Assess(State(Credits()), Now).Available);
        Assert.Equal("–", TrayDisplay.Describe(State(Credits()), German, Now).Text);
    }

    [Fact]
    public void Quota_counts_for_the_best_tool() =>
        Assert.True(BestTool.Assess(State(Quota(6058)), Now).Healthy);
}
