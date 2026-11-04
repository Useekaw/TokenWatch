namespace TokenWatch.Core.Models;

public sealed record UsagePace(
    double UsedPercent,
    double ElapsedPercent,
    double? Projected,
    double? Low,
    double? High,
    double? Headroom,
    bool OnTrack,
    TimeSpan? BurnRateEta)
{
    public double BelowPace => ElapsedPercent - UsedPercent;
}

public static class PaceCalculator
{
    private const double MinUsedForForecast = 5;
    private const double MinElapsedForForecast = 2;
    private const double BandFactor = 0.2;
    private static readonly TimeSpan MinElapsedForEta = TimeSpan.FromSeconds(60);

    public static UsagePace? Calculate(
        double used,
        DateTimeOffset? resetAt,
        TimeSpan? window,
        DateTimeOffset now,
        WorkWeek? week = null)
    {
        if (Measure(resetAt, window, now, week) is not (var elapsed, var length))
        {
            return null;
        }

        var elapsedPercent = elapsed / length * 100;
        var eta = BurnEta(used, elapsed);
        if (eta is { } work && week is not null && week.AppliesTo(window!.Value))
        {
            // The work time left becomes calendar time, the danger rules compare it with the reset.
            eta = week.After(now, work) is { } at ? at - now : null;
        }

        if (used < MinUsedForForecast || elapsedPercent < MinElapsedForForecast)
        {
            return new UsagePace(used, elapsedPercent, null, null, null, null, OnTrack: true, eta);
        }

        var projected = used / (elapsedPercent / 100);
        var band = projected * BandFactor * (1 - elapsedPercent / 100);
        double? headroom = projected < 100 ? 100 / projected : null;

        return new UsagePace(
            used,
            elapsedPercent,
            projected,
            Math.Max(0, projected - band),
            projected + band,
            headroom,
            OnTrack: used <= elapsedPercent,
            eta);
    }

    public static double? ElapsedPercent(DateTimeOffset? resetAt, TimeSpan? window, DateTimeOffset now, WorkWeek? week = null) =>
        Measure(resetAt, window, now, week) is (var elapsed, var length) ? elapsed / length * 100 : null;

    // Elapsed and total time of the window. With work days only those count, from a week on.
    private static (TimeSpan Elapsed, TimeSpan Length)? Measure(
        DateTimeOffset? resetAt,
        TimeSpan? window,
        DateTimeOffset now,
        WorkWeek? week)
    {
        if (resetAt is not { } reset || window is not { } length || length <= TimeSpan.Zero)
        {
            return null;
        }

        var remaining = reset - now;
        if (remaining <= TimeSpan.Zero || remaining > length)
        {
            return null;
        }

        if (week is null || !week.AppliesTo(length))
        {
            return (length - remaining, length);
        }

        var start = reset - length;
        var work = week.WorkTime(start, reset);
        return work > TimeSpan.Zero ? (week.WorkTime(start, now), work) : null;
    }

    private static TimeSpan? BurnEta(double used, TimeSpan elapsed)
    {
        if (elapsed <= MinElapsedForEta || used <= 0 || used >= 100)
        {
            return null;
        }

        var seconds = (100 - used) / (used / elapsed.TotalSeconds);
        return seconds < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(seconds) : null;
    }
}

public enum PaceDirection
{
    None,
    Over,
    Under,
}

public sealed record PaceDelta(PaceDirection Direction, double Points)
{
    private const double MinPoints = 1;
    private const int PointDigits = 9;

    public static PaceDelta From(UsagePace? pace)
    {
        if (pace is null)
        {
            return new PaceDelta(PaceDirection.None, 0);
        }

        var over = -pace.BelowPace;
        // Elapsed percent comes from a division, so exactly one point can land just below 1.
        var points = Math.Round(Math.Abs(over), PointDigits);
        if (points < MinPoints)
        {
            return new PaceDelta(PaceDirection.None, points);
        }

        return new PaceDelta(over > 0 ? PaceDirection.Over : PaceDirection.Under, points);
    }

    public string? Arrow => Direction switch
    {
        PaceDirection.Over => "▲",
        PaceDirection.Under => "▼",
        _ => null,
    };
}
