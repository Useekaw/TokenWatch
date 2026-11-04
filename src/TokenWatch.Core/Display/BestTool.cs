using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

public enum RecommendationKind
{
    Switch,
    AllTight,
}

public sealed record ToolRecommendation(RecommendationKind Kind, ToolId? From, ToolId? To, bool FromBlocked);

// Air is the time left until the limit, null means no limit in sight.
public sealed record ToolAssessment(
    ToolId Tool,
    bool Available,
    bool Blocked,
    bool Endangered,
    bool Healthy,
    bool LowConfidence,
    TimeSpan? Air);

// Which tool to use next. Symmetric: there is no current tool, any endangered one can suggest a switch.
public static class BestTool
{
    private const double BlockedFrom = 100;

    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan EndangeredEta = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan HealthyAir = TimeSpan.FromMinutes(90);
    private static readonly TimeSpan MoreAir = TimeSpan.FromMinutes(30);

    public static ToolAssessment Assess(ProviderState state, DateTimeOffset now, WorkWeek? week = null)
    {
        var meter = UsageDisplay.SelectTrayMeter(state.Snapshot);
        var updated = state.LastUpdated ?? state.Snapshot?.RefreshedAt;
        if (!state.IsConfigured
            || state.LastOutcome == RefreshOutcomeKind.NeedsCredential
            || meter?.UsedPercent is not { } used
            || updated is not { } at
            || now - at > MaxAge)
        {
            return new ToolAssessment(state.Id, false, false, false, false, false, null);
        }

        if (used >= BlockedFrom)
        {
            return new ToolAssessment(state.Id, true, true, true, false, false, TimeSpan.Zero);
        }

        var pace = PaceCalculator.Calculate(used, meter.ResetAt, meter.WindowLength, now, week);
        var eta = Whole(pace?.BurnRateEta);
        var untilReset = meter.ResetAt is { } reset && reset > now ? reset - now : (TimeSpan?)null;
        var air = eta ?? untilReset;

        var endangered = eta is { } limitIn && untilReset is { } resetIn && limitIn < resetIn && limitIn < EndangeredEta;
        var healthy = !endangered && (pace is { BelowPace: >= 0 } || air is null || air >= HealthyAir);

        return new ToolAssessment(state.Id, true, false, endangered, healthy, endangered && pace?.Projected is null, air);
    }

    public static ToolRecommendation? Recommend(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        DateTimeOffset now,
        WorkWeek? week = null)
    {
        var available = states.Values
            .OrderBy(state => state.Id)
            .Select(state => Assess(state, now, week))
            .Where(assessment => assessment.Available)
            .ToList();
        var triggers = available.Where(assessment => assessment.Endangered && !assessment.LowConfidence).ToList();

        if (available.Count < 2 || triggers.Count == 0)
        {
            return null;
        }

        if (available.All(assessment => assessment.Endangered))
        {
            return new ToolRecommendation(RecommendationKind.AllTight, null, null, false);
        }

        // The tightest tool speaks first, the target with the most air wins, ties keep the tool order.
        var switches =
            from source in triggers.OrderBy(assessment => assessment.Air)
            from target in available.OrderByDescending(assessment => assessment.Air ?? TimeSpan.MaxValue)
            where target.Tool != source.Tool && Fits(source, target)
            select new ToolRecommendation(RecommendationKind.Switch, source.Tool, target.Tool, source.Blocked);

        return switches.FirstOrDefault();
    }

    private static bool Fits(ToolAssessment source, ToolAssessment target) =>
        source.Blocked
            ? target.Healthy
            : target.Air is not { } air || air >= source.Air!.Value + MoreAir;

    // The ETA comes from a division, so exactly 30 min can land a hair below.
    private static TimeSpan? Whole(TimeSpan? value) =>
        value is { } span ? TimeSpan.FromMilliseconds(Math.Round(span.TotalMilliseconds)) : null;
}
