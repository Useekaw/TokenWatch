using System.Globalization;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Display;

public enum ReadoutTextSize
{
    Small,
    Normal,
    Large,
}

// Where the docked readout sits: right of the app icons by the notification area, or left after the widgets button.
public enum ReadoutSide
{
    Right,
    Left,
}

// How the colour of a segment is chosen, the app maps it to brushes for the taskbar theme.
public enum ReadoutTone
{
    Text,
    Idle,
    Caution,
    Alert,
}

// Four switches instead of the six modes of the design. "5h" is the tray meter, "week" the week slot;
// pace and time left go with every window shown.
public sealed record ReadoutOptions(
    bool FiveHour = true,
    bool Week = false,
    bool Pace = true,
    bool TimeLeft = false,
    bool ShowRemaining = false)
{
    public static ReadoutOptions From(AppSettings settings) => new(
        settings.ReadoutFiveHour,
        settings.ReadoutWeek,
        settings.ReadoutPace,
        settings.ReadoutTimeLeft,
        settings.ReadoutShowRemaining);
}

// One window: its value, the pace deviation and the time until its reset, each only when switched on.
public sealed record ReadoutValue(
    string Value,
    string? Pace,
    PaceDirection Direction,
    string? TimeLeft,
    DangerLevel Danger);

// Without values the segment shows only the logo, it stays clickable.
public sealed record ReadoutSegment(ToolId Tool, IReadOnlyList<ReadoutValue> Values)
{
    public DangerLevel Danger => Values.Count == 0 ? DangerLevel.Idle : Values.Max(value => value.Danger);
}

public sealed record ReadoutModel(IReadOnlyList<ReadoutSegment> Segments, int Overflow);

public static class ReadoutDisplay
{
    public const int MaxSegments = 8;

    private const string NoValue = "—";
    private const double Full = 100;

    // The design gives a window from 10080 minutes on the place of the week.
    private static readonly TimeSpan WeekSlot = TimeSpan.FromDays(7);

    public static ReadoutModel Describe(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        ReadoutOptions options,
        DisplayOptions display,
        DateTimeOffset now,
        Func<ToolId, bool>? hidden = null) =>
        Limit(TrayDisplay.VisibleTools(states)
            .Where(tool => hidden?.Invoke(tool) != true)
            .Select(tool => Segment(states[tool], options, display, now))
            .ToList());

    public static ReadoutModel Limit(IReadOnlyList<ReadoutSegment> segments) =>
        new(segments.Take(MaxSegments).ToList(), Math.Max(0, segments.Count - MaxSegments));

    public static ReadoutTone ToneOf(DangerLevel danger, bool monochrome) =>
        monochrome
            ? ReadoutTone.Text
            : danger switch
            {
                DangerLevel.Idle => ReadoutTone.Idle,
                DangerLevel.Caution => ReadoutTone.Caution,
                DangerLevel.Alert => ReadoutTone.Alert,
                _ => ReadoutTone.Text,
            };

    // Shorter than the popover: the taskbar has room for a few letters only.
    public static string ShortDuration(TimeSpan value, Language language)
    {
        if (value < TimeSpan.FromMinutes(1))
        {
            return "<1m";
        }

        var day = language == Language.English ? "d" : "T";
        if (value.Days > 0)
        {
            return value.Hours > 0 ? $"{value.Days}{day} {value.Hours}h" : $"{value.Days}{day}";
        }

        if (value.Hours > 0)
        {
            return value.Minutes > 0 ? $"{value.Hours}h {value.Minutes}m" : $"{value.Hours}h";
        }

        return $"{value.Minutes}m";
    }

    private static ReadoutSegment Segment(ProviderState state, ReadoutOptions options, DisplayOptions display, DateTimeOffset now)
    {
        if (!options.FiveHour && !options.Week)
        {
            return new ReadoutSegment(state.Id, []);
        }

        var configured = state.IsConfigured && state.LastOutcome != RefreshOutcomeKind.NeedsCredential;
        var windows = Windows(state.Snapshot, options);
        if (windows.Count == 0)
        {
            return new ReadoutSegment(state.Id, [new ReadoutValue(NoValue, null, PaceDirection.None, null, DangerLevel.Idle)]);
        }

        return new ReadoutSegment(
            state.Id,
            windows.Select(meter => Window(meter, options, display, now, configured)).ToList());
    }

    // With 5h on, the week shows only when it is another meter, so nothing doubles. With 5h off it falls back
    // to the tray meter, a tool without a week (Codex, Copilot) would show nothing otherwise.
    private static List<ProviderMeter> Windows(ProviderUsageSnapshot? snapshot, ReadoutOptions options)
    {
        var shortMeter = UsageDisplay.SelectTrayMeter(snapshot);
        var weekMeter = WeekMeter(snapshot);
        var windows = new List<ProviderMeter>();

        if (options.FiveHour && shortMeter is not null)
        {
            windows.Add(shortMeter);
        }

        var week = options.FiveHour ? (weekMeter != shortMeter ? weekMeter : null) : weekMeter ?? shortMeter;
        if (options.Week && week is not null)
        {
            windows.Add(week);
        }

        return windows;
    }

    private static ReadoutValue Window(
        ProviderMeter meter,
        ReadoutOptions options,
        DisplayOptions display,
        DateTimeOffset now,
        bool configured)
    {
        var shown = UsageDisplay.Describe(meter, display, now, configured);
        var pace = options.Pace && shown.Delta.Arrow is { } arrow ? $"{arrow}{Rounded(shown.Delta.Points)}" : null;
        var value = Value(meter, options, display, now);

        // At the limit the value already is the time left.
        var left = options.TimeLeft && TimeLeft(meter, display, now) is var time && time != NoValue && time != value ? time : null;

        return new ReadoutValue(value, pace, shown.Delta.Direction, left, shown.Danger);
    }

    private static ProviderMeter? WeekMeter(ProviderUsageSnapshot? snapshot) =>
        snapshot?.Meters
            .Where(meter => meter.Kind == MeterKind.Percent && meter.WindowLength >= WeekSlot)
            .OrderBy(meter => meter.WindowLength)
            .FirstOrDefault();

    private static string Value(ProviderMeter meter, ReadoutOptions options, DisplayOptions display, DateTimeOffset now)
    {
        if (meter.UsedPercent is not { } used)
        {
            return meter.Kind == MeterKind.Text ? meter.Text ?? NoValue : NoValue;
        }

        // At the limit the time until it frees up says more than 100 %.
        if (display.ShowRemainingAtLimit && !meter.ContinuesPastLimit && used >= Full && meter.ResetAt > now)
        {
            return ShortDuration(meter.ResetAt.Value - now, display.Language);
        }

        return $"{Rounded(options.ShowRemaining ? Math.Max(0, Full - used) : used)}%";
    }

    private static string TimeLeft(ProviderMeter meter, DisplayOptions display, DateTimeOffset now) =>
        meter.ResetAt is { } reset && reset > now ? ShortDuration(reset - now, display.Language) : NoValue;

    private static string Rounded(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
}
