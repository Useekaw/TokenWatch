namespace TokenWatch.Core.Models;

// Holds something back until the reset of the meter the tray showed when it started.
// Muted notices and hidden readout segments share this rule.
// Without a reset time it holds until lifted. The meter is kept, so a change of the tray meter does not end it.
public sealed record ResetHold(DateTimeOffset? Until)
{
    // A reset time that moves less than this belongs to the same window, as in the history.
    private static readonly TimeSpan SameWindow = TimeSpan.FromMinutes(10);

    public string? MeterId { get; init; }

    public static ResetHold Start(ProviderUsageSnapshot? snapshot) =>
        new(ResetOf(snapshot, snapshot?.TrayMeterId)) { MeterId = snapshot?.TrayMeterId };

    // A reset time far past the end means the window changed before the clock got there.
    public bool Ended(ProviderUsageSnapshot? snapshot, DateTimeOffset now) =>
        Until is { } until
        && (now >= until || ResetOf(snapshot, MeterId ?? snapshot?.TrayMeterId) > until + SameWindow);

    private static DateTimeOffset? ResetOf(ProviderUsageSnapshot? snapshot, string? meterId) =>
        snapshot?.Meters.FirstOrDefault(meter => meter.Id == meterId)?.ResetAt;
}
