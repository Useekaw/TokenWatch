using System.Globalization;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Display;

// The six modes from the design, section tray and readout. "5h" is the tray meter, "week" the week slot.
public enum ReadoutMode
{
    FiveHour,
    FiveHourPace,
    TimeLeft,
    FiveHourTime,
    Week,
    FiveHourWeek,
}

public enum ReadoutTextSize
{
    Small,
    Normal,
    Large,
}

// How the colour of a segment is chosen, the app maps it to brushes for the taskbar theme.
public enum ReadoutTone
{
    Text,
    Idle,
    Caution,
    Alert,
}

public sealed record ReadoutOptions(
    ReadoutMode Mode = ReadoutMode.FiveHourPace,
    bool Compact = false,
    bool UltraCompact = false,
    bool ShowRemaining = false)
{
    public static ReadoutOptions From(AppSettings settings) => new(
        settings.ReadoutMode,
        settings.ReadoutCompact,
        settings.ReadoutUltraCompact,
        settings.ReadoutShowRemaining);
}

public sealed record ReadoutSegment(
    ToolId Tool,
    string Label,
    string Value,
    string? Second,
    DangerLevel Danger,
    PaceDirection Pace);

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

    public static string LabelOf(ToolId tool) => tool switch
    {
        ToolId.Claude => "CLA",
        ToolId.Codex => "COD",
        ToolId.Copilot => "COP",
        _ => tool.ToString().ToUpperInvariant()[..3],
    };

    private static ReadoutSegment Segment(ProviderState state, ReadoutOptions options, DisplayOptions display, DateTimeOffset now)
    {
        var configured = state.IsConfigured && state.LastOutcome != RefreshOutcomeKind.NeedsCredential;
        var shortMeter = UsageDisplay.SelectTrayMeter(state.Snapshot);
        var weekMeter = WeekMeter(state.Snapshot);
        var main = options.Mode == ReadoutMode.Week ? weekMeter ?? shortMeter : shortMeter;

        if (main is null)
        {
            return new ReadoutSegment(state.Id, LabelOf(state.Id), NoValue, null, DangerLevel.Idle, PaceDirection.None);
        }

        var shown = UsageDisplay.Describe(main, display, now, configured);
        var value = options.Mode == ReadoutMode.TimeLeft
            ? TimeLeft(main, display, now)
            : Value(main, options, display, now);

        string? second = options.Mode switch
        {
            ReadoutMode.FiveHourPace when shown.Delta.Arrow is { } arrow =>
                $"{arrow}{Rounded(shown.Delta.Points)}",
            ReadoutMode.FiveHourTime => TimeLeft(main, display, now) is var left && left != NoValue ? left : null,
            ReadoutMode.FiveHourWeek when weekMeter is not null && weekMeter != shortMeter =>
                Value(weekMeter, options, display, now),
            _ => null,
        };

        return new ReadoutSegment(
            state.Id,
            LabelOf(state.Id),
            value,
            options.Compact || options.UltraCompact ? null : second,
            shown.Danger,
            shown.Delta.Direction);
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
