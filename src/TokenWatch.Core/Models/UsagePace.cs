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

    public static UsagePace? Calculate(double used, DateTimeOffset? resetAt, TimeSpan? window, DateTimeOffset now)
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

        var elapsed = length - remaining;
        var elapsedPercent = elapsed / length * 100;
        var eta = BurnEta(used, elapsed);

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

    private static TimeSpan? BurnEta(double used, TimeSpan elapsed)
    {
        if (elapsed <= MinElapsedForEta || used <= 0 || used >= 100)
        {
            return null;
        }

        return TimeSpan.FromSeconds((100 - used) / (used / elapsed.TotalSeconds));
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

    public static PaceDelta From(UsagePace? pace)
    {
        if (pace is null)
        {
            return new PaceDelta(PaceDirection.None, 0);
        }

        var over = -pace.BelowPace;
        var points = Math.Abs(over);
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
