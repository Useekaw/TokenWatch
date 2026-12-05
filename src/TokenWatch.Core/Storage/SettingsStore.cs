using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;

namespace TokenWatch.Core.Storage;

public sealed record AppSettings
{
    public bool PopoverPinned { get; init; }
    public double? PopoverLeft { get; init; }
    public double? PopoverBottom { get; init; }
    public DailyChartMode DailyChartMode { get; init; } = DailyChartMode.Trend;
    public int DailyChartDays { get; init; } = DailyUsageChart.DefaultRange;
    public LanguageChoice Language { get; init; } = LanguageChoice.System;
    public bool HotkeyEnabled { get; init; }
    public DayOfWeek WeekStart { get; init; } = DayOfWeek.Monday;
    public bool NotificationsEnabled { get; init; } = true;
    public ThresholdMode ThresholdMode { get; init; } = ThresholdMode.SeventyNinety;
    public bool ResetNotice { get; init; } = true;
    public bool UnderUseNotice { get; init; }
    public bool ReadoutEnabled { get; init; } = true;
    public bool ReadoutDocked { get; init; } = true;
    public ReadoutSide ReadoutSide { get; init; } = ReadoutSide.Right;
    public bool ReadoutFiveHour { get; init; } = true;
    public bool ReadoutWeek { get; init; }
    public bool ReadoutPace { get; init; } = true;
    public bool ReadoutTimeLeft { get; init; }
    public bool ReadoutMonochrome { get; init; }
    public ReadoutTextSize ReadoutTextSize { get; init; } = ReadoutTextSize.Normal;
    public bool ReadoutShowRemaining { get; init; }
    public double? ReadoutLeft { get; init; }
    public double? ReadoutTop { get; init; }
    public bool ClaudeEnabled { get; init; } = true;
    public bool CodexEnabled { get; init; } = true;
    public bool CopilotEnabled { get; init; } = true;
    public WorkDays WorkDays { get; init; } = WorkDays.All;
    public bool StartWithWindows { get; init; }
    public bool TrayNumbers { get; init; } = true;
    public ColorScheme ColorScheme { get; init; } = ColorScheme.Windows11;
    public IconColors IconColors { get; init; } = IconColors.Monochrome;

    // At least one tool stays on, otherwise no tray icon would be left to reach the app.
    public IReadOnlySet<ToolId> DisabledTools()
    {
        var disabled = Enum.GetValues<ToolId>().Where(tool => !IsSwitchedOn(tool)).ToHashSet();
        return disabled.Count == Enum.GetValues<ToolId>().Length ? new HashSet<ToolId>() : disabled;
    }

    public bool IsEnabled(ToolId tool) => !DisabledTools().Contains(tool);

    public AppSettings WithEnabled(ToolId tool, bool enabled) => tool switch
    {
        ToolId.Claude => this with { ClaudeEnabled = enabled },
        ToolId.Codex => this with { CodexEnabled = enabled },
        _ => this with { CopilotEnabled = enabled },
    };

    public WorkWeek WorkWeek(TimeZoneInfo timeZone) => new(WorkDays, timeZone);

    private bool IsSwitchedOn(ToolId tool) => tool switch
    {
        ToolId.Claude => ClaudeEnabled,
        ToolId.Codex => CodexEnabled,
        _ => CopilotEnabled,
    };
}

// One instance per app, so the popover and the settings window never overwrite each other's changes.
public sealed class SettingsStore(StoragePaths paths, ILogger? log = null)
{
    private readonly ILogger _log = log ?? NullLogger.Instance;
    private AppSettings? _current;
    private bool _unreadable;

    public event Action<AppSettings>? Changed;

    public AppSettings Current => _current ??= Load();

    public AppSettings Load()
    {
        var stored = JsonFile.ReadFields<AppSettings>(paths.Settings, _log, out _unreadable);
        return _current = stored ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        _current = settings;

        try
        {
            // An unreadable file may hold the real settings, so it is not overwritten with defaults.
            if (!_unreadable)
            {
                JsonFile.Write(paths.Settings, settings, _log);
            }
        }
        finally
        {
            // The change holds for this run even when the file could not be written.
            Changed?.Invoke(settings);
        }
    }
}
