using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Tests;

public sealed class CodexUsagePayloadTests
{
    private static readonly DateTimeOffset SessionReset = DateTimeOffset.FromUnixTimeSeconds(1793664000);
    private static readonly DateTimeOffset WeekReset = DateTimeOffset.FromUnixTimeSeconds(1794096000);

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static ProviderMeter Meter(CodexUsage usage, string id) => usage.Meters.Single(meter => meter.Id == id);

    private static void AssertFullUsage(CodexUsage? usage)
    {
        Assert.NotNull(usage);
        Assert.Equal("plus", usage.Plan);
        Assert.Equal(["session", "weekly", "credit", "resets", "credit_balance"], usage.Meters.Select(meter => meter.Id));

        var session = Meter(usage, CodexUsagePayload.SessionMeter);
        Assert.Equal(42, session.Used);
        Assert.Equal(SessionReset, session.ResetAt);
        Assert.Equal(TimeSpan.FromHours(5), session.WindowLength);
        Assert.Equal("5 Stunden", session.Label);

        var week = Meter(usage, CodexUsagePayload.WeekMeter);
        Assert.Equal(5, week.Used);
        Assert.Equal(WeekReset, week.ResetAt);
        Assert.Equal(TimeSpan.FromDays(7), week.WindowLength);
        Assert.Equal("Woche", week.Label);

        var credit = Meter(usage, CodexUsagePayload.CreditMeter);
        Assert.Equal(32, credit.Used);
        Assert.Equal(MeterKind.Percent, credit.Kind);
        Assert.Equal(WeekReset, credit.ResetAt);
        Assert.Equal("8000 / 25000", credit.Text);

        var resets = Meter(usage, CodexUsagePayload.ResetsMeter);
        Assert.Equal(3, resets.Used);
        Assert.Equal(MeterKind.Count, resets.Kind);
        Assert.Equal("3 verfügbar", resets.Text);

        var balance = Meter(usage, CodexUsagePayload.BalanceMeter);
        Assert.Equal(1234, balance.Used);
        Assert.Equal(MeterKind.Count, balance.Kind);
        Assert.Equal("Premiumtoken", balance.Label);
        Assert.Null(balance.Text);
        Assert.Null(balance.Limit);
        Assert.Null(balance.ResetAt);
    }

    [Fact]
    public void Http_fixture_gives_all_meters() =>
        AssertFullUsage(CodexUsagePayload.ParseHttp(Fixture("codex-usage.json"), Language.German));

    [Fact]
    public void Rpc_fixture_gives_the_same_meters() =>
        AssertFullUsage(CodexUsagePayload.ParseRpc(Fixture("codex-rpc-limits.json"), "plus", Language.German));

    [Fact]
    public void Rpc_plan_falls_back_to_the_limits()
    {
        var usage = CodexUsagePayload.ParseRpc(Fixture("codex-rpc-limits.json"), null, Language.German);

        Assert.Equal("plus", usage!.Plan);
    }

    [Fact]
    public void Texts_follow_the_language()
    {
        var usage = CodexUsagePayload.ParseHttp(Fixture("codex-usage.json"), Language.English)!;

        Assert.Equal("Week", Meter(usage, CodexUsagePayload.WeekMeter).Label);
        Assert.Equal("Credit limit", Meter(usage, CodexUsagePayload.CreditMeter).Label);
        Assert.Equal("Premium tokens", Meter(usage, CodexUsagePayload.BalanceMeter).Label);
    }

    [Fact]
    public void Balance_is_shown_in_the_number_format_of_the_language()
    {
        var german = Meter(CodexUsagePayload.ParseHttp(Fixture("codex-usage.json"), Language.German)!, CodexUsagePayload.BalanceMeter);
        var english = Meter(CodexUsagePayload.ParseHttp(Fixture("codex-usage.json"), Language.English)!, CodexUsagePayload.BalanceMeter);
        var now = DateTimeOffset.UnixEpoch;

        Assert.Equal("1.234", UsageDisplay.Describe(german, new DisplayOptions(Language.German, TimeZoneInfo.Utc), now).Value);
        Assert.Equal("1,234", UsageDisplay.Describe(english, new DisplayOptions(Language.English, TimeZoneInfo.Utc), now).Value);
    }

    private const string Windows = "\"primary_window\":{\"used_percent\":3}";

    private static CodexUsage HttpWithCredits(string credits) =>
        CodexUsagePayload.ParseHttp("""{"rate_limit":{""" + Windows + """},"credits":""" + credits + "}", Language.German)!;

    private static CodexUsage RpcWithCredits(string credits) =>
        CodexUsagePayload.ParseRpc("""{"rateLimits":{"primary":{"usedPercent":3},"credits":""" + credits + "}}", null, Language.German)!;

