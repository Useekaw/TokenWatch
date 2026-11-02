using TokenWatch.Core.Models;

namespace TokenWatch.Core.Providers;

public sealed record RefreshOutcome
{
    private RefreshOutcome(RefreshOutcomeKind kind) => Kind = kind;

    public RefreshOutcomeKind Kind { get; }

    public ProviderUsageSnapshot? Snapshot { get; private init; }

    public string? Message { get; private init; }

    public TimeSpan? RetryAfter { get; private init; }

    public static RefreshOutcome Changed(ProviderUsageSnapshot snapshot) =>
        new(RefreshOutcomeKind.Changed) { Snapshot = snapshot };

    public static RefreshOutcome Unchanged() => new(RefreshOutcomeKind.Unchanged);

    public static RefreshOutcome Failed(string message) =>
        new(RefreshOutcomeKind.Failed) { Message = message };

    public static RefreshOutcome RateLimited(TimeSpan? retryAfter = null, string? message = null) =>
        new(RefreshOutcomeKind.RateLimited) { RetryAfter = retryAfter, Message = message };

    public static RefreshOutcome NeedsCredential(string? message = null) =>
        new(RefreshOutcomeKind.NeedsCredential) { Message = message };
}
