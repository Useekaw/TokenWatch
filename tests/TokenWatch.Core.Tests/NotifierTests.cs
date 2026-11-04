using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Notifications;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class NotifierTests : IDisposable
{
    private const string FiveHour = "five_hour";
    private const string Week = "seven_day";

    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    private static readonly NoticeSettings On = new(Enabled: true, ThresholdMode.SeventyNinety, Reset: true, UnderUse: true);
    private static readonly NoticeSettings NoUnderUse = On with { UnderUse = false };

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private Notifier New(Language language = Language.German) => new(new ThresholdStore(_paths), language);

    private static ProviderMeter Meter(
        double used,
        string id = FiveHour,
        DateTimeOffset? resetAt = null,
        TimeSpan? window = null,
        MeterKind kind = MeterKind.Percent) =>
        new(id, id == Week ? "Woche" : "5 Stunden", kind) { Used = used, ResetAt = resetAt, WindowLength = window };

    private static Dictionary<ToolId, ProviderState> States(params ProviderMeter[] meters) => new()
    {
        [ToolId.Claude] = new ProviderState(
            ToolId.Claude,
            new ProviderUsageSnapshot("Max", meters, Now, meters.FirstOrDefault()?.Id),
            RefreshOutcomeKind.Changed,
            null,
            Now,
            null,
            IsConfigured: true),
    };

    private static IReadOnlyList<Notice> Feed(
        Notifier notifier,
        double used,
        DateTimeOffset at,
        NoticeSettings? settings = null,
        DateTimeOffset? resetAt = null) =>
        notifier.Evaluate(States(Meter(used, resetAt: resetAt)), settings ?? NoUnderUse, at);

    // A first look below every threshold, so later crossings count.
    private Notifier Primed(double used = 0)
    {
        var notifier = New();
        Assert.Empty(Feed(notifier, used, Now));
        return notifier;
    }

    [Fact]
    public void First_look_below_the_thresholds_gives_nothing() =>
        Assert.Empty(Feed(New(), 50, Now));

    [Fact]
    public void Crossing_70_gives_one_notice()
    {
        var notice = Assert.Single(Feed(Primed(), 72, Now.AddMinutes(1)));

        Assert.Equal(ToolId.Claude, notice.Tool);
        Assert.Equal(NoticeKind.Threshold, notice.Kind);
        Assert.Equal("Claude: 5 Stunden über 70 %", notice.Title);
        Assert.Equal("Aktuell 72 %", notice.Body);
    }

    [Fact]
    public void Exactly_70_fires_and_just_below_does_not()
    {
        var notifier = Primed();

        Assert.Empty(Feed(notifier, 69.9, Now.AddMinutes(1)));
        Assert.Single(Feed(notifier, 70, Now.AddMinutes(2)));
    }

    [Fact]
    public void Staying_above_does_not_repeat()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now.AddMinutes(1));

        Assert.Empty(Feed(notifier, 75, Now.AddMinutes(2)));
        Assert.Empty(Feed(notifier, 72, Now.AddHours(4)));
    }

    [Fact]
    public void A_jump_over_both_thresholds_reports_the_highest_and_marks_both()
    {
        var notifier = Primed();

        var notice = Assert.Single(Feed(notifier, 93, Now.AddMinutes(1)));

        Assert.Equal("Claude: 5 Stunden über 90 %", notice.Title);
        Assert.Empty(Feed(notifier, 95, Now.AddMinutes(2)));
    }

    [Fact]
    public void Body_names_the_reset_when_known()
    {
        var notice = Assert.Single(Feed(Primed(), 72, Now.AddMinutes(1), resetAt: Now.AddMinutes(81)));

        Assert.Equal("Aktuell 72 %, Reset in 1 Std. 20 Min.", notice.Body);
    }

    [Fact]
    public void Six_minutes_below_threshold_minus_5_re_arms_it()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now);

        Feed(notifier, 64.9, Now.AddHours(3));
        Feed(notifier, 64.9, Now.AddHours(3).AddMinutes(6));

        Assert.Single(Feed(notifier, 71, Now.AddHours(3).AddMinutes(7)));
    }

    [Fact]
    public void Exactly_threshold_minus_5_does_not_re_arm()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now);

        Feed(notifier, 65, Now.AddHours(3));
        Feed(notifier, 65, Now.AddHours(3).AddMinutes(10));

        Assert.Empty(Feed(notifier, 71, Now.AddHours(3).AddMinutes(11)));
    }

    [Fact]
    public void Just_under_six_minutes_below_does_not_re_arm()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now);

        Feed(notifier, 60, Now.AddHours(3));
        Feed(notifier, 60, Now.AddHours(3).AddMinutes(6).AddSeconds(-1));

        Assert.Empty(Feed(notifier, 71, Now.AddHours(3).AddMinutes(6).AddSeconds(30)));
    }

    [Fact]
    public void A_value_back_above_restarts_the_six_minutes()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now);
        var start = Now.AddHours(3);

        Feed(notifier, 60, start);
        Feed(notifier, 66, start.AddMinutes(3));
        Feed(notifier, 60, start.AddMinutes(4));
        Feed(notifier, 60, start.AddMinutes(9));

        Assert.Empty(Feed(notifier, 71, start.AddMinutes(9).AddSeconds(30)));
        Feed(notifier, 60, start.AddMinutes(10));
        Feed(notifier, 60, start.AddMinutes(16));
        Assert.Single(Feed(notifier, 71, start.AddMinutes(17)));
    }

    [Fact]
    public void The_same_threshold_waits_three_hours_and_then_fires_if_still_above()
    {
        var notifier = Primed();
        Feed(notifier, 72, Now);
        Feed(notifier, 60, Now.AddMinutes(1));
        Feed(notifier, 60, Now.AddMinutes(7));

        Assert.Empty(Feed(notifier, 75, Now.AddHours(3).AddSeconds(-1)));
        Assert.Single(Feed(notifier, 75, Now.AddHours(3)));
    }

    [Fact]
    public void First_start_above_a_threshold_counts_it_as_reported()
    {
        var notifier = New();

        Assert.Empty(Feed(notifier, 80, Now));
        Assert.Empty(Feed(notifier, 85, Now.AddMinutes(1)));

        var notice = Assert.Single(Feed(notifier, 91, Now.AddMinutes(2)));
        Assert.Equal("Claude: 5 Stunden über 90 %", notice.Title);
    }

    [Fact]
    public void A_restart_does_not_report_again()
    {
        Assert.Single(Feed(Primed(), 72, Now.AddMinutes(1)));

        Assert.Empty(Feed(New(), 73, Now.AddMinutes(2)));
    }

    [Fact]
    public void State_lives_in_thresholds_json()
    {
        Feed(Primed(), 72, Now.AddMinutes(1));

        Assert.True(File.Exists(Path.Combine(_paths.Root, "thresholds.json")));
    }

    [Fact]
    public void A_broken_state_file_counts_as_a_first_start()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Thresholds, "{ broken");

        Assert.Empty(Feed(New(), 95, Now));
        Assert.True(File.Exists(_paths.Thresholds + ".corrupt"));
    }

    [Fact]
    public void Every_ten_mode_reports_the_highest_crossed_step()
    {
        var notifier = New();
        var tens = NoUnderUse with { Mode = ThresholdMode.EveryTen };
        Assert.Empty(Feed(notifier, 0, Now, tens));

        Assert.Equal("Claude: 5 Stunden über 30 %", Assert.Single(Feed(notifier, 35, Now.AddMinutes(1), tens)).Title);
        Assert.Equal("Claude: 5 Stunden über 40 %", Assert.Single(Feed(notifier, 41, Now.AddMinutes(2), tens)).Title);
        Assert.Empty(Feed(notifier, 49, Now.AddMinutes(3), tens));
    }

    [Fact]
    public void Every_ten_mode_stops_at_90()
    {
        var notifier = Primed(95);
        var tens = NoUnderUse with { Mode = ThresholdMode.EveryTen };

        Assert.Empty(Feed(notifier, 100, Now.AddMinutes(1), tens));
    }

    [Fact]
    public void Switching_the_mode_does_not_report_steps_already_passed()
    {
        var notifier = Primed(55);
        var tens = NoUnderUse with { Mode = ThresholdMode.EveryTen };

        Assert.Empty(Feed(notifier, 56, Now.AddMinutes(1), tens));
        Assert.Equal("Claude: 5 Stunden über 60 %", Assert.Single(Feed(notifier, 61, Now.AddMinutes(2), tens)).Title);
    }

    [Fact]
    public void Each_percent_meter_counts_on_its_own()
    {
        var notifier = New();
        notifier.Evaluate(States(Meter(0), Meter(0, Week)), NoUnderUse, Now);

        var notices = notifier.Evaluate(States(Meter(75), Meter(91, Week)), NoUnderUse, Now.AddMinutes(1));

        Assert.Equal(["Claude: 5 Stunden über 70 %", "Claude: Woche über 90 %"], notices.Select(notice => notice.Title));
    }

    [Theory]
    [InlineData(MeterKind.Money)]
    [InlineData(MeterKind.Count)]
    public void Meters_other_than_percent_give_nothing(MeterKind kind)
    {
        var notifier = New();
        notifier.Evaluate(States(Meter(0, kind: kind) with { Limit = 100 }), NoUnderUse, Now);

        Assert.Empty(notifier.Evaluate(States(Meter(95, kind: kind) with { Limit = 100 }), NoUnderUse, Now.AddMinutes(1)));
    }

    [Fact]
    public void A_tool_without_values_gives_nothing()
    {
        var states = new Dictionary<ToolId, ProviderState>
        {
            [ToolId.Codex] = new(ToolId.Codex, null, RefreshOutcomeKind.NeedsCredential, null, null, null, IsConfigured: false),
        };

        Assert.Empty(New().Evaluate(states, On, Now));
    }

    [Fact]
    public void Switched_off_notices_give_nothing_and_count_as_reported()
    {
        var notifier = Primed();
        var off = NoUnderUse with { Enabled = false };

        Assert.Empty(Feed(notifier, 75, Now.AddMinutes(1), off));
        Assert.Empty(Feed(notifier, 76, Now.AddMinutes(2)));
    }

    [Fact]
    public void English_texts_follow_the_language()
    {
        var notifier = New(Language.English);
        Feed(notifier, 0, Now);

        var notice = Assert.Single(Feed(notifier, 72, Now.AddMinutes(1), resetAt: Now.AddMinutes(81)));

        Assert.Equal("Claude: 5 Stunden above 70%", notice.Title);
        Assert.Equal("Now 72%, reset in 1h 20m", notice.Body);
    }

    [Fact]
    public void Muted_tools_give_nothing_and_do_not_count_as_reported()
    {
        var notifier = Primed();
        notifier.Mute(ToolId.Claude, until: null);

        Assert.Empty(Feed(notifier, 75, Now.AddMinutes(1)));

        notifier.Unmute(ToolId.Claude);
        Assert.Single(Feed(notifier, 76, Now.AddMinutes(2)));
    }

    [Fact]
    public void Re_arming_goes_on_while_muted()
    {
        var notifier = Primed();
        Feed(notifier, 75, Now);
        notifier.Mute(ToolId.Claude, until: null);

        Feed(notifier, 60, Now.AddHours(3));
        Feed(notifier, 60, Now.AddHours(3).AddMinutes(6));
        notifier.Unmute(ToolId.Claude);

        Assert.Single(Feed(notifier, 75, Now.AddHours(3).AddMinutes(7)));
    }

    [Fact]
    public void Muting_lasts_until_the_reset_of_the_tray_meter()
    {
        var reset = Now.AddHours(2);
        var notifier = Primed();
        var state = States(Meter(10, resetAt: reset))[ToolId.Claude];
        notifier.Mute(ToolId.Claude, state);

        Assert.True(notifier.IsMuted(ToolId.Claude, state, reset.AddSeconds(-1)));
        Assert.Empty(Feed(notifier, 75, reset.AddSeconds(-1), resetAt: reset));
        Assert.False(notifier.IsMuted(ToolId.Claude, state, reset));
    }

    [Fact]
    public void Muting_without_a_reset_time_lasts_until_switched_off()
    {
        var notifier = Primed();
        var state = States(Meter(10))[ToolId.Claude];
        notifier.Mute(ToolId.Claude, state);

        Assert.True(notifier.IsMuted(ToolId.Claude, state, Now.AddDays(30)));
        Assert.Empty(Feed(notifier, 75, Now.AddDays(30)));
    }

    [Fact]
    public void When_muting_ends_with_the_reset_the_reset_notice_still_comes()
    {
        var reset = Now.AddHours(2);
        var notifier = New();
        Feed(notifier, 100, Now, resetAt: reset);
        notifier.Mute(ToolId.Claude, reset);

        var notice = Assert.Single(Feed(notifier, 0, reset.AddSeconds(1), resetAt: reset.AddHours(5)));

        Assert.Equal(NoticeKind.Reset, notice.Kind);
    }

    [Fact]
    public void A_new_window_ends_muting_even_before_the_clock_reaches_the_reset()
    {
        var reset = Now.AddHours(2);
        var notifier = New();
        Feed(notifier, 100, Now, resetAt: reset);
        notifier.Mute(ToolId.Claude, reset);

        Assert.Single(Feed(notifier, 0, reset.AddSeconds(-30), resetAt: reset.AddHours(5)));
    }

    [Fact]
    public void A_change_of_the_tray_meter_does_not_end_muting()
    {
        var reset = Now.AddHours(2);
        var notifier = Primed();
        notifier.Mute(ToolId.Claude, States(Meter(10, resetAt: reset))[ToolId.Claude]);

        var weekFirst = States(Meter(10, Week, resetAt: Now.AddDays(3)), Meter(10, resetAt: reset))[ToolId.Claude];

        Assert.True(notifier.IsMuted(ToolId.Claude, weekFirst, Now.AddMinutes(1)));
    }

    [Fact]
    public void An_unchanged_state_is_not_written_again()
    {
        var notifier = Primed();
        File.Delete(_paths.Thresholds);

        Feed(notifier, 0, Now.AddMinutes(1));

        Assert.False(File.Exists(_paths.Thresholds));
    }

    [Fact]
    public void Muting_survives_a_restart()
    {
        Primed().Mute(ToolId.Claude, until: null);

        var state = States(Meter(10))[ToolId.Claude];
        Assert.True(New().IsMuted(ToolId.Claude, state, Now));
    }

    [Fact]
    public void Muted_tools_give_no_reset_notice()
    {
        var notifier = New();
        Feed(notifier, 100, Now);
        notifier.Mute(ToolId.Claude, until: null);

        Assert.Empty(Feed(notifier, 10, Now.AddMinutes(1)));
    }

    [Fact]
    public void Falling_below_99_after_the_limit_gives_a_reset_notice()
    {
        var notifier = Primed(100);

        var notice = Assert.Single(Feed(notifier, 98.9, Now.AddMinutes(1)));

        Assert.Equal(NoticeKind.Reset, notice.Kind);
        Assert.Equal("Claude: Limit wieder frei", notice.Title);
        Assert.Equal("5 Stunden zurückgesetzt", notice.Body);
    }

    [Fact]
    public void Exactly_99_after_the_limit_is_not_a_reset_yet()
    {
        var notifier = Primed(100);

        Assert.Empty(Feed(notifier, 99, Now.AddMinutes(1)));
        Assert.Single(Feed(notifier, 98, Now.AddMinutes(2)));
    }

    [Fact]
    public void Just_below_100_is_not_the_limit()
    {
        var notifier = Primed(99.9);

        Assert.Empty(Feed(notifier, 10, Now.AddMinutes(1)));
    }

    [Fact]
    public void Reset_notices_name_every_meter_in_one_message()
    {
        var notifier = New();
        notifier.Evaluate(States(Meter(100), Meter(100, Week)), NoUnderUse, Now);

        var notice = Assert.Single(notifier.Evaluate(States(Meter(5), Meter(40, Week)), NoUnderUse, Now.AddMinutes(1)));

        Assert.Equal("5 Stunden, Woche zurückgesetzt", notice.Body);
    }

    [Fact]
    public void Switched_off_reset_notices_give_nothing()
    {
        var notifier = Primed(100);

        Assert.Empty(Feed(notifier, 10, Now.AddMinutes(1), NoUnderUse with { Reset = false }));
    }

    // 5 h window: 300 minutes, so one minute is a third of a percent.
    private static IReadOnlyList<Notice> UnderUse(
        Notifier notifier,
        double used,
        double elapsedMinutes,
        DateTimeOffset? at = null,
        NoticeSettings? settings = null,
        TimeSpan? window = null)
    {
        var now = at ?? Now;
        var meter = Meter(used, resetAt: now.AddMinutes(300 - elapsedMinutes), window: window ?? FiveHours);
        return notifier.Evaluate(States(meter), settings ?? On, now);
    }

    [Fact]
    public void Low_projection_late_in_the_window_gives_an_under_use_notice()
    {
        var notice = Assert.Single(UnderUse(New(), 30, 240));

        Assert.Equal(NoticeKind.UnderUse, notice.Kind);
        Assert.Equal("Claude: 5 Stunden wenig genutzt", notice.Title);
        Assert.Equal("Hochrechnung 38 % bis zum Reset in 1 Std.", notice.Body);
    }

    [Fact]
    public void Under_use_comes_once_per_window()
    {
        var notifier = New();
        Assert.Single(UnderUse(notifier, 30, 240));

        Assert.Empty(UnderUse(notifier, 30, 250, Now.AddMinutes(10)));
        Assert.Single(UnderUse(notifier, 30, 240, Now.AddMinutes(300)));
    }

    [Theory]
    [InlineData(197, false)]
    [InlineData(198, true)]
    [InlineData(285, true)]
    [InlineData(286, false)]
    public void Under_use_counts_between_66_and_95_percent_of_the_window(double elapsedMinutes, bool expected) =>
        Assert.Equal(expected, UnderUse(New(), 10, elapsedMinutes).Count == 1);

    [Theory]
    [InlineData(47.9, true)]
    [InlineData(48, false)]
    public void Under_use_needs_a_projection_below_60(double used, bool expected) =>
        Assert.Equal(expected, UnderUse(New(), used, 240).Any(notice => notice.Kind == NoticeKind.UnderUse));

    [Fact]
    public void Under_use_follows_the_work_days()
    {
        // Week from Monday 2026-11-02, Thursday 18:00: 54 % of the calendar, 75 % of five work days.
        var reset = new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero);
        var thursday = new DateTimeOffset(2026, 11, 5, 18, 0, 0, TimeSpan.Zero);
        var meter = Meter(30, Week, reset, TimeSpan.FromDays(7));
        var workDays = On with { WorkWeek = new WorkWeek(WorkDays.All & ~(WorkDays.Saturday | WorkDays.Sunday), TimeZoneInfo.Utc) };

        Assert.Empty(New().Evaluate(States(meter), On, thursday));
        var notice = Assert.Single(New().Evaluate(States(meter), workDays, thursday));
        Assert.Equal("Hochrechnung 40 % bis zum Reset in 3 T. 6 Std.", notice.Body);
    }

    [Fact]
    public void Meters_without_a_window_give_no_under_use() =>
        Assert.Empty(New().Evaluate(States(Meter(10, resetAt: Now.AddMinutes(60))), On, Now));

    [Fact]
    public void Switched_off_under_use_gives_nothing_and_can_still_come_later_in_the_window()
    {
        var notifier = New();

        Assert.Empty(UnderUse(notifier, 30, 240, settings: NoUnderUse));
        Assert.Single(UnderUse(notifier, 30, 250, Now.AddMinutes(10)));
    }

    [Fact]
    public void Muted_tools_give_no_under_use()
    {
        var notifier = New();
        notifier.Mute(ToolId.Claude, until: null);

        Assert.Empty(UnderUse(notifier, 30, 240));
    }

    [Fact]
    public void The_test_notice_ignores_every_setting()
    {
        var notice = New().Test();

        Assert.Equal(NoticeKind.Test, notice.Kind);
        Assert.Equal("TokenWatch", notice.Title);
    }
}
