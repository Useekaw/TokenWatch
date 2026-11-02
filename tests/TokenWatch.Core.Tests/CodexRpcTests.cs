using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Tests;

public sealed class CodexRpcTests
{
    private const string Initialized = """{"id":1,"result":{"userAgent":"codex/0.166.0"}}""";
    private const string Limits = """{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":4}}}}""";
    private const string Account = """{"id":3,"result":{"account":{"type":"chatgpt","email":"a@example.com","planType":"plus"},"requiresOpenaiAuth":true}}""";

    // Both answers as sent by codex-cli 0.166.0 without a sign-in.
    private const string LimitsSignedOut = """{"id":2,"error":{"code":-32600,"message":"codex account authentication required to read rate limits"}}""";
    private const string AccountSignedOut = """{"id":3,"result":{"account":null,"requiresOpenaiAuth":true}}""";

    private static async Task<(CodexRpcReading Reading, string[] Sent)> Exchange(params string[] lines)
    {
        var input = new StringWriter();
        var output = new StringReader(string.Join('\n', lines));

        var reading = await CodexRpc.ExchangeAsync(input, output, NullLogger.Instance, CancellationToken.None);

        return (reading, input.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task Requests_follow_the_protocol()
    {
        var (_, sent) = await Exchange(Initialized, Limits, Account);

        Assert.Equal(4, sent.Length);

        var messages = sent.Select(line => JsonDocument.Parse(line).RootElement).ToList();
        Assert.Equal("initialize", messages[0].GetProperty("method").GetString());
        Assert.Equal("tokenwatch", messages[0].GetProperty("params").GetProperty("clientInfo").GetProperty("name").GetString());
        Assert.Equal("initialized", messages[1].GetProperty("method").GetString());
        Assert.False(messages[1].TryGetProperty("id", out _));
        Assert.Equal("account/rateLimits/read", messages[2].GetProperty("method").GetString());
        Assert.False(messages[2].TryGetProperty("params", out _));
        Assert.Equal("account/read", messages[3].GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Object, messages[3].GetProperty("params").ValueKind);
    }

    [Fact]
    public async Task Answers_give_limits_and_plan()
    {
        var (reading, _) = await Exchange(Initialized, Limits, Account);

        Assert.Contains("usedPercent", reading.LimitsJson);
        Assert.Equal("plus", reading.Plan);
        Assert.False(reading.SignedOut);
    }

    [Fact]
    public async Task Answers_are_matched_by_id_in_any_order()
    {
        var (reading, _) = await Exchange(Initialized, Account, Limits);

        Assert.Contains("usedPercent", reading.LimitsJson);
        Assert.Equal("plus", reading.Plan);
    }

    [Fact]
    public async Task Notifications_and_noise_are_skipped()
    {
        var (reading, _) = await Exchange(
            """{"method":"configWarning","params":{"summary":"x"}}""",
            "not json",
            "[1,2]",
            Initialized,
            """{"method":"remoteControl/status/changed","params":{}}""",
            """{"id":2,"method":"server/request","params":{}}""",
            """{"id":"text","result":{}}""",
            """{"id":9,"result":{}}""",
            Limits,
            Account);

        Assert.Equal("""{"rateLimits":{"primary":{"usedPercent":4}}}""", reading.LimitsJson);
    }

    [Fact]
    public async Task Null_account_with_auth_required_is_signed_out()
    {
        var (reading, _) = await Exchange(Initialized, LimitsSignedOut, AccountSignedOut);

        Assert.True(reading.SignedOut);
        Assert.Null(reading.LimitsJson);
    }

    [Fact]
    public async Task Same_error_code_with_an_account_is_not_signed_out()
    {
        var (reading, _) = await Exchange(Initialized, LimitsSignedOut, Account);

        Assert.False(reading.SignedOut);
        Assert.Null(reading.LimitsJson);
    }

    [Fact]
    public async Task Error_on_account_read_is_not_signed_out()
    {
        var (reading, _) = await Exchange(Initialized, LimitsSignedOut, """{"id":3,"error":{"code":-32600,"message":"x"}}""");

        Assert.False(reading.SignedOut);
    }

    [Fact]
    public async Task Null_account_without_auth_required_is_not_signed_out()
    {
        var (reading, _) = await Exchange(Initialized, LimitsSignedOut, """{"id":3,"result":{"account":null,"requiresOpenaiAuth":false}}""");

        Assert.False(reading.SignedOut);
    }

    [Fact]
    public async Task Closed_stream_gives_an_empty_reading()
    {
        var (reading, _) = await Exchange(Initialized);

        Assert.Null(reading.LimitsJson);
        Assert.False(reading.SignedOut);
    }
}
