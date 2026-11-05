using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Providers;

public enum FakeScenario
{
    Normal,
    SignedOut,

    // The Claude 5 h meter climbs past 70 and 90, so threshold notices can be checked by hand.
    Rising,

    // Claude reaches its 5 h limit in about 20 min while Codex has room, so the overview suggests a switch.
    Switch,
}

// Fixed sample values for UI tests: no sign-in, no network, no files.
public sealed class FakeUsageProvider(
    ToolId tool,
    FakeScenario scenario = FakeScenario.Normal,
    Language language = Language.German) : IUsageProvider
{
    private const string FiveHourId = "five_hour";
    private const string WeekId = "seven_day";

    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    private const double RiseStart = 66;
    private const double RisePerMinute = 3;
    private const double RiseCap = 95;

    private readonly UiText _text = UiText.For(language);
    private DateTimeOffset? _riseFrom;

    public ToolId Id => tool;

    public bool IsConfigured(ProviderContext context) => true;

    public Task<RefreshOutcome> RefreshAsync(
        ProviderContext context,
        ProviderUsageSnapshot? previous,
        CancellationToken ct)
    {
        if (scenario == FakeScenario.SignedOut)
        {
            return Task.FromResult(RefreshOutcome.NeedsCredential());
        }

        var now = context.Clock.GetUtcNow();
        var rising = scenario == FakeScenario.Rising && tool == ToolId.Claude;
        if (!rising && previous is not null && previous.Meters.All(meter => meter.ResetAt is not { } reset || reset > now))
        {
            return Task.FromResult(RefreshOutcome.Unchanged());
        }

        return Task.FromResult(RefreshOutcome.Changed(tool switch
        {
            ToolId.Claude => Claude(now),
            ToolId.Codex => Codex(now),
            _ => Copilot(now),
        }));
    }

    private static ProviderMeter Percent(
        string id,
        string label,
        double used,
        double elapsedPercent,
        TimeSpan window,
        DateTimeOffset now) =>
        new(id, label, MeterKind.Percent)
        {
            Used = used,
            ResetAt = now + window * (1 - elapsedPercent / 100),
            WindowLength = window,
        };

    private double FiveHourUsed(DateTimeOffset now)
    {
        if (scenario == FakeScenario.Switch)
        {
            return 90;
        }

        if (scenario != FakeScenario.Rising)
        {
            return 62;
        }

        _riseFrom ??= now;
        return Math.Min(RiseCap, RiseStart + RisePerMinute * (now - _riseFrom.Value).TotalMinutes);
    }

    private ProviderUsageSnapshot Claude(DateTimeOffset now) => new(
        "Max",
        [
            Percent(FiveHourId, _text.FiveHours, FiveHourUsed(now), scenario == FakeScenario.Switch ? 60 : 40, FiveHours, now),
            Percent(WeekId, _text.Week, 31, 50, Week, now),
            Percent("seven_day_sonnet", "Sonnet", 78, 80, Week, now),
            Percent("seven_day_opus", "Opus", 100, 90, Week, now),
        ],
        now,
        FiveHourId);

    private ProviderUsageSnapshot Codex(DateTimeOffset now) => new(
        "Plus",
        [
            Percent(FiveHourId, _text.FiveHours, 18, 60, FiveHours, now),
            Percent(WeekId, _text.Week, 44, 40, Week, now),
            new ProviderMeter("credits", _text.CreditLimit, MeterKind.Money) { Used = 12.5, Limit = 50, Unit = "USD" },
            new ProviderMeter("saved_resets", _text.SavedResets, MeterKind.Count)
            {
                Used = 2,
                Text = _text.SavedResetCount(2),
            },
            new ProviderMeter("credit_balance", _text.PremiumTokens, MeterKind.Count) { Used = 1234 },
        ],
        now,
        FiveHourId);

    // Values of the real business response from 2026-11-04, reset on the first of next month.
    private ProviderUsageSnapshot Copilot(DateTimeOffset now)
    {
        var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1);
        var formatter = new UsageFormatter(language);

        return new ProviderUsageSnapshot(
            "business",
            [
                new ProviderMeter(CopilotUsagePayload.PremiumMeter, _text.PremiumQuota, MeterKind.Percent)
                {
                    Used = 6058,
                    Limit = 55000,
                    ResetAt = month,
                    WindowLength = month - month.AddMonths(-1),
                    Text = $"{formatter.Count(6058)} / {formatter.Count(55000)}",
                    ContinuesPastLimit = true,
                },
            ],
            now,
            CopilotUsagePayload.PremiumMeter);
    }
}
