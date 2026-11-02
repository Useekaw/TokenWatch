using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Tests;

public class PricingTableTests
{
    private const string Json = """
        {
          "defaultModel": "base",
          "models": {
            "base": { "input": 1, "cacheRead": 0.1, "cacheWrite5m": 1.25, "cacheWrite1h": 2, "output": 5 },
            "claude-opus-5": { "input": 5, "cacheRead": 0.5, "cacheWrite5m": 6.25, "cacheWrite1h": 10, "output": 25 },
            "claude-opus-5-fast": { "input": 30, "cacheRead": 3, "cacheWrite5m": 37.5, "cacheWrite1h": 60, "output": 150 }
          }
        }
        """;

    private static readonly PricingTable Table = PricingTable.Parse(Json);

    [Fact]
    public void Exact_name_wins()
    {
        var match = Table.Find("claude-opus-5-fast");

        Assert.Equal(PriceMatchKind.Exact, match.Kind);
        Assert.Equal("claude-opus-5-fast", match.ModelId);
    }

    [Fact]
    public void Dated_name_matches_prefix()
    {
        var match = Table.Find("claude-opus-5-20261001");

        Assert.Equal(PriceMatchKind.Prefix, match.Kind);
        Assert.Equal("claude-opus-5", match.ModelId);
    }

    [Fact]
    public void Longest_prefix_wins()
    {
        var match = Table.Find("claude-opus-5-fast-20261001");

        Assert.Equal(PriceMatchKind.Prefix, match.Kind);
        Assert.Equal("claude-opus-5-fast", match.ModelId);
    }

    [Theory]
    [InlineData("claude-opus-50")]
    [InlineData("claude-opus-5x")]
    public void Prefix_ends_at_segment_boundary(string model) =>
        Assert.Equal(PriceMatchKind.Default, Table.Find(model).Kind);

    [Theory]
    [InlineData("claude-opus-5-5")]
    [InlineData("claude-opus-5-5-20261001")]
    [InlineData("us.anthropic.claude-opus-5-5-v1:0")]
    public void Prefix_never_crosses_into_another_version(string model) =>
        Assert.Equal(PriceMatchKind.Default, Table.Find(model).Kind);

    [Fact]
    public void Contained_name_matches()
    {
        var match = Table.Find("us.anthropic.claude-opus-5-v1:0");

        Assert.Equal(PriceMatchKind.Contained, match.Kind);
        Assert.Equal("claude-opus-5", match.ModelId);
    }

    [Fact]
    public void Dots_count_as_separators()
    {
        var match = Table.Find("anthropic/claude-opus-5.fast");

        Assert.Equal("claude-opus-5-fast", match.ModelId);
    }

    [Theory]
    [InlineData("gpt-9")]
    [InlineData("<unattributed>")]
    [InlineData("")]
    public void Unknown_model_uses_default(string model)
    {
        var match = Table.Find(model);

        Assert.Equal(PriceMatchKind.Default, match.Kind);
        Assert.Equal("base", match.ModelId);
    }

    [Fact]
    public void Cost_sums_five_terms_per_million_tokens()
    {
        var price = Table.Find("claude-opus-5").Price;

        var cost = price.Cost(new TokenUsage(Input: 2_000_000, CacheRead: 1_000_000, CacheWrite5m: 1_000_000, CacheWrite1h: 1_000_000, Output: 500_000));

        Assert.Equal(10m + 0.5m + 6.25m + 10m + 12.5m, cost);
    }

    [Fact]
    public void Cost_is_exact_for_small_counts() =>
        Assert.Equal(0.00005m, Table.Find("claude-opus-5").Price.Cost(new TokenUsage(Input: 10)));

    [Fact]
    public void Missing_default_model_is_rejected() =>
        Assert.Throws<InvalidDataException>(() => PricingTable.Parse("""
            { "defaultModel": "gone", "models": { "base": { "input": 1, "cacheRead": 0.1, "cacheWrite5m": 1.25, "cacheWrite1h": 2, "output": 5 } } }
            """));

    [Fact]
    public void Broken_json_is_rejected() =>
        Assert.Throws<InvalidDataException>(() => PricingTable.Parse("{"));

    [Fact]
    public void Embedded_table_loads()
    {
        var table = PricingTable.LoadEmbedded();

        Assert.NotEmpty(table.ModelIds);
        Assert.Equal(PriceMatchKind.Default, table.Find("unknown").Kind);
        Assert.Equal("claude-sonnet-5-5", table.Find("unknown").ModelId);
    }

    [Fact]
    public void Every_embedded_model_matches_itself()
    {
        var table = PricingTable.LoadEmbedded();

        Assert.All(table.ModelIds, id =>
        {
            var match = table.Find(id);
            Assert.Equal(PriceMatchKind.Exact, match.Kind);
            Assert.Equal(id, match.ModelId);
        });
    }

    [Theory]
    [InlineData("claude-opus-5-5", 4, 0.20, 5, 8, 20)]
    [InlineData("claude-sonnet-5-5", 2, 0.10, 2.5, 4, 10)]
    [InlineData("claude-fable-5-1", 10, 0.25, 12.5, 20, 50)]
    [InlineData("claude-opus-5", 5, 0.50, 6.25, 10, 25)]
    [InlineData("claude-sonnet-4-6", 3, 0.30, 3.75, 6, 15)]
    [InlineData("claude-haiku-4-5", 1, 0.10, 1.25, 2, 5)]
    public void Embedded_prices_are_listed_explicitly(
        string model, double input, double cacheRead, double cacheWrite5m, double cacheWrite1h, double output)
    {
        var price = PricingTable.LoadEmbedded().Find(model).Price;

        Assert.Equal((decimal)input, price.Input);
        Assert.Equal((decimal)cacheRead, price.CacheRead);
        Assert.Equal((decimal)cacheWrite5m, price.CacheWrite5m);
        Assert.Equal((decimal)cacheWrite1h, price.CacheWrite1h);
        Assert.Equal((decimal)output, price.Output);
    }

    [Theory]
    [InlineData("claude-opus-5-5-20261001", "claude-opus-5-5")]
    [InlineData("claude-opus-4-20250514", "claude-opus-4")]
    [InlineData("claude-sonnet-4-5-20250929", "claude-sonnet-4-5")]
    public void Embedded_dated_names_resolve(string model, string expected) =>
        Assert.Equal(expected, PricingTable.LoadEmbedded().Find(model).ModelId);
}
