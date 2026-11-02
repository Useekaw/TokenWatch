namespace TokenWatch.Core.Models;

public enum DangerLevel
{
    Idle,
    Normal,
    Caution,
    Alert,
}

public static class DangerRules
{
    private static readonly TimeSpan AlertEta = TimeSpan.FromMinutes(30);

    public static DangerLevel Evaluate(
        double? usedPercent,
        UsagePace? pace,
        DateTimeOffset? resetAt,
        DateTimeOffset now,
        bool isConfigured = true)
    {
        if (!isConfigured || usedPercent is not { } used || used <= 0)
        {
            return DangerLevel.Idle;
        }

        if (used >= 100)
        {
            return DangerLevel.Alert;
        }

        // Without a forecast the card shows the on-track case, so the level stays calm too.
        if (pace?.Projected is null || pace.BelowPace >= 0)
        {
            return DangerLevel.Normal;
        }

        if (pace.BurnRateEta is not { } eta || resetAt is not { } reset || eta >= reset - now)
        {
            return DangerLevel.Normal;
        }

        return eta < AlertEta ? DangerLevel.Alert : DangerLevel.Caution;
    }
}
