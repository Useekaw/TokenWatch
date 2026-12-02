using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Storage;

public sealed record RatePoint(DateTimeOffset At, double Deviation);

public sealed class UsageHistory
{
    private const int DaysKept = 182;
    private const double MinLastForDrop = 5;
    private const double MinDrop = 5;
    private static readonly TimeSpan MinRateSpacing = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RateSpan = TimeSpan.FromHours(5);
    private static readonly TimeSpan SaveSpacing = TimeSpan.FromMinutes(1);

    private readonly ILogger _log;
    private readonly string _ratePath;
    private readonly string _dailyPath;
    private readonly TimeZoneInfo _timeZone;
    private readonly List<RatePoint> _ratePoints;
    private readonly List<DailyUsageEntry> _days;
    private readonly bool _rateUnreadable;
    private readonly bool _dailyUnreadable;
    private DateTimeOffset? _lastSave;
    private bool _dirty;

    public UsageHistory(ToolId tool, StoragePaths paths, TimeZoneInfo timeZone, ILogger? log = null)
    {
        _log = log ?? NullLogger.Instance;
        _ratePath = paths.History(tool);
        _dailyPath = paths.Daily(tool);
        _timeZone = timeZone;
        _ratePoints = JsonFile.Read<List<RatePoint>>(_ratePath, _log, out _rateUnreadable) ?? [];
        _days = JsonFile.Read<List<DailyUsageEntry>>(_dailyPath, _log, out _dailyUnreadable) ?? [];
    }

    public IReadOnlyList<RatePoint> RatePoints => _ratePoints;

    public IReadOnlyList<DailyUsageEntry> Days => _days;

    public void Record(ProviderState state, DateTimeOffset now, string? trayMeterOverride = null, WorkWeek? week = null)
    {
        // Other outcomes keep an old value while the window moves on, which would fake a deviation.
        if (state.LastOutcome is not (RefreshOutcomeKind.Changed or RefreshOutcomeKind.Unchanged))
        {
            return;
        }

        if (UsageDisplay.SelectTrayMeter(state.Snapshot, trayMeterOverride) is not { } meter
            || meter.UsedPercent is not { } used)
        {
            return;
        }

        RecordRate(meter, used, now, week);
        RecordDay(meter, used, now);

        if (_dirty && !(now - _lastSave < SaveSpacing))
        {
            _lastSave = now;
            Save();
        }
    }

    public void Flush()
    {
        if (_dirty)
        {
            Save();
        }
    }

    private void RecordRate(ProviderMeter meter, double used, DateTimeOffset now, WorkWeek? week)
    {
        if (PaceCalculator.Calculate(used, meter.ResetAt, meter.WindowLength, now, week) is not { } pace)
        {
            return;
        }

        if (_ratePoints.Count > 0 && now - _ratePoints[^1].At < MinRateSpacing)
        {
            return;
        }

        _ratePoints.Add(new RatePoint(now, -pace.BelowPace));
        _ratePoints.RemoveAll(point => now - point.At > RateSpan);

        _dirty = true;
    }

    private void RecordDay(ProviderMeter meter, double used, DateTimeOffset now)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _timeZone).DateTime);
        var last = _days.Count > 0 ? _days[^1] : null;

        if (last is null || date > last.Date)
        {
            // A window that runs over midnight must not count its stand again: the negative baseline
            // leaves only the growth since the previous day's last value in TotalUsage.
            var carried = last is not null && last.MeterId == meter.Id && !IsNewWindow(last, meter.ResetAt, used)
                ? -Math.Min(last.LastPercent, used)
                : 0;
            _days.Add(new DailyUsageEntry(date, used, 1, carried, meter.ResetAt, used) { MeterId = meter.Id });
            _days.RemoveAll(day => day.Date < date.AddDays(1 - DaysKept));
            _dirty = true;
        }
        else if (date == last.Date && Updated(last, meter, used) is var updated && updated != last)
        {
            _days[^1] = updated;
            _dirty = true;
        }
    }

    private static DailyUsageEntry Updated(DailyUsageEntry day, ProviderMeter meter, double used)
    {
        var current = day with { WindowResetAt = meter.ResetAt, LastPercent = used, MeterId = meter.Id };

        if (day.MeterId == meter.Id && IsNewWindow(day, meter.ResetAt, used))
        {
            return current with
            {
                CompletedUsage = day.CompletedUsage + day.PeakPercent,
                PeakPercent = used,
                SessionCount = day.SessionCount + 1,
            };
        }

        return current with { PeakPercent = Math.Max(day.PeakPercent, used) };
    }

    private static bool IsNewWindow(DailyUsageEntry day, DateTimeOffset? resetAt, double used)
    {
        if (day.WindowResetAt is { } previous && resetAt is { } current)
        {
            return current - previous > ResetHold.SameWindow;
        }

        return day.LastPercent >= MinLastForDrop && day.LastPercent - used > MinDrop;
    }

    private string SaveKey => "save:" + Path.GetFileName(_ratePath);

    private void Save()
    {
        try
        {
            // A file that could not be read may hold real data, it stays untouched for this run.
            if (!_rateUnreadable)
            {
                JsonFile.Write(_ratePath, _ratePoints, _log);
            }

            if (!_dailyUnreadable)
            {
                JsonFile.Write(_dailyPath, _days, _log);
            }

            _dirty = false;
            if (FailureMemory.End(_log, SaveKey))
            {
                _log.LogInformation("{File}: history saved again", Path.GetFileName(_ratePath));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Stays dirty, so the next save or the flush on exit tries again. The retry comes about once
            // a minute, so only the first failure of a series is logged.
            if (FailureMemory.Begin(_log, SaveKey))
            {
                _log.LogWarning(
                    "{File}: history not saved, will retry: {Error}",
                    Path.GetFileName(_ratePath),
                    LogSafety.Describe(exception));
            }
        }
    }
}
