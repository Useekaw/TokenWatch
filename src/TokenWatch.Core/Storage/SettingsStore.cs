using TokenWatch.Core.Charts;

namespace TokenWatch.Core.Storage;

public sealed record AppSettings
{
    public bool PopoverPinned { get; init; }
    public double? PopoverLeft { get; init; }
    public double? PopoverBottom { get; init; }
    public DailyChartMode DailyChartMode { get; init; } = DailyChartMode.Trend;
    public int DailyChartDays { get; init; } = DailyUsageChart.DefaultRange;
}

public sealed class SettingsStore(StoragePaths paths)
{
    public AppSettings Load() => JsonFile.Read<AppSettings>(paths.Settings) ?? new AppSettings();

    public void Save(AppSettings settings) => JsonFile.Write(paths.Settings, settings);
}
