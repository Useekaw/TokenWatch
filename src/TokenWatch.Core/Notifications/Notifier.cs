using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Display;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Notifications;

// Rules from the design, section notifications. Every percent meter of every tool counts on its own.
public sealed class Notifier
{
    private const double RearmGap = 5;
    private const double Limit = 100;
    private const double ResetBelow = 99;
    private const double UnderUseFrom = 66;
    private const double UnderUseUntil = 95;
    private const double UnderUseProjection = 60;

    // Elapsed percent comes from a division, a boundary like 66 can land just below.
    private const int Digits = 9;

    private static readonly TimeSpan Cooldown = TimeSpan.FromHours(3);
    private static readonly TimeSpan RearmAfter = TimeSpan.FromMinutes(6);

    // A reset time that moves less than this belongs to the same window, as in the history.
    private static readonly TimeSpan SameWindow = TimeSpan.FromMinutes(10);

    private static readonly int[] SeventyNinety = [70, 90];
    private static readonly int[] EveryTen = [10, 20, 30, 40, 50, 60, 70, 80, 90];

    private readonly ThresholdStore _store;
    private readonly NoticeText _text;
    private readonly UsageFormatter _format;
    private readonly ILogger _log;
    private readonly NoticeState _state;

    public Notifier(ThresholdStore store, Language language, ILogger? log = null)
    {
        _store = store;
        _text = NoticeText.For(language);
        _format = new UsageFormatter(language);
        _log = log ?? NullLogger.Instance;
        _state = store.Load();
    }

    public IReadOnlyList<Notice> Evaluate(
        IReadOnlyDictionary<ToolId, ProviderState> states,
        NoticeSettings settings,
        DateTimeOffset now)
    {
        var notices = new List<Notice>();
        foreach (var (tool, state) in states.OrderBy(pair => pair.Key))
        {
            if (state.Snapshot is { } snapshot)
            {
                notices.AddRange(Evaluate(tool, snapshot, settings, now));
            }
        }

        Save();
        return notices;
    }

    public Notice Test() => new(null, NoticeKind.Test, "TokenWatch", _text.TestBody);

    public bool IsMuted(ToolId tool, ProviderState? state, DateTimeOffset now) =>
        _state.Mutes.TryGetValue(tool, out var mute) && !Ended(mute, state?.Snapshot, now);

    // Until the reset of the meter the tray shows for this tool.
    public void Mute(ToolId tool, ProviderState? state)
    {
        var snapshot = state?.Snapshot;
        _state.Mutes[tool] = new ToolMute(ResetOf(snapshot, snapshot?.TrayMeterId)) { MeterId = snapshot?.TrayMeterId };
        Save();
    }

    public void Mute(ToolId tool, DateTimeOffset? until)
    {
        _state.Mutes[tool] = new ToolMute(until);
        Save();
    }

    public void Unmute(ToolId tool)
    {
        if (_state.Mutes.Remove(tool))
        {
            Save();
        }
    }

    private static DateTimeOffset? ResetOf(ProviderUsageSnapshot? snapshot, string? meterId) =>
        snapshot?.Meters.FirstOrDefault(meter => meter.Id == meterId)?.ResetAt;

    // A reset time far past the end means the window changed before the clock got there.
    private static bool Ended(ToolMute mute, ProviderUsageSnapshot? snapshot, DateTimeOffset now) =>
        mute.Until is { } until
        && (now >= until || ResetOf(snapshot, mute.MeterId ?? snapshot?.TrayMeterId) > until + SameWindow);

    private static int[] Steps(ThresholdMode mode) => mode == ThresholdMode.EveryTen ? EveryTen : SeventyNinety;

    private static void Rearm(ThresholdNotice threshold, double value, int step, DateTimeOffset now)
    {
        if (value >= step - RearmGap)
        {
            threshold.BelowSince = null;
            return;
        }

        threshold.BelowSince ??= now;
        if (now - threshold.BelowSince >= RearmAfter)
        {
            threshold.Reported = false;
            threshold.BelowSince = null;
        }
    }

    private static bool LeftLimit(MeterNotices entry, double value)
    {
        if (value >= Limit)
        {
            entry.AtLimit = true;
            return false;
        }

        if (!entry.AtLimit || value >= ResetBelow)
        {
            return false;
        }

        entry.AtLimit = false;
        return true;
    }

