using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

public sealed record OverviewWindow(string Id, string Label, string Value, double? UsedPercent);

// Status and NeedsSignIn match the tray icon, so the dot and the icon never disagree.
public sealed record ProviderCard(
    ToolId Tool,
    string Mark,
    string Name,
    string? Plan,
    DangerLevel Status,
    bool NeedsSignIn,
    IReadOnlyList<OverviewWindow> Windows,
    string? ResetLine,
    string? Detail,
    string? Hint);

public sealed record OverviewModel(string? Recommendation, IReadOnlyList<ProviderCard> Cards);

// The overview tab: one card per tool and the best-tool hint. It works over whatever tools are present.
public static class OverviewContent
{
    private const string DetailSeparator = " · ";

    public static OverviewModel Describe(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        DisplayOptions options,
        DateTimeOffset now)
    {
        var cards = states.Keys.Order().Select(tool => Card(states[tool], options, now)).ToList();
        return new OverviewModel(Recommendation(states, options, now), cards);
    }

    private static ProviderCard Card(ProviderState state, DisplayOptions options, DateTimeOffset now)
    {
        var tray = TrayDisplay.Describe(state, options, now);
        var meters = state.Snapshot?.Meters ?? [];
        var name = state.Id.ToString();

        // Old values next to a missing sign-in would look current, the hint says what is wrong.
        if (meters.Count == 0 || tray.ShowsWarning)
        {
            return new ProviderCard(
                state.Id, MarkOf(state.Id), name, state.Snapshot?.Plan, tray.Danger, tray.ShowsWarning, [], null, null,
                meters.Count == 0 ? PopoverContent.Hint(state, options, now) : UsageDisplay.DescribeStatus(state, options, now).Text);
        }

        var described = meters
            .Select(meter => (meter.Kind, Display: UsageDisplay.Describe(meter, options, now, state.IsConfigured)))
            .ToList();
        var windows = described
            .Where(item => item.Kind == MeterKind.Percent)
            .Select(item => new OverviewWindow(item.Display.Id, item.Display.Label, item.Display.Value, item.Display.UsedPercent))
            .ToList();
        var others = described
            .Where(item => item.Kind != MeterKind.Percent)
            .Select(item => $"{item.Display.Label} {item.Display.SecondaryText ?? item.Display.Value}")
            .ToList();

        var trayMeter = UsageDisplay.SelectTrayMeter(state.Snapshot);
        var resetLine = described.FirstOrDefault(item => item.Display.Id == trayMeter?.Id).Display?.ResetLine;

        return new ProviderCard(
            state.Id,
            MarkOf(state.Id),
            name,
            state.Snapshot?.Plan,
            tray.Danger,
            tray.ShowsWarning,
            windows,
            resetLine,
            others.Count == 0 ? null : string.Join(DetailSeparator, others),
            null);
    }

    // All three names start with C, one letter would not tell them apart.
    public static string MarkOf(ToolId tool) => tool switch
    {
        ToolId.Claude => "Cl",
        ToolId.Codex => "Cx",
        ToolId.Copilot => "Cp",
        _ => tool.ToString()[..2],
    };

    private static string? Recommendation(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        DisplayOptions options,
        DateTimeOffset now)
    {
        var text = UiText.For(options.Language);

        return BestTool.Recommend(states, now) switch
        {
            { Kind: RecommendationKind.Switch, From: { } from, To: { } to, FromBlocked: true } =>
                text.SwitchFromBlocked(from.ToString(), to.ToString()),
            { Kind: RecommendationKind.Switch, From: { } from, To: { } to } =>
                text.SwitchFromTight(from.ToString(), to.ToString()),
            { Kind: RecommendationKind.AllTight } =>
                states.Values.Count(state => BestTool.Assess(state, now).Available) == 2 ? text.BothTight : text.AllTight,
            _ => null,
        };
    }
}
