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

// The program icon is always there, so the app stays reachable without any number icon.
public sealed record AppIconModel(bool ShowsWarning, string ToolTip);

public static class TrayDisplay
{
    private const string NoValue = "–";
    private const double MaxShownPercent = 100;

    // For the readout, which has no program icon: one segment stays even without any sign-in.
    public static IReadOnlyList<ToolId> VisibleTools(IReadOnlyDictionary<ToolId, ProviderState> states)
    {
        var tools = states.Keys.Order().ToList();
        var configured = tools.Where(tool => states[tool].IsConfigured).ToList();

        return configured.Count > 0 ? configured : tools.Take(1).ToList();
    }

    // Number icons only for configured tools, none when switched off.
    public static IReadOnlyList<ToolId> NumberTools(IReadOnlyDictionary<ToolId, ProviderState> states, bool shown) =>
        shown ? states.Keys.Order().Where(tool => states[tool].IsConfigured).ToList() : [];

    // The warning moves onto the program icon when no number icon could show it, or when nothing is configured at all.
    public static AppIconModel AppIcon(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        DisplayOptions options,
        DateTimeOffset now,
        string version,
        bool numbersShown)
    {
        var text = UiText.For(options.Language);
        var models = states.Keys.Order().Select(tool => Describe(states[tool], options, now)).ToList();
        var anyConfigured = states.Values.Any(state => state.IsConfigured);
        var warning = !anyConfigured
            || (!numbersShown && models.Any(model => model.ShowsWarning && states[model.Tool].IsConfigured));

        var lines = models.Select(model => $"{model.Tool}: {(model.ShowsWarning ? text.CredentialMissing : Short(model.Text))}");
        return new AppIconModel(warning, string.Join('\n', [$"TokenWatch {version}", .. lines]));
    }

    private static string Short(string value) => value == NoValue ? NoValue : value + "%";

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
