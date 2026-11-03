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
// The meter is kept, so a change of the tray meter does not end muting.
public sealed record ToolMute(DateTimeOffset? Until)
{
    public string? MeterId { get; init; }
}

public sealed class ThresholdStore(StoragePaths paths)
{
    private string? _written;

    public NoticeState Load()
    {
        var state = JsonFile.Read<NoticeState>(paths.Thresholds) ?? new NoticeState();
        _written = File.Exists(paths.Thresholds) ? JsonFile.Serialize(state) : null;
        return state;
    }

    // Every update evaluates the rules, most of them change nothing.
    public void Save(NoticeState state)
    {
        var json = JsonFile.Serialize(state);
        if (json == _written)
        {
            return;
        }

        JsonFile.Write(paths.Thresholds, state);
        _written = json;
    }
}