    private List<Notice> Evaluate(ToolId tool, ProviderUsageSnapshot snapshot, NoticeSettings settings, DateTimeOffset now)
    {
        // The end of muting counts first, so a reset that ends it still gets its notice.
        var muted = EndMuting(tool, snapshot, now);
        var notices = new List<Notice>();
        var reset = new List<string>();

        foreach (var meter in snapshot.Meters.Where(meter => meter.Kind == MeterKind.Percent))
        {
            if (meter.UsedPercent is not { } value)
            {
                continue;
            }

            var key = $"{tool}/{meter.Id}";
            if (!_state.Meters.TryGetValue(key, out var entry))
            {
                entry = new MeterNotices();
                _state.Meters[key] = entry;
            }

            // Switched off still counts as reported, switching on later must not bring a burst.
            if (Threshold(tool, meter, value, entry, settings.Mode, muted, now) is { } crossed && settings.Enabled)
            {
                notices.Add(crossed);
            }

            if (LeftLimit(entry, value) && !muted && settings.Enabled && settings.Reset)
            {
                reset.Add(meter.Label);
            }

            if (!muted && settings.Enabled && settings.UnderUse && UnderUse(tool, meter, value, entry, now) is { } under)
            {
                notices.Add(under);
            }
        }

        if (reset.Count > 0)
        {
            notices.Add(new Notice(tool, NoticeKind.Reset, _text.ResetTitle(tool.ToString()), _text.ResetBody(string.Join(", ", reset))));
        }

        return notices;
    }

    private bool EndMuting(ToolId tool, ProviderUsageSnapshot snapshot, DateTimeOffset now)
    {
        if (!_state.Mutes.TryGetValue(tool, out var mute))
        {
            return false;
        }

        if (!Ended(mute, snapshot, now))
        {
            return true;
        }

        _state.Mutes.Remove(tool);
        return false;
    }

    private Notice? Threshold(
        ToolId tool,
        ProviderMeter meter,
        double value,
        MeterNotices entry,
        ThresholdMode mode,
        bool muted,
        DateTimeOffset now)
    {
        var steps = Steps(mode);
        foreach (var gone in entry.Thresholds.Keys.Except(steps).ToList())
        {
            entry.Thresholds.Remove(gone);
        }

        var due = new List<ThresholdNotice>();
        var highest = 0;
        foreach (var step in steps)
        {
            if (!entry.Thresholds.TryGetValue(step, out var threshold))
            {
                // Seen for the first time: a value already above was there before the app looked.
                entry.Thresholds[step] = new ThresholdNotice { Reported = value >= step };
                continue;
            }

            if (threshold.Reported)
            {
                Rearm(threshold, value, step, now);
            }

            if (!threshold.Reported && value >= step && (threshold.FiredAt is not { } fired || now - fired >= Cooldown))
            {
                due.Add(threshold);
                highest = step;
            }
        }

        // Muted crossings stay due, they come once muting ends and the value is still above.
        if (muted || due.Count == 0)
        {
            return null;
        }

        foreach (var threshold in due)
        {
            threshold.Reported = true;
            threshold.FiredAt = now;
        }

        var current = _format.Percent(value);
        var body = meter.ResetAt is { } reset && reset > now
            ? _text.CurrentAndReset(current, _format.Duration(reset - now))
            : _text.Current(current);
        return new Notice(tool, NoticeKind.Threshold, _text.ThresholdTitle(tool.ToString(), meter.Label, _format.Percent(highest)), body);
    }

    private Notice? UnderUse(ToolId tool, ProviderMeter meter, double value, MeterNotices entry, DateTimeOffset now)
    {
        if (meter.WindowLength is not { } window || window <= TimeSpan.Zero || meter.ResetAt is not { } reset)
        {
            return null;
        }

        var remaining = reset - now;
        if (remaining <= TimeSpan.Zero || remaining > window)
        {
            return null;
        }

        var elapsed = Math.Round((window - remaining) / window * 100, Digits);
        if (elapsed is < UnderUseFrom or > UnderUseUntil)
        {
            return null;
        }

        var projected = Math.Round(value * 100 / elapsed, Digits);
        if (projected >= UnderUseProjection
            || (entry.UnderUseWindow is { } sent && (reset - sent).Duration() <= SameWindow))
        {
            return null;
        }

        entry.UnderUseWindow = reset;
        return new Notice(
            tool,
            NoticeKind.UnderUse,
            _text.UnderUseTitle(tool.ToString(), meter.Label),
            _text.UnderUseBody(_format.Percent(projected), _format.Duration(remaining)));
    }

    private void Save()
    {
        try
        {
            _store.Save(_state);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A lost state only risks one repeated notice after a restart.
            _log.LogWarning("Notice state not saved: {Error}", LogSafety.Describe(exception));
        }
    }
}
