using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Tests;

public sealed class CodexReadGateTests
{
    private const string Home = "/home/.codex";
    private const string Print = "1:2|-";
    private const string NewPrint = "3:4|-";

    private static readonly DateTimeOffset Start = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProviderUsageSnapshot Snapshot = new("plus", [], Start, null);
    private static readonly RefreshOutcome Failure = RefreshOutcome.Failed("x");
    private static readonly RefreshOutcome Refusal = RefreshOutcome.NeedsCredential("x");

    private readonly CodexReadGate _gate = new();

    private static DateTimeOffset At(double minutes) => Start.AddMinutes(minutes);

    [Fact]
    public void First_read_is_free() => Assert.Null(_gate.Replay(Home, Print, Start));

    [Theory]
    [InlineData(1.99, true)]
    [InlineData(14.99, true)]
    [InlineData(15, false)]
    public void Success_with_same_fingerprint_holds_15_minutes(double minutes, bool held)
    {
        _gate.Succeeded(Home, Print, Start, Snapshot);

        var replay = _gate.Replay(Home, Print, At(minutes));

        Assert.Equal(held, replay is not null);
        Assert.Equal(held ? Snapshot : null, replay?.Snapshot);
        Assert.Equal(held ? Start : null, replay?.At);
    }

    [Theory]
    [InlineData(1.99, true)]
    [InlineData(2, false)]
    public void Success_with_new_fingerprint_holds_2_minutes(double minutes, bool held)
    {
        _gate.Succeeded(Home, Print, Start, Snapshot);

        Assert.Equal(held, _gate.Replay(Home, NewPrint, At(minutes)) is not null);
    }

    [Theory]
    [InlineData(14.99, true)]
    [InlineData(15, false)]
    public void Failure_repeats_for_15_minutes(double minutes, bool held)
    {
        _gate.Refused(Home, Print, Start, Failure);

        var replay = _gate.Replay(Home, Print, At(minutes));

        Assert.Equal(held, replay is not null);
        Assert.Equal(held ? Failure : null, replay?.Refusal);
    }

    [Theory]
    [InlineData(1.99, true)]
    [InlineData(2, false)]
    public void Failure_with_new_fingerprint_holds_2_minutes(double minutes, bool held)
    {
        _gate.Refused(Home, Print, Start, Failure);

        Assert.Equal(held, _gate.Replay(Home, NewPrint, At(minutes)) is not null);
    }

    [Theory]
    [InlineData(359.99, true)]
    [InlineData(360, false)]
    public void Sign_out_holds_6_hours(double minutes, bool held)
    {
        _gate.SignedOut(Home, Print, Start, Refusal, watchable: true);

        Assert.Equal(held, _gate.Replay(Home, Print, At(minutes)) is not null);
    }

    [Theory]
    [InlineData(1.99, true)]
    [InlineData(2, false)]
    public void New_sign_in_ends_the_hold(double minutes, bool held)
    {
        _gate.SignedOut(Home, Print, Start, Refusal, watchable: true);

        Assert.Equal(held, _gate.Replay(Home, NewPrint, At(minutes)) is not null);
    }

    [Theory]
    [InlineData(14.99, true)]
    [InlineData(15, false)]
    public void Sign_out_without_sign_in_files_holds_15_minutes(double minutes, bool held)
    {
        _gate.SignedOut(Home, Print, Start, Refusal, watchable: false);

        Assert.Equal(held, _gate.Replay(Home, Print, At(minutes)) is not null);
    }

    [Fact]
    public void Another_folder_is_not_held()
    {
        _gate.Succeeded(Home, Print, Start, Snapshot);

        Assert.Null(_gate.Replay("/other", Print, At(1)));
    }

    [Fact]
    public void Clock_going_backwards_ends_the_hold()
    {
        _gate.Succeeded(Home, Print, Start, Snapshot);

        Assert.Null(_gate.Replay(Home, Print, At(-1)));
    }
}
