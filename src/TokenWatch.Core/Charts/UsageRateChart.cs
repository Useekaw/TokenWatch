using System.Globalization;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Charts;

public sealed record RateChart(IReadOnlyList<RatePoint> Points, double Axis, TimeSpan Span);

public static class UsageRateChart
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(5);

    private const double AxisStep = 5;
    private const int MinPoints = 2;
    private static readonly TimeSpan MinSpan = TimeSpan.FromSeconds(30);

    public static RateChart? Describe(IReadOnlyList<RatePoint> points, DateTimeOffset now)
    {
        // The file keeps old points until the next live one arrives, so the window is applied here.
        var visible = points.Where(point => point.At <= now && now - point.At <= Window).ToList();

        if (visible.Count < MinPoints || visible[^1].At - visible[0].At < MinSpan)
        {
            return null;
        }

        return new RateChart(visible, Axis(visible.Select(point => point.Deviation)), now - visible[0].At);
    }

    public static double Axis(IEnumerable<double> values)
    {
        var extreme = values.Select(Math.Abs).DefaultIfEmpty(0).Max();
        return Math.Max(AxisStep, Math.Ceiling(extreme / AxisStep) * AxisStep);
    }

    public static string UpperLabel(double axis) => $"+{axis.ToString("0", CultureInfo.InvariantCulture)}";

    public static string LowerLabel(double axis) => $"−{axis.ToString("0", CultureInfo.InvariantCulture)}";
}
