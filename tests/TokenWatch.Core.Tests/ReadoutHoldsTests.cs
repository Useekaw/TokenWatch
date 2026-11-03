using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class ReadoutHoldsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Now.AddHours(2);

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private static ProviderState State(DateTimeOffset? reset) =>
        new(
            ToolId.Claude,
            new ProviderUsageSnapshot(
                "pro",
                [new ProviderMeter("five_hour", "5 Stunden", MeterKind.Percent) { Used = 50, ResetAt = reset }],
                Now,
                "five_hour"),
            RefreshOutcomeKind.Changed,
            null,
            Now,
            null,
            true);

    [Fact]
    public void Nothing_is_hidden_at_first() =>
        Assert.False(new ReadoutHolds(_paths).IsHidden(ToolId.Claude, State(Reset), Now));

    [Fact]
    public void Hidden_until_the_reset_of_the_tray_meter()
    {
        var holds = new ReadoutHolds(_paths);

        holds.Hide(ToolId.Claude, State(Reset));

        Assert.True(holds.IsHidden(ToolId.Claude, State(Reset), Reset.AddSeconds(-1)));
        Assert.False(holds.IsHidden(ToolId.Claude, State(Reset), Reset));
        Assert.False(holds.IsHidden(ToolId.Codex, State(Reset), Now));
    }

    [Fact]
    public void Showing_again_lifts_the_hold()
    {
        var holds = new ReadoutHolds(_paths);
        holds.Hide(ToolId.Claude, State(Reset));

        holds.Show(ToolId.Claude);

        Assert.False(holds.IsHidden(ToolId.Claude, State(Reset), Now));
    }

    [Fact]
    public void Survives_a_restart()
    {
        new ReadoutHolds(_paths).Hide(ToolId.Claude, State(Reset));

        Assert.True(new ReadoutHolds(_paths).IsHidden(ToolId.Claude, State(Reset), Now));
    }

    [Fact]
    public void Lifting_survives_a_restart()
    {
        var holds = new ReadoutHolds(_paths);
        holds.Hide(ToolId.Claude, State(Reset));
        holds.Show(ToolId.Claude);

        Assert.False(new ReadoutHolds(_paths).IsHidden(ToolId.Claude, State(Reset), Now));
    }

    [Fact]
    public void An_ended_hold_is_dropped_from_the_file()
    {
        var holds = new ReadoutHolds(_paths);
        holds.Hide(ToolId.Claude, State(Reset));

        Assert.False(holds.IsHidden(ToolId.Claude, State(Reset), Reset));

        // A later window with the same reset time must not bring the old hold back.
        Assert.DoesNotContain("Claude", File.ReadAllText(_paths.ReadoutHolds));
    }

    [Fact]
    public void A_broken_file_hides_nothing()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.ReadoutHolds, "{ broken");

        Assert.False(new ReadoutHolds(_paths).IsHidden(ToolId.Claude, State(Reset), Now));
    }
}
