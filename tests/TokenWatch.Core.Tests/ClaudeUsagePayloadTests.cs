using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Tests;

public sealed class ClaudeUsagePayloadTests
{
    private static IReadOnlyList<ProviderMeter> Parse(string json) =>
        ClaudeUsagePayload.Parse(json, Language.German)!;

    private static ProviderMeter? Find(string json, string id) =>
        ClaudeUsagePayload.Parse(json, Language.German)?.SingleOrDefault(meter => meter.Id == id);

    [Fact]
    public void Real_response_gives_five_hours_and_week()
    {
        var meters = Parse(File.ReadAllText(Path.Combine("Fixtures", "claude-usage-real.json")));

        Assert.Equal(["five_hour", "seven_day"], meters.Select(meter => meter.Id));
        Assert.Equal(23, meters[0].Used);
        Assert.Equal(TimeSpan.FromHours(5), meters[0].WindowLength);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 14, 30, 0, TimeSpan.Zero), meters[0].ResetAt);
        Assert.Equal(12, meters[1].Used);
        Assert.Equal(TimeSpan.FromDays(7), meters[1].WindowLength);
        Assert.All(meters, meter => Assert.False(meter.ContinuesPastLimit));
    }

    [Fact]
    public void Object_form_alone_is_enough()
    {
        var meter = Find("""{"five_hour":{"utilization":41.5,"resets_at":"2026-11-02T14:30:00+00:00"}}""", "five_hour")!;

        Assert.Equal(MeterKind.Percent, meter.Kind);
        Assert.Equal(41.5, meter.Used);
    }

    [Fact]
    public void List_form_maps_all_kinds()
    {
        var meters = Parse("""
            {"limits":[
              {"kind":"session","percent":41,"resets_at":"2026-11-02T14:30:00+00:00"},
              {"kind":"weekly_all","percent":31,"resets_at":"2026-11-07T23:00:00+00:00"},
              {"kind":"weekly_scoped","percent":9,"resets_at":"2026-11-07T23:00:00+00:00","scope":{"model":{"display_name":"Sonnet 5.5"}}},
              {"kind":"weekly_scoped","percent":8,"scope":{"model":{"display_name":"Fable"}}},
              {"kind":"weekly_scoped","percent":7,"scope":{"model":{"display_name":"Claude Opus"}}}
            ]}
            """);

        Assert.Equal(
            ["five_hour", "seven_day", "seven_day_sonnet", "seven_day_fable", "seven_day_opus"],
            meters.Select(meter => meter.Id));
        Assert.Equal([41d, 31d, 9d, 8d, 7d], meters.Select(meter => meter.Used!.Value));
    }

    [Fact]
    public void Object_form_wins_over_list_form()
    {
        var meter = Find(
            """{"five_hour":{"utilization":41},"limits":[{"kind":"session","percent":99}]}""",
            "five_hour")!;

        Assert.Equal(41, meter.Used);
    }

    [Theory]
    [InlineData("seven_day_sonnet")]
    [InlineData("seven_day_fable")]
    public void Sonnet_and_fable_need_percent_or_reset(string id)
    {
        Assert.Null(Find($$$"""{"{{{id}}}":{"utilization":0,"resets_at":null}}""", id));
        Assert.NotNull(Find($$$"""{"{{{id}}}":{"utilization":1,"resets_at":null}}""", id));
        Assert.NotNull(Find($$$"""{"{{{id}}}":{"utilization":0,"resets_at":"2026-11-07T23:00:00+00:00"}}""", id));
    }

    [Fact]
    public void Opus_needs_percent()
    {
        Assert.Null(Find("""{"seven_day_opus":{"utilization":0,"resets_at":"2026-11-07T23:00:00+00:00"}}""", "seven_day_opus"));
        Assert.NotNull(Find("""{"seven_day_opus":{"utilization":0.5}}""", "seven_day_opus"));
    }

    [Fact]
    public void Meter_rules_apply_to_list_form_too()
    {
        var json = """
            {"limits":[
              {"kind":"weekly_scoped","percent":0,"resets_at":"2026-11-07T23:00:00+00:00","scope":{"model":{"display_name":"Opus"}}},
              {"kind":"weekly_scoped","percent":0,"scope":{"model":{"display_name":"Sonnet"}}}
            ]}
            """;

        Assert.Null(ClaudeUsagePayload.Parse(json, Language.German));
    }

    [Fact]
    public void Extra_usage_lets_all_meters_continue()
    {
        var meters = Parse("""
            {"five_hour":{"utilization":41},"seven_day":{"utilization":31},"extra_usage":{"is_enabled":true}}
            """);

        Assert.All(meters, meter => Assert.True(meter.ContinuesPastLimit));
    }

    [Fact]
    public void Reset_jitter_around_a_minute_is_no_change()
    {
        var one = Find("""{"five_hour":{"utilization":1,"resets_at":"2026-11-02T21:49:59.650159+00:00"}}""", "five_hour");
        var two = Find("""{"five_hour":{"utilization":1,"resets_at":"2026-11-02T21:50:00.000000+00:00"}}""", "five_hour");

        Assert.Equal(one, two);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 21, 50, 0, TimeSpan.Zero), one!.ResetAt);
    }

    [Fact]
    public void Labels_follow_the_language()
    {
        var json = """{"five_hour":{"utilization":1},"seven_day":{"utilization":1}}""";

        Assert.Equal(["5 Stunden", "Woche"], ClaudeUsagePayload.Parse(json, Language.German)!.Select(meter => meter.Label));
        Assert.Equal(["5 hours", "Week"], ClaudeUsagePayload.Parse(json, Language.English)!.Select(meter => meter.Label));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"five_hour":null,"limits":null}""")]
    [InlineData("""{"five_hour":{"utilization":"viel"}}""")]
    [InlineData("""{"limits":[{"kind":"new_kind","percent":5},7]}""")]
    public void Unusable_response_gives_null(string json) =>
        Assert.Null(ClaudeUsagePayload.Parse(json, Language.German));

    [Fact]
    public void Unknown_fields_and_bad_reset_are_ignored()
    {
        var meter = Find("""{"tangelo":{"x":1},"five_hour":{"utilization":5,"resets_at":"bald","y":[1]}}""", "five_hour")!;

        Assert.Equal(5, meter.Used);
        Assert.Null(meter.ResetAt);
    }
}
