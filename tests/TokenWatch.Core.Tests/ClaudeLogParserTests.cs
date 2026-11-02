using System.Text;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;

namespace TokenWatch.Core.Tests;

public sealed class ClaudeLogParserTests
{
    private static ClaudeLogEntry? Parse(string line) => ClaudeLogParser.Parse(Encoding.UTF8.GetBytes(line));

    private const string Full = """
        {"type":"assistant","timestamp":"2026-11-02T10:00:00.123Z","requestId":"req_1","message":{"id":"msg_1","model":"claude-opus-5-5","usage":{"input_tokens":1,"output_tokens":2,"cache_read_input_tokens":3,"cache_creation_input_tokens":9,"cache_creation":{"ephemeral_5m_input_tokens":4,"ephemeral_1h_input_tokens":5}}}}
        """;

    [Fact]
    public void Reads_all_fields()
    {
        var entry = Parse(Full)!;

        Assert.Equal("claude-opus-5-5", entry.Model);
        Assert.Equal("msg_1|req_1", entry.Key);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 10, 0, 0, 123, TimeSpan.Zero), entry.Timestamp);
        Assert.Equal(new TokenUsage(Input: 1, CacheRead: 3, CacheWrite5m: 4, CacheWrite1h: 5, Output: 2), entry.Usage);
    }

    [Fact]
    public void Without_cache_split_the_total_counts_as_5m()
    {
        var entry = Parse("""
            {"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":{"model":"m","usage":{"cache_creation_input_tokens":9}}}
            """)!;

        Assert.Equal(9, entry.Usage.CacheWrite5m);
        Assert.Equal(0, entry.Usage.CacheWrite1h);
    }

    [Theory]
    [InlineData("""{"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":{"id":"m","model":"m","usage":{}}}""")]
    [InlineData("""{"type":"assistant","timestamp":"2026-11-02T10:00:00Z","requestId":"r","message":{"model":"m","usage":{}}}""")]
    public void Without_both_ids_there_is_no_key(string line) =>
        Assert.Null(Parse(line)!.Key);

    [Fact]
    public void Unattributed_is_kept() =>
        Assert.Equal("<unattributed>", Parse(Full.Replace("claude-opus-5-5", "<unattributed>"))!.Model);

    [Fact]
    public void Other_models_in_angle_brackets_are_skipped() =>
        Assert.Null(Parse(Full.Replace("claude-opus-5-5", "<synthetic>")));

    [Theory]
    [InlineData("")]
    [InlineData("kaputt \"assistant\"")]
    [InlineData("[\"assistant\"]")]
    [InlineData("""{"type":"user","message":{"model":"m","usage":{}},"x":"assistant"}""")]
    [InlineData("""{"type":"assistant","message":{"model":"m","usage":{}}}""")]
    [InlineData("""{"type":"assistant","timestamp":"bald","message":{"model":"m","usage":{}}}""")]
    [InlineData("""{"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":{"usage":{}}}""")]
    [InlineData("""{"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":{"model":"m"}}""")]
    [InlineData("""{"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":"text"}""")]
    public void Unusable_lines_give_null(string line) =>
        Assert.Null(Parse(line));

    [Fact]
    public void Odd_token_values_count_as_zero()
    {
        var entry = Parse("""
            {"type":"assistant","timestamp":"2026-11-02T10:00:00Z","message":{"model":"m","usage":{"input_tokens":"viel","output_tokens":7}}}
            """)!;

        Assert.Equal(new TokenUsage(Output: 7), entry.Usage);
    }
}