    [Theory]
    [InlineData("\"1234.4\"", 1234)]
    [InlineData("\"1234.5\"", 1235)]
    [InlineData("1234.4", 1234)]
    [InlineData("\"7\"", 7)]
    [InlineData("\" 42 \"", 42)]
    public void Positive_balance_gives_a_rounded_count(string balance, double expected)
    {
        foreach (var usage in new[]
                 {
                     HttpWithCredits("""{"has_credits":true,"unlimited":false,"balance":""" + balance + "}"),
                     RpcWithCredits("""{"hasCredits":true,"unlimited":false,"balance":""" + balance + "}"),
                 })
        {
            var meter = Meter(usage, CodexUsagePayload.BalanceMeter);
            Assert.Equal(MeterKind.Count, meter.Kind);
            Assert.Equal(expected, meter.Used);
            Assert.Null(meter.Text);
        }
    }

    [Theory]
    [InlineData("\"balance\":\"1234\"")]
    [InlineData("\"balance\":null")]
    [InlineData("\"has_credits\":false,\"balance\":\"5\"")]
    public void Unlimited_wins_over_the_balance(string rest)
    {
        var usage = HttpWithCredits("""{"unlimited":true,""" + rest + "}");

        var meter = Meter(usage, CodexUsagePayload.BalanceMeter);
        Assert.Equal(MeterKind.Text, meter.Kind);
        Assert.Equal("Unbegrenzt", meter.Text);
        Assert.Null(meter.Used);
    }

    [Fact]
    public void Unlimited_is_read_from_the_rpc_as_well() =>
        Assert.Equal("Unbegrenzt", Meter(RpcWithCredits("""{"hasCredits":false,"unlimited":true,"balance":null}"""), CodexUsagePayload.BalanceMeter).Text);

    [Theory]
    [InlineData("\"balance\":null")]
    [InlineData("")]
    [InlineData("\"balance\":\"\"")]
    [InlineData("\"balance\":\"   \"")]
    [InlineData("\"balance\":\"0\"")]
    [InlineData("\"balance\":\"-3\"")]
    [InlineData("\"balance\":\"abc\"")]
    [InlineData("\"balance\":\"NaN\"")]
    [InlineData("\"balance\":\"Infinity\"")]
    [InlineData("\"balance\":{\"value\":5}")]
    public void Credits_without_a_usable_balance_are_available(string balance)
    {
        var separator = balance.Length > 0 ? "," : "";
        foreach (var usage in new[]
                 {
                     HttpWithCredits("""{"has_credits":true,"unlimited":false""" + separator + balance + "}"),
                     RpcWithCredits("""{"hasCredits":true,"unlimited":false""" + separator + balance + "}"),
                 })
        {
            var meter = Meter(usage, CodexUsagePayload.BalanceMeter);
            Assert.Equal(MeterKind.Text, meter.Kind);
            Assert.Equal("Verfügbar", meter.Text);
            Assert.Null(meter.Used);
        }
    }

