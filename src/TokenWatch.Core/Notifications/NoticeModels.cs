using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Notifications;

public enum ThresholdMode
{
    SeventyNinety,
    EveryTen,
}

public enum NoticeKind
{
    Threshold,
    Reset,
    UnderUse,
    Test,
}

public sealed record Notice(ToolId? Tool, NoticeKind Kind, string Title, string Body);

public sealed record NoticeSettings(bool Enabled, ThresholdMode Mode, bool Reset, bool UnderUse)
{
    public static NoticeSettings From(AppSettings settings) => new(
        settings.NotificationsEnabled,
        settings.ThresholdMode,
        settings.ResetNotice,
        settings.UnderUseNotice);
}

// Persisted as thresholds.json, so a restart neither repeats nor loses a notice.
public sealed class NoticeState
{
    // Keyed by tool and meter id, e.g. "Claude/five_hour".
    public Dictionary<string, MeterNotices> Meters { get; init; } = [];

    public Dictionary<ToolId, ToolMute> Mutes { get; init; } = [];
}

public sealed class MeterNotices
{
    public Dictionary<int, ThresholdNotice> Thresholds { get; init; } = [];

    public bool AtLimit { get; set; }

    public DateTimeOffset? UnderUseWindow { get; set; }
}

public sealed class ThresholdNotice
{
    public bool Reported { get; set; }

    public DateTimeOffset? FiredAt { get; set; }

    public DateTimeOffset? BelowSince { get; set; }
}

// Without a reset time the tool stays muted until switched back on.
public sealed record ToolMute(DateTimeOffset? Until);

public sealed class ThresholdStore(StoragePaths paths)
{
    public NoticeState Load() => JsonFile.Read<NoticeState>(paths.Thresholds) ?? new NoticeState();

    public void Save(NoticeState state) => JsonFile.Write(paths.Thresholds, state);
}
