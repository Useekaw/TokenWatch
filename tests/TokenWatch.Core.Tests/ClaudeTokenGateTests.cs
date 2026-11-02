using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class ClaudeTokenGateTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    [Fact]
    public void Key_is_the_first_16_hex_chars_of_sha256()
    {
        // printf abc | sha256sum
        Assert.Equal("ba7816bf8f01cfea", ClaudeTokenGate.KeyOf("abc"));
    }

    [Fact]
    public void Block_ends_after_its_time()
    {
        var gate = new ClaudeTokenGate(_paths);

        gate.Block("abc", Now, Now.AddHours(1));

        Assert.True(gate.IsBlocked("abc", Now.AddMinutes(59)));
        Assert.False(gate.IsBlocked("abc", Now.AddHours(1)));
        Assert.False(gate.IsBlocked("other", Now));
    }

    [Fact]
    public void Blocks_persist_in_the_file()
    {
        new ClaudeTokenGate(_paths).Block("abc", Now, Now.AddHours(1));

        Assert.True(new ClaudeTokenGate(_paths).IsBlocked("abc", Now));
        Assert.Contains("ba7816bf8f01cfea", File.ReadAllText(_paths.ClaudeTokenGate));
    }

    [Fact]
    public void At_most_16_entries_stay_and_the_soonest_end_goes_first()
    {
        var gate = new ClaudeTokenGate(_paths);

        for (var index = 0; index < 17; index++)
        {
            gate.Block($"token-{index}", Now, Now.AddMinutes(10 + index));
        }

        Assert.False(gate.IsBlocked("token-0", Now));
        Assert.True(gate.IsBlocked("token-1", Now));
        Assert.True(gate.IsBlocked("token-16", Now));
    }

    [Fact]
    public void Ended_entries_are_dropped_when_saving()
    {
        var gate = new ClaudeTokenGate(_paths);
        gate.Block("old", Now, Now.AddMinutes(1));

        gate.Block("abc", Now.AddHours(1), Now.AddHours(2));

        Assert.DoesNotContain(ClaudeTokenGate.KeyOf("old"), File.ReadAllText(_paths.ClaudeTokenGate));
    }

    [Fact]
    public void Corrupt_file_means_no_block()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.ClaudeTokenGate, "kaputt");

        Assert.False(new ClaudeTokenGate(_paths).IsBlocked("abc", Now));
    }
}
