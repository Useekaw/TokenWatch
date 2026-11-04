using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class OverviewContentTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);
    private static readonly DisplayOptions En = new(Language.English, TimeZoneInfo.Utc);
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);

    private static ProviderMeter Percent(string id, string label, double used, TimeSpan? remaining = null) =>
        new(id, label, MeterKind.Percent)
        {
            Used = used,
            ResetAt = Now + (remaining ?? TimeSpan.FromHours(2)),
            WindowLength = Window,
        };

    private static ProviderState State(
        ToolId tool,
        ProviderUsageSnapshot? snapshot,
        RefreshOutcomeKind? outcome = RefreshOutcomeKind.Changed,
        string? message = null,
        bool configured = true) =>
        new(tool, snapshot, outcome, message, snapshot is null ? null : Now, null, configured);

    private static ProviderUsageSnapshot Snapshot(string? tray, params ProviderMeter[] meters) => new("Max", meters, Now, tray);

    private static IReadOnlyDictionary<ToolId, ProviderState> States(params ProviderState[] states) =>
        states.ToDictionary(state => state.Id);

    [Fact]
    public void One_card_per_tool_in_tool_order()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Copilot, null),
                State(ToolId.Codex, null),
                State(ToolId.Claude, null)),
            De,
            Now);

        Assert.Equal([ToolId.Claude, ToolId.Codex, ToolId.Copilot], overview.Cards.Select(card => card.Tool));
    }

    [Fact]
    public void Card_shows_name_plan_and_percent_meters_as_windows()
    {
        var snapshot = Snapshot(
            "five_hour",
            Percent("five_hour", "5 Stunden", 42),
            Percent("seven_day", "Woche", 18),
            new ProviderMeter("credits", "Kreditlimit", MeterKind.Money) { Used = 12.5, Limit = 50, Unit = "USD" });

        var card = OverviewContent.Describe(States(State(ToolId.Claude, snapshot)), De, Now).Cards.Single();

        Assert.Equal("Claude", card.Name);
        Assert.Equal("Max", card.Plan);
        Assert.Equal(["five_hour", "seven_day"], card.Windows.Select(window => window.Id));
        Assert.Equal(["5 Stunden", "Woche"], card.Windows.Select(window => window.Label));
        Assert.Equal("42 %", card.Windows[0].Value);
        Assert.Equal(42, card.Windows[0].UsedPercent);
        Assert.Null(card.Hint);
    }

    [Fact]
    public void Marks_tell_the_tools_apart() =>
        Assert.Equal(
            ["Cl", "Cx", "Cp"],
            new[] { ToolId.Claude, ToolId.Codex, ToolId.Copilot }.Select(OverviewContent.MarkOf));

    [Fact]
    public void Other_meters_form_the_detail_line()
    {
        var snapshot = Snapshot(
            "five_hour",
            Percent("five_hour", "5 Stunden", 42),
            new ProviderMeter("credits", "Kreditlimit", MeterKind.Money) { Used = 12.5, Limit = 50, Unit = "USD" },
            new ProviderMeter("saved", "Gespeicherte Resets", MeterKind.Count) { Used = 2, Text = "2 verfügbar" });

        var card = OverviewContent.Describe(States(State(ToolId.Codex, snapshot)), De, Now).Cards.Single();

        Assert.Equal("Kreditlimit 12,50 $ / 50,00 $ · Gespeicherte Resets 2 verfügbar", card.Detail);
    }

    [Fact]
    public void Without_other_meters_there_is_no_detail()
    {
        var card = OverviewContent.Describe(
            States(State(ToolId.Claude, Snapshot("a", Percent("a", "A", 1)))), De, Now).Cards.Single();

        Assert.Null(card.Detail);
    }

    [Fact]
    public void Reset_line_comes_from_the_tray_meter()
    {
        var snapshot = Snapshot(
            "seven_day",
            Percent("five_hour", "5 Stunden", 42, TimeSpan.FromHours(2)),
            Percent("seven_day", "Woche", 18, TimeSpan.FromHours(3)));

        var card = OverviewContent.Describe(States(State(ToolId.Claude, snapshot)), De, Now).Cards.Single();

        Assert.Equal("Reset in 3 Std.", card.ResetLine);
    }

    [Fact]
    public void Status_follows_the_tray_icon()
    {
        // 95 % after 3 of 5 h: limit long before the reset, in under 30 min.
        var snapshot = Snapshot("five_hour", Percent("five_hour", "5 Stunden", 95));

        var card = OverviewContent.Describe(States(State(ToolId.Claude, snapshot)), De, Now).Cards.Single();

        Assert.Equal(DangerLevel.Alert, card.Status);
        Assert.False(card.NeedsSignIn);
    }

    [Fact]
    public void Missing_sign_in_shows_the_hint_instead_of_windows()
    {
        var card = OverviewContent.Describe(
            States(State(ToolId.Codex, null, RefreshOutcomeKind.NeedsCredential)), De, Now).Cards.Single();

        Assert.Empty(card.Windows);
        Assert.Equal("Anmeldung fehlt", card.Hint);
        Assert.True(card.NeedsSignIn);
        Assert.Equal(DangerLevel.Idle, card.Status);
    }

    [Fact]
    public void Missing_sign_in_hides_old_values()
    {
        var snapshot = Snapshot("a", Percent("a", "A", 40));

        var card = OverviewContent.Describe(
            States(State(ToolId.Claude, snapshot, RefreshOutcomeKind.NeedsCredential, "Sitzung abgelaufen")), De, Now).Cards.Single();

        Assert.Empty(card.Windows);
        Assert.Null(card.ResetLine);
        Assert.Equal("Sitzung abgelaufen", card.Hint);
        Assert.True(card.NeedsSignIn);
    }

    [Fact]
    public void Missing_data_shows_the_provider_error()
    {
        var card = OverviewContent.Describe(
            States(State(ToolId.Claude, null, RefreshOutcomeKind.Failed, "Netzwerkfehler")), De, Now).Cards.Single();

        Assert.Equal("Netzwerkfehler", card.Hint);
        Assert.Null(card.ResetLine);
    }

    [Fact]
    public void Unconfigured_tool_says_so()
    {
        var card = OverviewContent.Describe(
            States(State(ToolId.Codex, null, null, configured: false)), De, Now).Cards.Single();

        Assert.Equal("Nichts eingerichtet", card.Hint);
        Assert.True(card.NeedsSignIn);
    }

    [Fact]
    public void No_hint_line_when_nothing_is_tight()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Claude, Snapshot("a", Percent("a", "A", 20))),
                State(ToolId.Codex, Snapshot("a", Percent("a", "A", 20)))),
            De,
            Now);

        Assert.Null(overview.Recommendation);
    }

    [Fact]
    public void Switch_hint_names_both_tools()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Claude, Snapshot("a", Percent("a", "A", 95))),
                State(ToolId.Codex, Snapshot("a", Percent("a", "A", 20)))),
            De,
            Now);

        Assert.Equal("Claude wird knapp, besser Codex nutzen", overview.Recommendation);
    }

    [Fact]
    public void Blocked_hint_says_limit_reached()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Claude, Snapshot("a", Percent("a", "A", 100))),
                State(ToolId.Codex, Snapshot("a", Percent("a", "A", 20)))),
            En,
            Now);

        Assert.Equal("Claude is at its limit, use Codex instead", overview.Recommendation);
    }

    [Fact]
    public void Two_tight_tools_say_both()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Claude, Snapshot("a", Percent("a", "A", 95))),
                State(ToolId.Codex, Snapshot("a", Percent("a", "A", 100)))),
            De,
            Now);

        Assert.Equal("Beide Tools werden knapp", overview.Recommendation);
    }

    [Fact]
    public void Three_tight_tools_say_all()
    {
        var overview = OverviewContent.Describe(
            States(
                State(ToolId.Claude, Snapshot("a", Percent("a", "A", 95))),
                State(ToolId.Codex, Snapshot("a", Percent("a", "A", 100))),
                State(ToolId.Copilot, Snapshot("a", Percent("a", "A", 100)))),
            En,
            Now);

        Assert.Equal("All tools are running low", overview.Recommendation);
    }
}
