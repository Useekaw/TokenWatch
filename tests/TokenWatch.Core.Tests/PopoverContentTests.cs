using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class PopoverContentTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);

    private static ProviderState State(
        ProviderUsageSnapshot? snapshot,
        RefreshOutcomeKind? outcome = RefreshOutcomeKind.Changed,
        string? message = null,
        DateTimeOffset? updated = null,
        DateTimeOffset? retryAt = null,
        bool configured = true) =>
        new(ToolId.Claude, snapshot, outcome, message, updated, retryAt, configured);

    private static ProviderUsageSnapshot Snapshot(params ProviderMeter[] meters) => new("pro", meters, Now, null);

    [Fact]
    public void Percent_meters_become_cards_in_their_order()
    {
        var state = State(Snapshot(
            new ProviderMeter("a", "A", MeterKind.Percent) { Used = 1 },
            new ProviderMeter("b", "B", MeterKind.Percent) { Used = 2 }));

        var content = PopoverContent.Describe(state, De, Now);

        Assert.Equal(["a", "b"], content.Cards.Select(card => card.Id));
        Assert.Empty(content.Rows);
        Assert.Null(content.Hint);
    }

    [Fact]
    public void Other_meters_become_rows_even_with_a_limit()
    {
        var state = State(Snapshot(
            new ProviderMeter("count", "C", MeterKind.Count) { Used = 1, Limit = 2 },
            new ProviderMeter("money", "M", MeterKind.Money) { Used = 1, Limit = 2 },
            new ProviderMeter("text", "T", MeterKind.Text) { Text = "x" }));

        var content = PopoverContent.Describe(state, De, Now);

        Assert.Empty(content.Cards);
        Assert.Equal(["count", "money", "text"], content.Rows.Select(row => row.Id));
    }

    [Fact]
    public void Values_stay_visible_next_to_a_failure()
    {
        var state = State(
            Snapshot(new ProviderMeter("a", "A", MeterKind.Percent) { Used = 1 }),
            RefreshOutcomeKind.Failed,
            "Netzwerkfehler");

        var content = PopoverContent.Describe(state, De, Now);

        Assert.Single(content.Cards);
        Assert.Null(content.Hint);
    }

    [Fact]
    public void Without_data_the_hint_shows_the_provider_error() =>
        Assert.Equal(
            "Netzwerkfehler",
            PopoverContent.Describe(State(null, RefreshOutcomeKind.Failed, "Netzwerkfehler"), De, Now).Hint);

    [Fact]
    public void Without_data_the_hint_shows_the_rate_limit() =>
        Assert.Equal(
            "Rate-Limit bis 13:00",
            PopoverContent.Describe(
                State(null, RefreshOutcomeKind.RateLimited, retryAt: Now.AddHours(1)), De, Now).Hint);

    [Fact]
    public void Without_data_the_hint_shows_the_missing_credential() =>
        Assert.Equal(
            "Anmeldung fehlt",
            PopoverContent.Describe(State(null, RefreshOutcomeKind.NeedsCredential), De, Now).Hint);

    [Fact]
    public void Before_the_first_refresh_the_hint_waits() =>
        Assert.Equal("Noch keine Daten", PopoverContent.Describe(State(null, null), De, Now).Hint);

    [Fact]
    public void Empty_snapshot_after_a_refresh_waits_instead_of_showing_an_age() =>
        Assert.Equal(
            "Noch keine Daten",
            PopoverContent.Describe(State(Snapshot(), updated: Now), De, Now).Hint);

    [Theory]
    [InlineData(null, UsageBand.Idle)]
    [InlineData(0d, UsageBand.Idle)]
    [InlineData(0.1, UsageBand.Low)]
    [InlineData(49.9, UsageBand.Low)]
    [InlineData(50d, UsageBand.Moderate)]
    [InlineData(74.9, UsageBand.Moderate)]
    [InlineData(75d, UsageBand.High)]
    [InlineData(89.9, UsageBand.High)]
    [InlineData(90d, UsageBand.Critical)]
    [InlineData(250d, UsageBand.Critical)]
    public void Band_follows_the_status_table(double? percent, UsageBand band) =>
        Assert.Equal(band, PopoverContent.BandOf(percent));

    [Theory]
    [InlineData(null, 0d)]
    [InlineData(-5d, 0d)]
    [InlineData(42d, 0.42)]
    [InlineData(100d, 1d)]
    [InlineData(250d, 1d)]
    public void Bar_fill_is_clamped(double? percent, double fill) =>
        Assert.Equal(fill, PopoverContent.BarFill(percent), 9);
}
