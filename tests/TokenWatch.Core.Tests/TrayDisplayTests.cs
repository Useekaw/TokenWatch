using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class TrayDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);

    private static ProviderMeter Percent(double used, double elapsedPercent, string id = "five_hour") =>
        new(id, "5 Stunden", MeterKind.Percent)
        {
            Used = used,
            ResetAt = Now + Window * (1 - elapsedPercent / 100),
            WindowLength = Window,
        };

    private static ProviderState State(
        ToolId tool,
        ProviderUsageSnapshot? snapshot,
        RefreshOutcomeKind? outcome = RefreshOutcomeKind.Changed,
        bool configured = true) =>
        new(tool, snapshot, outcome, null, Now, null, configured);

    private static ProviderUsageSnapshot Snapshot(params ProviderMeter[] meters) =>
        new("pro", meters, Now, meters.FirstOrDefault()?.Id);

    private static IReadOnlyDictionary<ToolId, ProviderState> States(params ProviderState[] states) =>
        states.ToDictionary(state => state.Id);

    [Fact]
    public void Text_is_the_rounded_percent_without_sign()
    {
        var model = TrayDisplay.Describe(State(ToolId.Claude, Snapshot(Percent(41.6, 50))), De, Now);

        Assert.Equal("42", model.Text);
    }

    [Fact]
    public void Full_limit_shows_100()
    {
        var model = TrayDisplay.Describe(State(ToolId.Claude, Snapshot(Percent(100, 50))), De, Now);

        Assert.Equal("100", model.Text);
        Assert.Equal(DangerLevel.Alert, model.Danger);
    }

    [Fact]
    public void Value_above_100_is_capped_to_fit_the_icon()
    {
        var model = TrayDisplay.Describe(State(ToolId.Claude, Snapshot(Percent(1234, 50))), De, Now);

        Assert.Equal("100", model.Text);
    }

    [Fact]
    public void Tray_meter_decides_the_value()
    {
        var snapshot = Snapshot(Percent(10, 50), Percent(90, 50, "week")) with { TrayMeterId = "week" };

        Assert.Equal("90", TrayDisplay.Describe(State(ToolId.Claude, snapshot), De, Now).Text);
    }

    [Fact]
    public void Corner_shows_over_pace() =>
        Assert.Equal(
            PaceDirection.Over,
            TrayDisplay.Describe(State(ToolId.Claude, Snapshot(Percent(60, 40))), De, Now).Pace);

    [Fact]
    public void Corner_shows_under_pace() =>
        Assert.Equal(
            PaceDirection.Under,
            TrayDisplay.Describe(State(ToolId.Claude, Snapshot(Percent(20, 40))), De, Now).Pace);

    [Fact]
    public void Without_data_the_text_is_a_dash_and_idle()
    {
        var model = TrayDisplay.Describe(State(ToolId.Claude, null, null), De, Now);

        Assert.Equal("–", model.Text);
        Assert.Equal(DangerLevel.Idle, model.Danger);
        Assert.False(model.ShowsWarning);
    }

    [Fact]
    public void Text_meter_has_no_number()
    {
        var snapshot = Snapshot(new ProviderMeter("text", "Unlimited", MeterKind.Text) { Text = "Unlimited" });

        Assert.Equal("–", TrayDisplay.Describe(State(ToolId.Claude, snapshot), De, Now).Text);
    }

    [Fact]
    public void Missing_credential_warns_and_stays_idle()
    {
        var state = State(ToolId.Claude, Snapshot(Percent(95, 40)), RefreshOutcomeKind.NeedsCredential);

        var model = TrayDisplay.Describe(state, De, Now);

        Assert.True(model.ShowsWarning);
        Assert.Equal(DangerLevel.Idle, model.Danger);
    }

    [Fact]
    public void Not_configured_warns() =>
        Assert.True(TrayDisplay.Describe(State(ToolId.Claude, null, null, configured: false), De, Now).ShowsWarning);

    [Fact]
    public void Tool_tip_names_tool_meter_and_value()
    {
        var model = TrayDisplay.Describe(State(ToolId.Codex, Snapshot(Percent(42, 50))), De, Now);

        Assert.Contains("Codex", model.ToolTip);
        Assert.Contains("5 Stunden", model.ToolTip);
        Assert.Contains("42 %", model.ToolTip);
    }

    [Fact]
    public void Tool_tip_without_data_shows_the_status()
    {
        var model = TrayDisplay.Describe(State(ToolId.Claude, null, RefreshOutcomeKind.NeedsCredential), De, Now);

        Assert.Contains("Anmeldung fehlt", model.ToolTip);
    }

    [Fact]
    public void Only_configured_tools_get_an_icon()
    {
        var states = States(
            State(ToolId.Codex, null, null, configured: false),
            State(ToolId.Claude, null, null));

        Assert.Equal([ToolId.Claude], TrayDisplay.VisibleTools(states));
    }

    [Fact]
    public void Tools_keep_a_fixed_order()
    {
        var states = States(State(ToolId.Codex, null, null), State(ToolId.Claude, null, null));

        Assert.Equal([ToolId.Claude, ToolId.Codex], TrayDisplay.VisibleTools(states));
    }

    [Fact]
    public void With_nothing_configured_the_first_tool_keeps_one_icon()
    {
        var states = States(
            State(ToolId.Codex, null, null, configured: false),
            State(ToolId.Claude, null, null, configured: false));

        Assert.Equal([ToolId.Claude], TrayDisplay.VisibleTools(states));
    }
}
