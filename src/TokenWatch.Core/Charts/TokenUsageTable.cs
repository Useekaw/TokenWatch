using TokenWatch.Core.Display;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Charts;

public sealed record TokenRow(string Label, string Input, string Output, string Cache, string Cost)
{
    public string? Model { get; init; }

    public bool Selected { get; init; }
}

public sealed record TokenTable(IReadOnlyList<TokenRow> Periods, IReadOnlyList<TokenRow> Models, bool IsEmpty);

public sealed class TokenUsageTable(PricingTable pricing, Language language)
{
    private const string Prefix = "claude-";
    private const string Currency = "USD";

    private static readonly UsagePeriod[] Periods =
        [UsagePeriod.Today, UsagePeriod.Last7Days, UsagePeriod.ThisMonth, UsagePeriod.Last30Days];

    private readonly TokenReport _report = new(pricing);
    private readonly UsageFormatter _format = new(language);
    private readonly ChartText _text = ChartText.For(language);

    public TokenTable Describe(
        IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> days,
        DateOnly today,
        string? model)
    {
        var models = _report.Query(days, UsagePeriod.Last30Days, today).Models;
        var filter = models.Any(row => row.Model == model) ? model : null;

        var periods = Periods
            .Select(period =>
            {
                var usage = _report.Query(days, period, today, filter);
                return Row(_text.PeriodLabel(period), usage.Tokens, usage.Cost);
            })
            .ToList();

        var rows = models
            .Select(row => Row(Short(row.Model), row.Tokens, row.Cost) with
            {
                Model = row.Model,
                Selected = row.Model == filter,
            })
            .ToList();

        return new TokenTable(periods, rows, models.Count == 0);
    }

    private static string Short(string model) => model.StartsWith(Prefix, StringComparison.Ordinal) ? model[Prefix.Length..] : model;

    private TokenRow Row(string label, TokenUsage tokens, decimal cost) => new(
        label,
        _format.CompactCount(tokens.Input),
        _format.CompactCount(tokens.Output),
        _format.CompactCount(tokens.CacheRead + tokens.CacheWrite5m + tokens.CacheWrite1h),
        _format.Money(cost, Currency));
}
