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
    public Language Language { get; init; } = Language.German;
    public bool HotkeyEnabled { get; init; }
    public DayOfWeek WeekStart { get; init; } = DayOfWeek.Monday;
    public bool NotificationsEnabled { get; init; } = true;
    public ThresholdMode ThresholdMode { get; init; } = ThresholdMode.SeventyNinety;
    public bool ResetNotice { get; init; } = true;
    public bool UnderUseNotice { get; init; }
    public bool ReadoutEnabled { get; init; } = true;
    public bool ReadoutDocked { get; init; } = true;
    public ReadoutMode ReadoutMode { get; init; } = ReadoutMode.FiveHourPace;
    public bool ReadoutCompact { get; init; }
    public bool ReadoutUltraCompact { get; init; }
    public bool ReadoutMonochrome { get; init; }
    public ReadoutTextSize ReadoutTextSize { get; init; } = ReadoutTextSize.Normal;
    public bool ReadoutShowRemaining { get; init; }
    public double? ReadoutLeft { get; init; }
    public double? ReadoutTop { get; init; }
    public bool ClaudeEnabled { get; init; } = true;
    public bool CodexEnabled { get; init; } = true;
    public bool CopilotEnabled { get; init; } = true;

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

    private bool IsSwitchedOn(ToolId tool) => tool switch
    {
        ToolId.Claude => ClaudeEnabled,
        ToolId.Codex => CodexEnabled,
        _ => CopilotEnabled,
    };
}

// One instance per app, so the popover and the settings window never overwrite each other's changes.
public sealed class SettingsStore(StoragePaths paths)
{
    private AppSettings? _current;

    public event Action<AppSettings>? Changed;

    public AppSettings Current => _current ??= Load();

    public AppSettings Load() => _current = JsonFile.ReadFields<AppSettings>(paths.Settings) ?? new AppSettings();

    public void Save(AppSettings settings)
    {
        _current = settings;

        try
        {
            JsonFile.Write(paths.Settings, settings);
        }
        finally
        {
            // The change holds for this run even when the file could not be written.
            Changed?.Invoke(settings);
        }
    }
}
