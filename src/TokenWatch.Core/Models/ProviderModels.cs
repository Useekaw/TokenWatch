using System.Text.Json.Serialization;

namespace TokenWatch.Core.Models;

public enum ToolId
{
    Claude,
    Codex,
    Copilot,
}

public enum MeterKind
{
    Percent,
    Count,
    Money,
    Text,
}

public enum RefreshOutcomeKind
{
    Changed,
    Unchanged,
    Failed,
    RateLimited,
    NeedsCredential,
}

public sealed record ProviderMeter(string Id, string Label, MeterKind Kind)
{
    public double? Used { get; init; }
    public double? Limit { get; init; }
    public DateTimeOffset? ResetAt { get; init; }
    public TimeSpan? WindowLength { get; init; }
    public string? Text { get; init; }
    public string? Unit { get; init; }
    public bool Regenerates { get; init; }
    public bool ContinuesPastLimit { get; init; }

    [JsonIgnore]
    public double? UsedPercent
    {
        get
        {
            if (Used is not { } used || Kind == MeterKind.Text)
            {
                return null;
            }

            if (Limit is > 0)
            {
                return used / Limit.Value * 100;
            }

            return Kind == MeterKind.Percent ? used : null;
        }
    }
}

public sealed record ProviderUsageSnapshot(
    string? Plan,
    IReadOnlyList<ProviderMeter> Meters,
    DateTimeOffset RefreshedAt,
    string? TrayMeterId)
{
    public bool HasSameValues(ProviderUsageSnapshot? other) =>
        other is not null
        && Plan == other.Plan
        && TrayMeterId == other.TrayMeterId
        && Meters.SequenceEqual(other.Meters);
}

public sealed record ProviderState(
    ToolId Id,
    ProviderUsageSnapshot? Snapshot,
    RefreshOutcomeKind? LastOutcome,
    string? Message,
    DateTimeOffset? LastUpdated,
    DateTimeOffset? RetryAt,
    bool IsConfigured);

public sealed record DailyUsageEntry(
    DateOnly Date,
    double PeakPercent,
    int SessionCount,
    double CompletedUsage,
    DateTimeOffset? WindowResetAt,
    double LastPercent)
{
    public string? MeterId { get; init; }

    [JsonIgnore]
    public double TotalUsage => CompletedUsage + PeakPercent;
}
