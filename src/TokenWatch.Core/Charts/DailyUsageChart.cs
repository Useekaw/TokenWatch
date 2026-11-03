using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Charts;

public enum DailyChartMode
{
    Trend,
    Grid,
}

public sealed record TrendBar(DateOnly Date, double Usage, UsageBand Band, double? Average, bool IsToday);

public sealed record TrendChart(IReadOnlyList<TrendBar> Bars, double Scale);

public sealed record GridCell(DateOnly Date, int Column, int Row, int Level, double Usage);

public sealed record GridChart(int Columns, IReadOnlyList<GridCell> Cells);

public static class DailyUsageChart
{
    public const int DefaultRange = 7;
    public const int MaxLevel = 4;

    // A day can exceed 100 % when several windows fill up, so days get wider bands than meters.
    private const double ModerateFrom = 50;
    private const double HighFrom = 100;
    private const double CriticalFrom = 150;
    private const double MinScale = 100;
    private const double ScaleStep = 50;
    private const int AverageDays = 7;
    private const int DaysPerWeek = 7;

    private static readonly int[] Ranges = [7, 30, 90];

    public static int NormalizeRange(int days) => Ranges.Contains(days) ? days : DefaultRange;

    public static int NextRange(int days) => Ranges[(Array.IndexOf(Ranges, NormalizeRange(days)) + 1) % Ranges.Length];

    public static UsageBand BandOf(double usage) => usage switch
    {
        <= 0 => UsageBand.Idle,
        < ModerateFrom => UsageBand.Low,
        < HighFrom => UsageBand.Moderate,
        < CriticalFrom => UsageBand.High,
        _ => UsageBand.Critical,
    };

    public static double Scale(double max) => Math.Max(MinScale, Math.Ceiling(max / ScaleStep) * ScaleStep);

    public static double? TodayUsage(IReadOnlyList<DailyUsageEntry> days, DateOnly today) =>
        days.LastOrDefault(day => day.Date == today)?.TotalUsage;

    public static bool HasData(IReadOnlyList<DailyUsageEntry> days, DateOnly today, int range) =>
        days.Any(day => day.Date > today.AddDays(-range) && day.Date <= today && day.TotalUsage > 0);

    public static TrendChart Trend(IReadOnlyList<DailyUsageEntry> days, DateOnly today, int range)
    {
        var usage = ByDate(days);
        DateOnly? first = days.Count > 0 ? days.Min(day => day.Date) : null;

        var bars = Dates(today, range)
            .Select(date =>
            {
                var value = usage.GetValueOrDefault(date);
                return new TrendBar(date, value, BandOf(value), Average(usage, first, date), date == today);
            })
            .ToList();

        return new TrendChart(bars, Scale(bars.Max(bar => bar.Usage)));
    }

    public static GridChart Grid(
        IReadOnlyList<DailyUsageEntry> days,
        DateOnly today,
        int range,
        DayOfWeek weekStart = DayOfWeek.Monday)
    {
        var usage = ByDate(days);
        var dates = Dates(today, range).ToList();
        var levels = Levels(dates.Select(date => usage.GetValueOrDefault(date)).ToList());
        var origin = dates[0].AddDays(-(((int)dates[0].DayOfWeek - (int)weekStart + DaysPerWeek) % DaysPerWeek));

        var cells = dates
            .Select((date, index) =>
            {
                var offset = date.DayNumber - origin.DayNumber;
                return new GridCell(date, offset / DaysPerWeek, offset % DaysPerWeek, levels[index], usage.GetValueOrDefault(date));
            })
            .ToList();

        return new GridChart(cells[^1].Column + 1, cells);
    }

    // Rank among active days, so a few heavy days do not flatten the rest. Ties take the highest rank.
    public static IReadOnlyList<int> Levels(IReadOnlyList<double> usage)
    {
        var active = usage.Where(value => value > 0).Order().ToList();

        return usage
            .Select(value =>
            {
                if (value <= 0)
                {
                    return 0;
                }

                var rank = active.Count(other => other <= value);
                return (int)Math.Ceiling((double)MaxLevel * rank / active.Count);
            })
            .ToList();
    }

    private static Dictionary<DateOnly, double> ByDate(IReadOnlyList<DailyUsageEntry> days) =>
        days.GroupBy(day => day.Date).ToDictionary(group => group.Key, group => group.Last().TotalUsage);

    private static IEnumerable<DateOnly> Dates(DateOnly today, int range) =>
        Enumerable.Range(0, range).Select(index => today.AddDays(index - range + 1));

    private static double? Average(Dictionary<DateOnly, double> usage, DateOnly? first, DateOnly date)
    {
        if (first is not { } start || date < start)
        {
            return null;
        }

        var from = date.AddDays(1 - AverageDays);
        if (from < start)
        {
            from = start;
        }

        var count = date.DayNumber - from.DayNumber + 1;
        var sum = Enumerable.Range(0, count).Sum(index => usage.GetValueOrDefault(from.AddDays(index)));
        return sum / count;
    }
}
