using System.Globalization;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

public sealed record TrayIconModel(
    ToolId Tool,
    string Text,
    DangerLevel Danger,
    PaceDirection Pace,
    bool ShowsWarning,
    string ToolTip);

public static class TrayDisplay
{
    private const string NoValue = "–";
    private const double MaxShownPercent = 100;

    public static IReadOnlyList<ToolId> VisibleTools(IReadOnlyDictionary<ToolId, ProviderState> states)
    {
        var tools = states.Keys.Order().ToList();
        var configured = tools.Where(tool => states[tool].IsConfigured).ToList();

        // One icon stays, otherwise the app could not be reached or closed.
        return configured.Count > 0 ? configured : tools.Take(1).ToList();
    }

    public static TrayIconModel Describe(ProviderState state, DisplayOptions options, DateTimeOffset now)
    {
        var needsCredential = !state.IsConfigured || state.LastOutcome == RefreshOutcomeKind.NeedsCredential;
        var meter = UsageDisplay.SelectTrayMeter(state.Snapshot);
        var display = meter is null ? null : UsageDisplay.Describe(meter, options, now, !needsCredential);
        var percent = display?.UsedPercent;

        return new TrayIconModel(
            state.Id,
            percent is { } value ? Rounded(value) : NoValue,
            display?.Danger ?? DangerLevel.Idle,
            display?.Delta.Direction ?? PaceDirection.None,
            needsCredential,
            ToolTip(state, display, options, now));
    }

    private static string Rounded(double percent) =>
        Math.Round(Math.Min(percent, MaxShownPercent), MidpointRounding.AwayFromZero)
            .ToString("0", CultureInfo.InvariantCulture);

    private static string ToolTip(ProviderState state, MeterDisplay? display, DisplayOptions options, DateTimeOffset now)
    {
        var status = UsageDisplay.DescribeStatus(state, options, now).Text;
        return display is null
            ? $"{state.Id}\n{status}"
            : $"{state.Id}\n{display.Label}: {display.Value}\n{status}";
    }
}
