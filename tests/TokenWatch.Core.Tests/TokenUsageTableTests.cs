using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;
using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Tests;

public class TokenUsageTableTests
{
    private static readonly DateOnly Today = new(2026, 11, 3);

    private static readonly PricingTable Pricing = PricingTable.Parse("""
        {
          "defaultModel": "claude-sonnet-5-5",
          "models": {
            "claude-sonnet-5-5": { "input": 1, "cacheRead": 1, "cacheWrite5m": 1, "cacheWrite1h": 1, "output": 1 },
            "claude-opus-5-5": { "input": 2, "cacheRead": 2, "cacheWrite5m": 2, "cacheWrite1h": 2, "output": 2 }
          }
        }
        """);

    private static readonly TokenUsageTable En = new(Pricing, Language.English);

    private static readonly Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> Days = new()
    {
        [Today] = new Dictionary<string, TokenUsage>
        {
            ["claude-opus-5-5"] = new(Input: 1_000_000, Output: 500_000),
        },
        [Today.AddDays(-10)] = new Dictionary<string, TokenUsage>
        {
            ["claude-sonnet-5-5"] = new(Input: 2_000, CacheRead: 3_000, CacheWrite5m: 400, CacheWrite1h: 600, Output: 1_000),
        },
        [Today.AddDays(-40)] = new Dictionary<string, TokenUsage>
        {
            ["claude-haiku-4-5"] = new(Input: 9_999_999),
        },
    };

    [Fact]
    public void Lists_the_four_periods_in_order()
    {
        var table = En.Describe(Days, Today, null);

        Assert.Equal(["Today", "7 days", "Month", "30 days"], table.Periods.Select(row => row.Label));
    }

    [Fact]
    public void Period_rows_sum_tokens_and_cost()
    {
        var table = En.Describe(Days, Today, null);

        var today = table.Periods[0];
        Assert.Equal("1.0M", today.Input);
        Assert.Equal("500k", today.Output);
        Assert.Equal("0", today.Cache);
        Assert.Equal("$3.00", today.Cost);

        var month = table.Periods[3];
        Assert.Equal("1.0M", month.Input);
        Assert.Equal("4.0k", month.Cache);
    }

    [Fact]
    public void Model_rows_cover_30_days_without_the_claude_prefix()
    {
        var table = En.Describe(Days, Today, null);

        Assert.Equal(["opus-5-5", "sonnet-5-5"], table.Models.Select(row => row.Label));
        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5"], table.Models.Select(row => row.Model));
        Assert.All(table.Models, row => Assert.False(row.Selected));
    }

    [Fact]
    public void Filter_limits_the_periods_to_one_model()
    {
        var table = En.Describe(Days, Today, "claude-sonnet-5-5");

        Assert.Equal("0", table.Periods[0].Input);
        Assert.Equal("2.0k", table.Periods[3].Input);
        Assert.Equal([false, true], table.Models.Select(row => row.Selected));

        // The model list itself stays complete, so another click can switch.
        Assert.Equal(2, table.Models.Count);
    }

    [Fact]
    public void Unknown_filter_is_ignored()
    {
        var table = En.Describe(Days, Today, "claude-haiku-4-5");

        Assert.Equal("1.0M", table.Periods[0].Input);
        Assert.All(table.Models, row => Assert.False(row.Selected));
    }

    [Fact]
    public void Cost_at_the_default_price_is_marked_as_a_guess()
    {
        var days = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today] = new Dictionary<string, TokenUsage>
            {
                ["claude-opus-6"] = new(Input: 1_000_000),
                ["claude-opus-5-5"] = new(Input: 1_000_000),
            },
        };

        var table = En.Describe(days, Today, null);

        Assert.Equal(["$2.00", "≈ $1.00"], table.Models.Select(row => row.Cost));
        Assert.Equal("≈ $3.00", table.Periods[0].Cost);
        Assert.Equal("$2.00", En.Describe(days, Today, "claude-opus-5-5").Periods[0].Cost);
    }

    [Fact]
    public void Empty_without_tokens_in_30_days()
    {
        var old = new Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>>
        {
            [Today.AddDays(-40)] = Days[Today.AddDays(-40)],
        };

        Assert.True(En.Describe(old, Today, null).IsEmpty);
        Assert.False(En.Describe(Days, Today, null).IsEmpty);
    }

    [Fact]
    public void German_labels_and_numbers()
    {
        var table = new TokenUsageTable(Pricing, Language.German).Describe(Days, Today, null);

        Assert.Equal(["Heute", "7 Tage", "Monat", "30 Tage"], table.Periods.Select(row => row.Label));
        Assert.Equal("1,0M", table.Periods[0].Input);
        Assert.Equal("3,00 $", table.Periods[0].Cost);
    }
}