    [Fact]
    public void Available_follows_the_language()
    {
        var usage = CodexUsagePayload.ParseHttp("""{"rate_limit":{""" + Windows + """},"credits":{"has_credits":true}}""", Language.English)!;

        Assert.Equal("Available", Meter(usage, CodexUsagePayload.BalanceMeter).Text);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"lots\"")]
    [InlineData("[1,2]")]
    [InlineData("{}")]
    [InlineData("""{"has_credits":false,"unlimited":false,"balance":"500"}""")]
    [InlineData("""{"has_credits":"true","unlimited":"true","balance":"500"}""")]
    [InlineData("""{"hasCredits":true,"balance":"500"}""")]
    public void Missing_or_broken_credits_give_no_meter_and_keep_the_windows(string credits)
    {
        var usage = HttpWithCredits(credits);

        Assert.Equal([CodexUsagePayload.SessionMeter], usage.Meters.Select(meter => meter.Id));
        Assert.Equal(3, usage.Meters[0].Used);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"lots\"")]
    [InlineData("[1,2]")]
    [InlineData("""{"hasCredits":"true","balance":"500"}""")]
    [InlineData("""{"has_credits":true,"balance":"500"}""")]
    public void Missing_or_broken_rpc_credits_give_no_meter_and_keep_the_windows(string credits)
    {
        var usage = RpcWithCredits(credits);

        Assert.Equal([CodexUsagePayload.SessionMeter], usage.Meters.Select(meter => meter.Id));
    }

    [Fact]
    public void Credits_alone_are_not_enough() =>
        Assert.Null(CodexUsagePayload.ParseHttp("""{"credits":{"has_credits":true,"balance":"5"}}""", Language.German));

    [Fact]
    public void Week_arriving_as_primary_is_sorted_by_length()
    {
        const string json = """
            {"rate_limit":{
              "primary_window":{"used_percent":70,"limit_window_seconds":604800},
              "secondary_window":{"used_percent":10,"limit_window_seconds":18000}}}
            """;

        var usage = CodexUsagePayload.ParseHttp(json, Language.German)!;

        Assert.Equal(10, Meter(usage, CodexUsagePayload.SessionMeter).Used);
        Assert.Equal(70, Meter(usage, CodexUsagePayload.WeekMeter).Used);
    }

    [Theory]
    [InlineData(300, 10080, 300, 10080)]
    [InlineData(10080, 300, 300, 10080)]
    [InlineData(60, 1440, 60, 1440)]
    [InlineData(1440, 60, 60, 1440)]
    [InlineData(10080, 43200, 10080, 43200)]
    public void ByLength_sorts_two_windows(int primary, int secondary, int session, int week)
    {
        var (first, second) = CodexUsagePayload.ByLength(new CodexWindow(1, primary, null), new CodexWindow(2, secondary, null));

        Assert.Equal(session, first?.Minutes);
        Assert.Equal(week, second?.Minutes);
    }

    [Theory]
    [InlineData(10079, false)]
    [InlineData(10080, true)]
    [InlineData(43200, true)]
    public void ByLength_places_a_single_primary_window_at_the_week_limit(int minutes, bool isWeek)
    {
        var window = new CodexWindow(1, minutes, null);

        var (session, week) = CodexUsagePayload.ByLength(window, null);

        Assert.Equal(isWeek ? null : window, session);
        Assert.Equal(isWeek ? window : null, week);
    }

    [Fact]
    public void ByLength_places_a_single_secondary_window_by_length()
    {
        var window = new CodexWindow(1, 300, null);

        Assert.Equal((window, (CodexWindow?)null), CodexUsagePayload.ByLength(null, window));
    }

    [Fact]
    public void ByLength_keeps_the_order_without_lengths()
    {
        var primary = new CodexWindow(1, null, null);
        var secondary = new CodexWindow(2, null, null);

        Assert.Equal((primary, secondary), CodexUsagePayload.ByLength(primary, secondary));
        Assert.Equal((null, secondary), CodexUsagePayload.ByLength(null, secondary));
        Assert.Equal((primary, null), CodexUsagePayload.ByLength(primary, null));
    }

    [Fact]
    public void ByLength_without_windows_gives_nothing() =>
        Assert.Equal((null, null), CodexUsagePayload.ByLength(null, null));

    [Theory]
    [InlineData(60, "1 Stunden")]
    [InlineData(1440, "1 Tage")]
    [InlineData(43200, "30 Tage")]
    public void Other_lengths_name_their_real_window(int minutes, string label)
    {
        var json = """{"rate_limit":{"primary_window":{"used_percent":1,"limit_window_seconds":""" + (minutes * 60) + "}}}";

        var usage = CodexUsagePayload.ParseHttp(json, Language.German)!;

        Assert.Equal(label, usage.Meters[0].Label);
    }

    [Fact]
    public void Missing_length_uses_the_default_label()
    {
        const string json = """{"rateLimits":{"secondary":{"usedPercent":9}}}""";

        var usage = CodexUsagePayload.ParseRpc(json, null, Language.German)!;

        Assert.Equal("Woche", Meter(usage, CodexUsagePayload.WeekMeter).Label);
        Assert.Null(usage.Meters[0].WindowLength);
    }

    [Fact]
    public void Unknown_fields_are_ignored()
    {
        const string json = """{"new":{"a":[1]},"rate_limit":{"new":true,"primary_window":{"used_percent":3,"new":"x"}}}""";

        Assert.Equal(3, CodexUsagePayload.ParseHttp(json, Language.German)!.Meters[0].Used);
    }

    [Fact]
    public void Missing_extras_leave_only_the_windows()
    {
        const string json = """{"rate_limit":{"primary_window":{"used_percent":3}},"spend_control":null,"rate_limit_reset_credits":null}""";

        var usage = CodexUsagePayload.ParseHttp(json, Language.German)!;

        Assert.Equal([CodexUsagePayload.SessionMeter], usage.Meters.Select(meter => meter.Id));
        Assert.Null(usage.Plan);
    }

    [Fact]
    public void Credit_meter_alone_is_enough()
    {
        const string json = """{"spend_control":{"individual_limit":{"used_percent":12}}}""";

        var usage = CodexUsagePayload.ParseHttp(json, Language.German)!;

        Assert.Equal(CodexUsagePayload.CreditMeter, usage.Meters.Single().Id);
        Assert.Null(usage.Meters[0].Text);
    }

    [Theory]
    [InlineData("\"12.5\"", "\"100\"", "12.5 / 100")]
    [InlineData("12.5", "100", "12.5 / 100")]
    [InlineData("\"abc\"", "\"100\"", null)]
    public void Credit_amounts_are_read_invariantly(string used, string limit, string? text)
    {
        var json = """{"rateLimits":{"individualLimit":{"used":""" + used + ""","limit":""" + limit + ""","remainingPercent":80}}}""";

        var usage = CodexUsagePayload.ParseRpc(json, null, Language.German)!;

        Assert.Equal(20, usage.Meters[0].Used);
        Assert.Equal(text, usage.Meters[0].Text);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"rate_limit":{"primary_window":{"used_percent":"high"}}}""")]
    [InlineData("""{"rate_limit_reset_credits":{"available_count":2}}""")]
    public void Unusable_responses_give_null(string json) =>
        Assert.Null(CodexUsagePayload.ParseHttp(json, Language.German));

    [Fact]
    public void Absurd_reset_time_is_dropped()
    {
        const string json = """{"rate_limit":{"primary_window":{"used_percent":3,"reset_at":1e30}}}""";

        Assert.Null(CodexUsagePayload.ParseHttp(json, Language.German)!.Meters[0].ResetAt);
    }
}
