using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class FakeUsageProviderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DisplayOptions De = new(Language.German, TimeZoneInfo.Utc);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly ThrowingHandler _handler = new();
    private readonly HttpClient _http;
    private readonly ProviderContext _context;

    public FakeUsageProviderTests()
    {
        _http = new HttpClient(_handler);
        _context = new ProviderContext(_http, new StoragePaths("/nowhere"), _clock);
    }

    public void Dispose() => _http.Dispose();

    private Task<RefreshOutcome> Refresh(IUsageProvider provider, ProviderUsageSnapshot? previous = null) =>
        provider.RefreshAsync(_context, previous, CancellationToken.None);

    [Theory]
    [InlineData(ToolId.Claude)]
    [InlineData(ToolId.Codex)]
    public async Task Delivers_values_without_network(ToolId tool)
    {
        var provider = new FakeUsageProvider(tool);

        var outcome = await Refresh(provider);

        Assert.True(provider.IsConfigured(_context));
        Assert.Equal(tool, provider.Id);
        Assert.Equal(RefreshOutcomeKind.Changed, outcome.Kind);
        Assert.NotEmpty(outcome.Snapshot!.Meters);
        Assert.Equal(0, _handler.Calls);
    }

    [Fact]
    public async Task Claude_shows_every_danger_level_above_idle()
    {
        var outcome = await Refresh(new FakeUsageProvider(ToolId.Claude));

        var levels = outcome.Snapshot!.Meters.Select(meter => UsageDisplay.Describe(meter, De, Now).Danger);

        Assert.Equal([DangerLevel.Caution, DangerLevel.Normal, DangerLevel.Normal, DangerLevel.Alert], levels);
    }

    [Fact]
    public async Task Codex_has_meters_that_are_no_cards()
    {
        var outcome = await Refresh(new FakeUsageProvider(ToolId.Codex));

        var content = PopoverContent.Describe(
            new ProviderState(ToolId.Codex, outcome.Snapshot, outcome.Kind, null, Now, null, true), De, Now);

        Assert.NotEmpty(content.Cards);
        Assert.NotEmpty(content.Rows);
    }

    [Fact]
    public async Task Stays_unchanged_while_the_values_are_valid()
    {
        var provider = new FakeUsageProvider(ToolId.Claude);
        var first = await Refresh(provider);

        _clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(RefreshOutcomeKind.Unchanged, (await Refresh(provider, first.Snapshot)).Kind);
    }

    [Fact]
    public async Task Fresh_values_follow_an_expired_reset()
    {
        var provider = new FakeUsageProvider(ToolId.Claude);
        var first = await Refresh(provider);

        _clock.Advance(TimeSpan.FromHours(6));

        Assert.Equal(RefreshOutcomeKind.Changed, (await Refresh(provider, first.Snapshot)).Kind);
    }

    [Fact]
    public async Task Signed_out_needs_a_credential()
    {
        var outcome = await Refresh(new FakeUsageProvider(ToolId.Claude, FakeScenario.SignedOut));

        Assert.Equal(RefreshOutcomeKind.NeedsCredential, outcome.Kind);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("The fake provider must not use the network");
        }
    }

    [Fact]
    public async Task Rising_scenario_climbs_past_70_and_90_and_stops_below_the_limit()
    {
        var provider = new FakeUsageProvider(ToolId.Claude, FakeScenario.Rising);
        var values = new List<double>();
        ProviderUsageSnapshot? previous = null;

        for (var minute = 0; minute <= 10; minute += 2)
        {
            var outcome = await Refresh(provider, previous);
            previous = outcome.Snapshot ?? previous;
            values.Add(previous!.Meters.Single(meter => meter.Id == previous.TrayMeterId).Used!.Value);
            _clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.True(values[0] < 70);
        Assert.Contains(values, value => value is >= 70 and < 90);
        Assert.Contains(values, value => value >= 90);
        Assert.True(values.Max() < 100);
        Assert.Equal(values.Order(), values);
    }

    [Fact]
    public async Task Switch_scenario_suggests_codex_over_claude()
    {
        var claude = await Refresh(new FakeUsageProvider(ToolId.Claude, FakeScenario.Switch));
        var codex = await Refresh(new FakeUsageProvider(ToolId.Codex, FakeScenario.Switch));
        var now = _clock.GetUtcNow();
        var states = new Dictionary<ToolId, ProviderState>
        {
            [ToolId.Claude] = new(ToolId.Claude, claude.Snapshot, claude.Kind, null, now, null, true),
            [ToolId.Codex] = new(ToolId.Codex, codex.Snapshot, codex.Kind, null, now, null, true),
        };

        var hint = BestTool.Recommend(states, now);

        Assert.Equal(new ToolRecommendation(RecommendationKind.Switch, ToolId.Claude, ToolId.Codex, FromBlocked: false), hint);
    }

    [Fact]
    public async Task Normal_scenario_gives_no_hint()
    {
        var claude = await Refresh(new FakeUsageProvider(ToolId.Claude));
        var codex = await Refresh(new FakeUsageProvider(ToolId.Codex));
        var now = _clock.GetUtcNow();
        var states = new Dictionary<ToolId, ProviderState>
        {
            [ToolId.Claude] = new(ToolId.Claude, claude.Snapshot, claude.Kind, null, now, null, true),
            [ToolId.Codex] = new(ToolId.Codex, codex.Snapshot, codex.Kind, null, now, null, true),
        };

        Assert.Null(BestTool.Recommend(states, now));
    }
}
