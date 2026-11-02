using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Parsing;

public enum UsagePeriod
{
    Today,
    Last7Days,
    ThisMonth,
    Last30Days,
}

public sealed record ModelUsage(string Model, TokenUsage Tokens, decimal Cost, bool UsesDefaultPrice);

public sealed record PeriodUsage(UsagePeriod Period, TokenUsage Tokens, decimal Cost, IReadOnlyList<ModelUsage> Models);

public sealed class TokenReport(PricingTable pricing)
{
    public PeriodUsage Query(
        IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> days,
        UsagePeriod period,
        DateOnly today,
        string? model = null)
    {
        var first = FirstDay(period, today);
        var totals = new Dictionary<string, TokenUsage>();

        foreach (var (day, models) in days)
        {
            if (day < first || day > today)
            {
                continue;
            }

            foreach (var (name, usage) in models)
            {
                if (model is null || name == model)
                {
                    totals[name] = totals.TryGetValue(name, out var sum) ? sum + usage : usage;
                }
            }
        }

        var rows = totals
            .Select(pair => ToRow(pair.Key, pair.Value))
            .OrderByDescending(row => row.Cost)
            .ThenBy(row => row.Model, StringComparer.Ordinal)
            .ToList();

        return new PeriodUsage(
            period,
            rows.Aggregate(new TokenUsage(), (sum, row) => sum + row.Tokens),
            rows.Sum(row => row.Cost),
            rows);
    }

    private ModelUsage ToRow(string model, TokenUsage tokens)
    {
        var match = pricing.Find(model);
        return new ModelUsage(model, tokens, match.Price.Cost(tokens), match.Kind == PriceMatchKind.Default);
    }

    private static DateOnly FirstDay(UsagePeriod period, DateOnly today) =>
        period switch
        {
            UsagePeriod.Today => today,
            UsagePeriod.Last7Days => today.AddDays(-6),
            UsagePeriod.ThisMonth => new DateOnly(today.Year, today.Month, 1),
            _ => today.AddDays(-29),
        };
}
