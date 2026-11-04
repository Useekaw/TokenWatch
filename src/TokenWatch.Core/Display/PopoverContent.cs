using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

public enum UsageBand
{
    Idle,
    Low,
    Moderate,
    High,
    Critical,
}

public sealed record TabContent(
    IReadOnlyList<MeterDisplay> Cards,
    IReadOnlyList<MeterDisplay> Rows,
    string? Hint);

public static class PopoverContent
{
    private const double ModerateFrom = 50;
    private const double HighFrom = 75;
    private const double CriticalFrom = 90;

    public static TabContent Describe(ProviderState state, DisplayOptions options, DateTimeOffset now)
    {
        var meters = state.Snapshot?.Meters ?? [];
        if (meters.Count == 0)
        {
            return new TabContent([], [], Hint(state, options, now));
        }

        var described = meters
            .Select(meter => (meter.Kind, Display: UsageDisplay.Describe(meter, options, now, state.IsConfigured)))
            .ToList();

        return new TabContent(
            described.Where(item => item.Kind == MeterKind.Percent).Select(item => item.Display).ToList(),
            described.Where(item => item.Kind != MeterKind.Percent).Select(item => item.Display).ToList(),
            null);
    }

    public static UsageBand BandOf(double? percent) => percent switch
    {
        null or <= 0 => UsageBand.Idle,
        < ModerateFrom => UsageBand.Low,
        < HighFrom => UsageBand.Moderate,
        < CriticalFrom => UsageBand.High,
        _ => UsageBand.Critical,
    };

    public static double BarFill(double? percent) => Math.Clamp(percent ?? 0, 0, 100) / 100;

    internal static string Hint(ProviderState state, DisplayOptions options, DateTimeOffset now)
    {
        var status = UsageDisplay.DescribeStatus(state, options, now);

        // An age says nothing about an empty tab.
        return status.Kind is StatusKind.Updated or StatusKind.Stale
            ? UiText.For(options.Language).NoDataYet
            : status.Text;
    }
}
