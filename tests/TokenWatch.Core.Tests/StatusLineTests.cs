using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class StatusLineTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);
    private static readonly DisplayOptions En = new(Language.English, TimeZoneInfo.Utc);
    private static readonly ProviderUsageSnapshot Snapshot = new("Plan", [], Now.AddMinutes(-5), null);

    private static ProviderState State(
        ProviderUsageSnapshot? snapshot = null,
        RefreshOutcomeKind? outcome = null,
        string? message = null,
        DateTimeOffset? lastUpdated = null,
        DateTimeOffset? retryAt = null,
        bool isConfigured = true) =>
        new(ToolId.Claude, snapshot, outcome, message, lastUpdated, retryAt, isConfigured);

    [Fact]
    public void Credential_message_comes_first()
    {
        var state = State(Snapshot, RefreshOutcomeKind.NeedsCredential, "Sitzung abgelaufen", Now, Now.AddHours(1));

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.Credential, line.Kind);
        Assert.Equal("Sitzung abgelaufen", line.Text);
    }

    [Fact]
    public void Credential_without_message_uses_own_text()
    {
        var state = State(outcome: RefreshOutcomeKind.NeedsCredential);

        Assert.Equal("Anmeldung fehlt", UsageDisplay.DescribeStatus(state, De, Now).Text);
        Assert.Equal("Sign-in required", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Rate_limit_shows_clock_before_age_rules()
    {
        var state = State(Snapshot, RefreshOutcomeKind.RateLimited, lastUpdated: Now.AddHours(-1), retryAt: Now.AddMinutes(5));

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.RateLimited, line.Kind);
        Assert.Equal("Rate-Limit bis 12:05", line.Text);
        Assert.Equal("Rate limited until 12:05 PM", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Rate_limit_without_future_time_has_no_clock()
    {
        var state = State(Snapshot, RefreshOutcomeKind.RateLimited, lastUpdated: Now, retryAt: Now);

        Assert.Equal("Rate-Limit aktiv", UsageDisplay.DescribeStatus(state, De, Now).Text);
        Assert.Equal("Rate limited", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Stale_from_16_minutes()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Unchanged, lastUpdated: Now.AddMinutes(-16));

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.Stale, line.Kind);
        Assert.Equal("Keine neuen Daten seit 16 Min.", line.Text);
        Assert.Equal("No new data for 16m", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Not_stale_just_below_16_minutes()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Unchanged, lastUpdated: Now.AddMinutes(-16).AddSeconds(1));

        Assert.Equal(StatusKind.Updated, UsageDisplay.DescribeStatus(state, De, Now).Kind);
    }

    [Fact]
    public void Failed_refresh_with_data_shows_age()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Failed, "Fehler", Now.AddMinutes(-5));

        Assert.Equal(StatusKind.Updated, UsageDisplay.DescribeStatus(state, De, Now).Kind);
    }

    [Fact]
    public void Updated_shows_age()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Changed, lastUpdated: Now.AddMinutes(-5));

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.Updated, line.Kind);
        Assert.Equal("Stand vor 5 Min.", line.Text);
        Assert.Equal("Refreshed 5m ago", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Updated_just_now()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Changed, lastUpdated: Now);

        Assert.Equal("Stand gerade eben", UsageDisplay.DescribeStatus(state, De, Now).Text);
        Assert.Equal("Refreshed just now", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Update_time_in_the_future_counts_as_just_now()
    {
        var state = State(Snapshot, RefreshOutcomeKind.Changed, lastUpdated: Now.AddMinutes(5));

        Assert.Equal("Stand gerade eben", UsageDisplay.DescribeStatus(state, De, Now).Text);
    }

    [Fact]
    public void Age_falls_back_to_snapshot_time()
    {
        var state = State(Snapshot);

        Assert.Equal("Stand vor 5 Min.", UsageDisplay.DescribeStatus(state, De, Now).Text);
    }

    [Fact]
    public void Without_data_not_configured_comes_first()
    {
        var state = State(message: "Fehler", isConfigured: false);

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.NotConfigured, line.Kind);
        Assert.Equal("Nichts eingerichtet", line.Text);
        Assert.Equal("Nothing set up", UsageDisplay.DescribeStatus(state, En, Now).Text);
    }

    [Fact]
    public void Without_data_error_message_comes_second()
    {
        var state = State(outcome: RefreshOutcomeKind.Failed, message: "HTTP 500");

        var line = UsageDisplay.DescribeStatus(state, De, Now);

        Assert.Equal(StatusKind.Error, line.Kind);
        Assert.Equal("HTTP 500", line.Text);
    }

    [Fact]
    public void Without_data_or_error_waits()
    {
        var line = UsageDisplay.DescribeStatus(State(), De, Now);

        Assert.Equal(StatusKind.Waiting, line.Kind);
        Assert.Equal("Noch keine Daten", line.Text);
        Assert.Equal("No data yet", UsageDisplay.DescribeStatus(State(), En, Now).Text);
    }
}
