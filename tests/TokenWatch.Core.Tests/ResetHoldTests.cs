using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class ResetHoldTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Now.AddHours(2);

    private static ProviderUsageSnapshot Snapshot(DateTimeOffset? reset, string trayMeter = "five_hour") =>
        new(
            "pro",
            [
                new ProviderMeter("five_hour", "5 Stunden", MeterKind.Percent) { Used = 50, ResetAt = reset },
                new ProviderMeter("seven_day", "Woche", MeterKind.Percent) { Used = 20, ResetAt = Now.AddDays(3) },
            ],
            Now,
            trayMeter);

    [Fact]
    public void Starts_at_the_reset_of_the_tray_meter()
    {
        var hold = ResetHold.Start(Snapshot(Reset));

        Assert.Equal(Reset, hold.Until);
        Assert.Equal("five_hour", hold.MeterId);
    }

    [Fact]
    public void Holds_until_just_before_the_reset() =>
        Assert.False(ResetHold.Start(Snapshot(Reset)).Ended(Snapshot(Reset), Reset.AddSeconds(-1)));

    [Fact]
    public void Ends_exactly_at_the_reset() =>
        Assert.True(ResetHold.Start(Snapshot(Reset)).Ended(Snapshot(Reset), Reset));

    [Fact]
    public void Ends_after_the_reset() =>
        Assert.True(ResetHold.Start(Snapshot(Reset)).Ended(Snapshot(Reset), Reset.AddMinutes(1)));

    [Fact]
    public void Ends_early_when_the_window_moved_on()
    {
        var hold = ResetHold.Start(Snapshot(Reset));

        // The reset jumped more than ten minutes ahead: a new window started.
        Assert.True(hold.Ended(Snapshot(Reset.AddMinutes(11)), Now));
    }

    [Fact]
    public void A_small_shift_of_the_reset_keeps_holding()
    {
        var hold = ResetHold.Start(Snapshot(Reset));

        Assert.False(hold.Ended(Snapshot(Reset.AddMinutes(10)), Now));
    }

    [Fact]
    public void Keeps_its_meter_when_the_tray_meter_changes()
    {
        var hold = ResetHold.Start(Snapshot(Reset));

        // The week resets later, but the hold follows the five hour meter it started on.
        Assert.False(hold.Ended(Snapshot(Reset, trayMeter: "seven_day"), Now));
    }

    [Fact]
    public void Without_reset_time_it_holds_until_lifted()
    {
        var hold = ResetHold.Start(Snapshot(null));

        Assert.Null(hold.Until);
        Assert.False(hold.Ended(Snapshot(null), Now.AddDays(30)));
    }

    [Fact]
    public void Without_snapshot_it_holds_until_lifted()
    {
        var hold = ResetHold.Start(null);

        Assert.False(hold.Ended(null, Now.AddDays(30)));
    }
}
