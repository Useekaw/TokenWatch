using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Scheduling;

namespace TokenWatch.Core.Tests;

public class RefreshSchedulerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProviderUsageSnapshot Snapshot = new("Plan", [], Now, null);

    private static RefreshOutcome Changed => RefreshOutcome.Changed(Snapshot);
    private static RefreshOutcome Failed => RefreshOutcome.Failed("kaputt");
    private static RefreshOutcome RateLimited(TimeSpan? retryAfter = null) => RefreshOutcome.RateLimited(retryAfter);

    private static RefreshScheduler Scheduler(params ToolId[] tools)
    {
        var scheduler = new RefreshScheduler(tools.Length == 0 ? [ToolId.Codex] : tools);
        foreach (var tool in tools.Length == 0 ? [ToolId.Codex] : tools)
        {
            scheduler.SetConfigured(tool, true);
        }

        return scheduler;
    }

    private static TimeSpan Delay(RefreshScheduler scheduler, ToolId tool, RefreshOutcome outcome, DateTimeOffset now) =>
        scheduler.Record(tool, outcome, now) - now;

    [Fact]
    public void Active_interval_is_60_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(60), RefreshScheduler.ActiveInterval(ToolId.Codex));

    [Fact]
    public void Active_interval_of_copilot_is_60_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(60), RefreshScheduler.ActiveInterval(ToolId.Copilot));

    [Fact]
    public void Active_interval_of_claude_is_120_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(120), RefreshScheduler.ActiveInterval(ToolId.Claude));

    [Theory]
    [InlineData(ToolId.Codex, 60)]
    [InlineData(ToolId.Claude, 120)]
    public void Changed_waits_the_active_interval(ToolId tool, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), Delay(Scheduler(tool), tool, Changed, Now));

    [Theory]
    [InlineData(ToolId.Codex, 60)]
    [InlineData(ToolId.Claude, 120)]
    public void Needs_credential_waits_the_active_interval(ToolId tool, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), Delay(Scheduler(tool), tool, RefreshOutcome.NeedsCredential("weg"), Now));

    [Fact]
    public void Unchanged_without_any_change_waits_15_minutes() =>
        Assert.Equal(TimeSpan.FromMinutes(15), Delay(Scheduler(), ToolId.Codex, RefreshOutcome.Unchanged(), Now));

    [Theory]
    [InlineData(0, 60)]
    [InlineData(9.99, 60)]
    [InlineData(10, 60)]
    [InlineData(15, 480)]
    [InlineData(17.5, 690)]
    [InlineData(20, 900)]
    [InlineData(45, 900)]
    public void Unchanged_rises_linearly_after_10_minutes_of_silence(double silentMinutes, double seconds)
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Changed, Now);

        var delay = Delay(scheduler, ToolId.Codex, RefreshOutcome.Unchanged(), Now.AddMinutes(silentMinutes));

        Assert.Equal(seconds, delay.TotalSeconds, precision: 3);
    }

    [Fact]
    public void Unchanged_rise_starts_at_the_active_interval_of_claude()
    {
        var scheduler = Scheduler(ToolId.Claude);
        scheduler.Record(ToolId.Claude, Changed, Now);

        var delay = Delay(scheduler, ToolId.Claude, RefreshOutcome.Unchanged(), Now.AddMinutes(15));

        Assert.Equal(510, delay.TotalSeconds, precision: 3);
    }

    [Fact]
    public void Changed_restarts_the_silence()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Changed, Now);
        scheduler.Record(ToolId.Codex, Changed, Now.AddMinutes(19));

        var delay = Delay(scheduler, ToolId.Codex, RefreshOutcome.Unchanged(), Now.AddMinutes(20));

        Assert.Equal(TimeSpan.FromSeconds(60), delay);
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 120)]
    [InlineData(3, 240)]
    [InlineData(4, 480)]
    [InlineData(5, 960)]
    [InlineData(6, 1800)]
    [InlineData(7, 1800)]
    [InlineData(12, 1800)]
    public void Failed_doubles_up_to_30_minutes(int failures, int seconds)
    {
        var scheduler = Scheduler();
        var delay = TimeSpan.Zero;

        for (var i = 0; i < failures; i++)
        {
            delay = Delay(scheduler, ToolId.Codex, Failed, Now);
        }

        Assert.Equal(TimeSpan.FromSeconds(seconds), delay);
    }

    [Theory]
    [InlineData(1, 120)]
    [InlineData(2, 120)]
    [InlineData(3, 240)]
    [InlineData(4, 480)]
    [InlineData(5, 960)]
    [InlineData(6, 1800)]
    public void Failed_never_undercuts_the_active_interval_of_claude(int failures, int seconds)
    {
        var scheduler = Scheduler(ToolId.Claude);
        var delay = TimeSpan.Zero;

        for (var i = 0; i < failures; i++)
        {
            delay = Delay(scheduler, ToolId.Claude, Failed, Now);
        }

        Assert.Equal(TimeSpan.FromSeconds(seconds), delay);
    }

    public static TheoryData<string> ResetsFailures => new() { "Changed", "Unchanged", "NeedsCredential", "RateLimited" };

    [Theory]
    [MemberData(nameof(ResetsFailures))]
    public void Any_other_result_resets_the_failures(string kind)
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Failed, Now);
        scheduler.Record(ToolId.Codex, Failed, Now);
        scheduler.Record(ToolId.Codex, kind switch
        {
            "Changed" => Changed,
            "Unchanged" => RefreshOutcome.Unchanged(),
            "NeedsCredential" => RefreshOutcome.NeedsCredential("weg"),
            _ => RateLimited(),
        }, Now);

        Assert.Equal(TimeSpan.FromSeconds(60), Delay(scheduler, ToolId.Codex, Failed, Now));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(30, 60)]
    [InlineData(60, 60)]
    [InlineData(61, 61)]
    [InlineData(3600, 3600)]
    [InlineData(3601, 3600)]
    [InlineData(86400, 3600)]
    public void First_retry_after_is_clamped_to_one_minute_and_one_hour(int retryAfter, int seconds) =>
        Assert.Equal(
            TimeSpan.FromSeconds(seconds),
            Delay(Scheduler(), ToolId.Codex, RateLimited(TimeSpan.FromSeconds(retryAfter)), Now));

    [Fact]
    public void Second_hit_uses_retry_after_of_one_minute()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);

        Assert.Equal(TimeSpan.FromMinutes(1), Delay(scheduler, ToolId.Codex, RateLimited(TimeSpan.FromMinutes(1)), Now));
    }

    [Fact]
    public void Second_hit_clamps_retry_after_to_one_hour()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);

        Assert.Equal(TimeSpan.FromHours(1), Delay(scheduler, ToolId.Codex, RateLimited(TimeSpan.FromHours(2)), Now));
    }

    [Fact]
    public void Second_hit_ignores_retry_after_below_one_minute()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);

        Assert.Equal(TimeSpan.FromMinutes(10), Delay(scheduler, ToolId.Codex, RateLimited(TimeSpan.FromSeconds(59)), Now));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(4, 30)]
    [InlineData(5, 30)]
    [InlineData(40, 30)]
    public void Rate_limit_without_value_doubles_from_5_up_to_30_minutes(int hits, int minutes)
    {
        var scheduler = Scheduler();
        var delay = TimeSpan.Zero;

        for (var i = 0; i < hits; i++)
        {
            delay = Delay(scheduler, ToolId.Codex, RateLimited(), Now);
        }

        Assert.Equal(TimeSpan.FromMinutes(minutes), delay);
    }

    public static TheoryData<string> ResetsHits => new() { "Changed", "Unchanged", "NeedsCredential", "Failed" };

    [Theory]
    [MemberData(nameof(ResetsHits))]
    public void Any_other_result_resets_the_rate_limit_hits(string kind)
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);
        scheduler.Record(ToolId.Codex, RateLimited(), Now);
        scheduler.Record(ToolId.Codex, kind switch
        {
            "Changed" => Changed,
            "Unchanged" => RefreshOutcome.Unchanged(),
            "NeedsCredential" => RefreshOutcome.NeedsCredential("weg"),
            _ => Failed,
        }, Now);

        Assert.Equal(TimeSpan.FromMinutes(5), Delay(scheduler, ToolId.Codex, RateLimited(), Now));
    }

    [Fact]
    public void New_tool_is_due_at_once() =>
        Assert.Equal([ToolId.Codex], Scheduler().Plan(Now).Due);

    [Fact]
    public void Tool_is_not_due_before_its_time()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Changed, Now);

        Assert.Empty(scheduler.Plan(Now.AddSeconds(59)).Due);
    }

    [Fact]
    public void Tool_is_due_at_its_time()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Changed, Now);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now.AddSeconds(60)).Due);
    }

    [Fact]
    public void Unconfigured_tool_is_never_due()
    {
        var scheduler = new RefreshScheduler([ToolId.Codex]);

        Assert.Empty(scheduler.Plan(Now).Due);
    }

    [Fact]
    public void Tool_becomes_due_when_it_gets_configured()
    {
        var scheduler = new RefreshScheduler([ToolId.Codex]);

        scheduler.SetConfigured(ToolId.Codex, true);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now).Due);
    }

    [Fact]
    public void Running_tool_is_not_due_again()
    {
        var scheduler = Scheduler();

        scheduler.Begin(ToolId.Codex);

        Assert.Empty(scheduler.Plan(Now.AddHours(1)).Due);
    }

    [Fact]
    public void Result_ends_the_running_state()
    {
        var scheduler = Scheduler();
        scheduler.Begin(ToolId.Codex);

        scheduler.Record(ToolId.Codex, Changed, Now);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now.AddSeconds(60)).Due);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(4.9, 5)]
    [InlineData(5, 5)]
    [InlineData(5.1, 5.1)]
    [InlineData(60, 60)]
    public void Sleep_is_at_least_5_seconds(double dueInSeconds, double sleepSeconds)
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, Changed, Now);

        var plan = scheduler.Plan(Now.AddSeconds(60 - dueInSeconds));

        Assert.Equal(sleepSeconds, plan.Sleep.TotalSeconds, precision: 3);
    }

    [Fact]
    public void Sleep_is_5_seconds_when_something_is_due() =>
        Assert.Equal(TimeSpan.FromSeconds(5), Scheduler().Plan(Now).Sleep);

    [Fact]
    public void Sleep_is_at_most_15_minutes()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(TimeSpan.FromHours(1)), Now);

        Assert.Equal(TimeSpan.FromMinutes(15), scheduler.Plan(Now).Sleep);
    }

    [Fact]
    public void Sleep_follows_the_earliest_tool()
    {
        var scheduler = Scheduler(ToolId.Claude, ToolId.Codex);
        scheduler.Record(ToolId.Claude, Changed, Now);
        scheduler.Record(ToolId.Codex, Changed, Now);

        Assert.Equal(TimeSpan.FromSeconds(60), scheduler.Plan(Now).Sleep);
    }

    [Fact]
    public void Sleep_is_15_minutes_without_tools()
    {
        var scheduler = new RefreshScheduler([ToolId.Codex]);

        Assert.Equal(TimeSpan.FromMinutes(15), scheduler.Plan(Now).Sleep);
    }

    [Fact]
    public void Sleep_ignores_running_tools()
    {
        var scheduler = Scheduler();
        scheduler.Begin(ToolId.Codex);

        Assert.Equal(TimeSpan.FromMinutes(15), scheduler.Plan(Now).Sleep);
    }

    [Theory]
    [InlineData(ToolId.Codex, 60.001, true)]
    [InlineData(ToolId.Codex, 60, false)]
    [InlineData(ToolId.Claude, 120.001, true)]
    [InlineData(ToolId.Claude, 120, false)]
    public void Popover_pulls_only_results_older_than_the_active_interval(ToolId tool, double ageSeconds, bool due)
    {
        var scheduler = Scheduler(tool);
        scheduler.Record(tool, RefreshOutcome.Unchanged(), Now);
        var opened = Now.AddSeconds(ageSeconds);

        scheduler.PopoverOpened(opened);

        Assert.Equal(due, scheduler.Plan(opened).Due.Count == 1);
    }

    [Fact]
    public void Popover_leaves_rate_limited_tool_alone()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);
        var opened = Now.AddMinutes(4);

        scheduler.PopoverOpened(opened);

        Assert.Empty(scheduler.Plan(opened).Due);
    }

    [Fact]
    public void Popover_leaves_unconfigured_tool_alone()
    {
        var scheduler = new RefreshScheduler([ToolId.Codex]);

        scheduler.PopoverOpened(Now);

        Assert.Empty(scheduler.Plan(Now).Due);
    }

    [Theory]
    [InlineData(SchedulerPause.SessionLocked)]
    [InlineData(SchedulerPause.Standby)]
    [InlineData(SchedulerPause.PowerSaving)]
    [InlineData(SchedulerPause.Offline)]
    public void Every_pause_flag_stops_all_refreshes(SchedulerPause pause)
    {
        var scheduler = Scheduler();

        scheduler.SetPause(pause, true, Now);
        var plan = scheduler.Plan(Now.AddHours(1));

        Assert.Empty(plan.Due);
        Assert.Equal(TimeSpan.FromMinutes(15), plan.Sleep);
    }

    [Theory]
    [InlineData(SchedulerPause.SessionLocked)]
    [InlineData(SchedulerPause.Standby)]
    [InlineData(SchedulerPause.PowerSaving)]
    [InlineData(SchedulerPause.Offline)]
    public void Stale_tool_is_due_right_after_each_pause_flag(SchedulerPause pause)
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RefreshOutcome.Unchanged(), Now);
        var resumed = Now.AddSeconds(61);

        scheduler.SetPause(pause, true, Now);
        scheduler.SetPause(pause, false, resumed);

        Assert.Equal([ToolId.Codex], scheduler.Plan(resumed).Due);
    }

    [Fact]
    public void Fresh_tool_is_not_due_after_a_pause()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RefreshOutcome.Unchanged(), Now);
        var resumed = Now.AddSeconds(60);

        scheduler.SetPause(SchedulerPause.Standby, true, Now);
        scheduler.SetPause(SchedulerPause.Standby, false, resumed);

        Assert.Empty(scheduler.Plan(resumed).Due);
    }

    [Fact]
    public void Pause_holds_until_the_last_flag_clears()
    {
        var scheduler = Scheduler();

        scheduler.SetPause(SchedulerPause.Standby, true, Now);
        scheduler.SetPause(SchedulerPause.Offline, true, Now);
        scheduler.SetPause(SchedulerPause.Standby, false, Now);

        Assert.Empty(scheduler.Plan(Now).Due);

        scheduler.SetPause(SchedulerPause.Offline, false, Now);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now).Due);
    }

    [Fact]
    public void Retry_time_survives_a_pause()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);
        var resumed = Now.AddMinutes(4);

        scheduler.SetPause(SchedulerPause.Offline, true, Now);
        scheduler.SetPause(SchedulerPause.Offline, false, resumed);

        Assert.Empty(scheduler.Plan(resumed).Due);
        Assert.Equal([ToolId.Codex], scheduler.Plan(Now.AddMinutes(5)).Due);
    }

    [Fact]
    public void Popover_does_not_override_a_pause()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RefreshOutcome.Unchanged(), Now);
        var opened = Now.AddMinutes(5);
        scheduler.SetPause(SchedulerPause.PowerSaving, true, Now);

        scheduler.PopoverOpened(opened);

        Assert.Empty(scheduler.Plan(opened).Due);
    }

    [Fact]
    public void Restored_change_time_continues_the_silence()
    {
        var scheduler = Scheduler();
        scheduler.Restore(ToolId.Codex, Now.AddMinutes(-5), null, 0, Now);

        Assert.Equal(TimeSpan.FromSeconds(60), Delay(scheduler, ToolId.Codex, RefreshOutcome.Unchanged(), Now));
    }

    [Fact]
    public void Restored_tool_is_still_due_at_once()
    {
        var scheduler = Scheduler();
        scheduler.Restore(ToolId.Codex, Now.AddMinutes(-5), null, 0, Now);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now).Due);
    }

    [Fact]
    public void Restored_retry_time_blocks_refreshes_until_then()
    {
        var scheduler = Scheduler();
        scheduler.Restore(ToolId.Codex, null, Now.AddMinutes(3), 1, Now);

        Assert.Empty(scheduler.Plan(Now.AddMinutes(3).AddSeconds(-1)).Due);
        Assert.Equal([ToolId.Codex], scheduler.Plan(Now.AddMinutes(3)).Due);
    }

    [Fact]
    public void Restored_retry_time_is_capped_at_one_hour()
    {
        var scheduler = Scheduler();
        scheduler.Restore(ToolId.Codex, null, Now.AddDays(3), 1, Now);

        Assert.Equal([ToolId.Codex], scheduler.Plan(Now.AddHours(1)).Due);
    }

    [Fact]
    public void Restored_hits_continue_the_backoff()
    {
        var scheduler = Scheduler();
        scheduler.Restore(ToolId.Codex, null, null, 2, Now);

        Assert.Equal(TimeSpan.FromMinutes(20), Delay(scheduler, ToolId.Codex, RateLimited(), Now));
    }

    [Fact]
    public void Rate_limit_is_exposed_for_the_cache()
    {
        var scheduler = Scheduler();
        scheduler.Record(ToolId.Codex, RateLimited(), Now);

        Assert.Equal(1, scheduler.RateLimitHits(ToolId.Codex));
    }
}
