using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

public sealed record DisplayOptions(Language Language, TimeZoneInfo TimeZone)
{
    public bool ShowRemainingAtLimit { get; init; } = true;

    // Null counts every day, as does a week with all seven.
    public WorkWeek? WorkWeek { get; init; }
}

public sealed record MeterDisplay(
    string Id,
    string Label,
    string Value,
    string? SecondaryText,
    double? UsedPercent,
    UsagePace? Pace,
    DangerLevel Danger,
    PaceDelta Delta,
    string? ResetLine,
    string? ForecastLine);

public enum StatusKind
{
    Credential,
    RateLimited,
    Stale,
    Updated,
    NotConfigured,
    Error,
    Waiting,
}

public sealed record StatusLine(StatusKind Kind, string Text);

public static class UsageDisplay
{
    private const string NoValue = "—";

    // One minute above the longest idle polling gap, otherwise the line flickers while idle.
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(16);

    public static MeterDisplay Describe(
        ProviderMeter meter,
        DisplayOptions options,
        DateTimeOffset now,
        bool isConfigured = true)
    {
        var formatter = new UsageFormatter(options.Language);
        var text = UiText.For(options.Language);
        var percent = meter.UsedPercent;
        var pace = percent is { } used
            ? PaceCalculator.Calculate(used, meter.ResetAt, meter.WindowLength, now, options.WorkWeek)
            : null;

        return new MeterDisplay(
            meter.Id,
            meter.Label,
            Value(meter, options, now, formatter),
            meter.Kind == MeterKind.Text ? null : meter.Text,
            percent,
            pace,
            DangerRules.Evaluate(percent, pace, meter.ResetAt, now, isConfigured),
            PaceDelta.From(pace),
            ResetLine(meter, now, formatter, text),
            ForecastLine(pace, formatter, text));
    }

    public static ProviderMeter? SelectTrayMeter(ProviderUsageSnapshot? snapshot, string? overrideId = null)
    {
        if (snapshot is null)
        {
            return null;
        }

        return snapshot.Meters.FirstOrDefault(meter => meter.Id == overrideId)
            ?? snapshot.Meters.FirstOrDefault(meter => meter.Id == snapshot.TrayMeterId)
            ?? snapshot.Meters.FirstOrDefault(meter => meter.Kind == MeterKind.Percent)
            ?? snapshot.Meters.FirstOrDefault();
    }

    public static StatusLine DescribeStatus(ProviderState state, DisplayOptions options, DateTimeOffset now)
    {
        var formatter = new UsageFormatter(options.Language);
        var text = UiText.For(options.Language);

        if (state.LastOutcome == RefreshOutcomeKind.NeedsCredential)
        {
            return new StatusLine(StatusKind.Credential, state.Message ?? text.CredentialMissing);
        }

        if (state.LastOutcome == RefreshOutcomeKind.RateLimited)
        {
            var message = state.RetryAt is { } retryAt && retryAt > now
                ? text.RateLimitedUntil(formatter.Clock(retryAt, options.TimeZone))
                : text.RateLimited;
            return new StatusLine(StatusKind.RateLimited, message);
        }

        if ((state.LastUpdated ?? state.Snapshot?.RefreshedAt) is { } updated)
        {
            var age = now - updated;
            return age >= StaleAfter
                ? new StatusLine(StatusKind.Stale, text.Stale(formatter.Duration(age)))
                : new StatusLine(StatusKind.Updated, text.Updated(formatter.Age(age)));
        }

        if (!state.IsConfigured)
        {
            return new StatusLine(StatusKind.NotConfigured, text.NothingSetUp);
        }

        return state.Message is { } error
            ? new StatusLine(StatusKind.Error, error)
            : new StatusLine(StatusKind.Waiting, text.NoDataYet);
    }

    private static string Value(ProviderMeter meter, DisplayOptions options, DateTimeOffset now, UsageFormatter formatter)
    {
        if (meter.Kind == MeterKind.Text)
        {
            return meter.Text ?? NoValue;
        }

        if (meter.Used is not { } used)
        {
            return NoValue;
        }

        if (meter.Kind == MeterKind.Percent)
        {
            return ShowsRemainingTime(meter, options, now)
                ? formatter.Duration(meter.ResetAt!.Value - now)
                : formatter.Percent(meter.UsedPercent!.Value);
        }

        Func<double, string> format = meter.Kind == MeterKind.Money
            ? value => formatter.Money((decimal)value, meter.Unit)
            : formatter.Count;

        return meter.Limit is { } limit ? $"{format(used)} / {format(limit)}" : format(used);
    }

    private static bool ShowsRemainingTime(ProviderMeter meter, DisplayOptions options, DateTimeOffset now) =>
        options.ShowRemainingAtLimit
        && !meter.ContinuesPastLimit
        && meter.UsedPercent >= 100
        && meter.ResetAt > now;

    private static string? ResetLine(ProviderMeter meter, DateTimeOffset now, UsageFormatter formatter, UiText text) =>
        meter.ResetAt is { } reset && reset > now ? text.ResetIn(formatter.Duration(reset - now)) : null;

    private static string? ForecastLine(UsagePace? pace, UsageFormatter formatter, UiText text)
    {
        if (pace is null)
        {
            return null;
        }

        if (pace.Projected is not { } projected)
        {
            return text.OnTrack;
        }

        var forecast = text.Forecast(
            $"{formatter.Percent(projected)} ({formatter.PercentRange(pace.Low!.Value, pace.High!.Value)})");

        if (pace.Headroom is { } headroom)
        {
            return $"{forecast}, {text.Headroom} {formatter.Multiplier(headroom)}";
        }

        return pace.BurnRateEta is { } eta
            ? $"{forecast}, {text.LimitIn(formatter.Duration(eta))}"
            : forecast;
    }
}
