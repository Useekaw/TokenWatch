using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Tests;

public sealed class TokenReportTests
{
    private const string Opus = "claude-opus-5-5";
    private const string Sonnet = "claude-sonnet-5-5";

    private static readonly DateOnly Today = new(2026, 11, 15);

    private static readonly TokenReport Report = new(PricingTable.Parse("""
        {
          "defaultModel": "claude-sonnet-5-5",
          "models": {
            "claude-opus-5-5": { "input": 4, "cacheRead": 0.2, "cacheWrite5m": 5, "cacheWrite1h": 8, "output": 20 },
            "claude-sonnet-5-5": { "input": 2, "cacheRead": 0.1, "cacheWrite5m": 2.5, "cacheWrite1h": 4, "output": 10 }
          }
        }
        """));

    private static Dictionary<string, TokenUsage> Models(string model, long output) =>
        new() { [model] = new TokenUsage(Output: output) };

    private static Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> Days(params (int Back, long Output)[] days) =>
        days.ToDictionary(
            day => Today.AddDays(-day.Back),
            day => (IReadOnlyDictionary<string, TokenUsage>)Models(Opus, day.Output));

    [Theory]
    [InlineData(UsagePeriod.Today, 1)]
    [InlineData(UsagePeriod.Last7Days, 1 + 2)]
    [InlineData(UsagePeriod.Last30Days, 1 + 2 + 4 + 8)]
    [InlineData(UsagePeriod.ThisMonth, 1 + 2 + 4)]
    public void Periods_cover_their_days(UsagePeriod period, long output)
    {
        var days = Days((0, 1), (6, 2), (7, 4), (14, 0), (15, 8), (29, 0), (30, 16));

        // Back 15 is 2026-10-31: inside 30 days, outside the month.
        var result = Report.Query(days, period, Today);

        Assert.Equal(output, result.Tokens.Output);
    }

    [Fact]
    public void Days_after_today_are_left_out()
    {
        var result = Report.Query(Days((-1, 5)), UsagePeriod.Last7Days, Today);

        Assert.Equal(0, result.Tokens.Output);
    }

    [Fact]
    public void Cost_uses_each_model_price()
    {
        var days = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today] = new Dictionary<string, TokenUsage>
            {
                [Opus] = new(Output: 1_000_000),
                [Sonnet] = new(Output: 1_000_000),
            },
        };

        var result = Report.Query(days, UsagePeriod.Today, Today);

        Assert.Equal(30m, result.Cost);
        Assert.Equal(2_000_000, result.Tokens.Output);
        Assert.Equal([Opus, Sonnet], result.Models.Select(model => model.Model));
        Assert.Equal(20m, result.Models[0].Cost);
    }

    [Fact]
    public void Models_are_summed_over_days_and_sorted_by_cost()
    {
        var days = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today] = Models(Sonnet, 1_000_000).AsReadOnly(),
            [Today.AddDays(-1)] = Models(Sonnet, 2_000_000).AsReadOnly(),
            [Today.AddDays(-2)] = Models(Opus, 1_000_000).AsReadOnly(),
        };

        var result = Report.Query(days, UsagePeriod.Last7Days, Today);

        Assert.Equal([Sonnet, Opus], result.Models.Select(model => model.Model));
        Assert.Equal(3_000_000, result.Models[0].Tokens.Output);
    }

    [Fact]
    public void Model_filter_limits_the_totals()
    {
        var days = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today] = new Dictionary<string, TokenUsage>
            {
                [Opus] = new(Output: 1_000_000),
                [Sonnet] = new(Output: 1_000_000),
            },
        };

        var result = Report.Query(days, UsagePeriod.Today, Today, Sonnet);

        Assert.Equal(1_000_000, result.Tokens.Output);
        Assert.Equal(10m, result.Cost);
        Assert.Equal(Sonnet, Assert.Single(result.Models).Model);
    }

    [Fact]
    public void Unknown_model_stays_visible_as_estimate()
    {
        var days = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today] = Models("<unattributed>", 1_000_000).AsReadOnly(),
        };

        var model = Assert.Single(Report.Query(days, UsagePeriod.Today, Today).Models);

        Assert.True(model.UsesDefaultPrice);
        Assert.Equal(10m, model.Cost);
    }

    [Fact]
    public void Known_model_is_no_estimate()
    {
        var model = Assert.Single(Report.Query(Days((0, 1)), UsagePeriod.Today, Today).Models);

        Assert.False(model.UsesDefaultPrice);
    }

    [Fact]
    public void Empty_period_is_all_zero()
    {
        var result = Report.Query(Days(), UsagePeriod.Last30Days, Today);

        Assert.Equal(new TokenUsage(), result.Tokens);
        Assert.Equal(0m, result.Cost);
        Assert.Empty(result.Models);
    }
}
