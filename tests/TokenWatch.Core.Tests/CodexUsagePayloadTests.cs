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
        Assert.Equal(["session", "weekly", "credit", "resets"], usage.Meters.Select(meter => meter.Id));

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
    }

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
