using TokenWatch.Core.Models;

namespace TokenWatch.Core.Storage;

public sealed record StoragePaths(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");

    public string Thresholds => Path.Combine(Root, "thresholds.json");

    public string Snapshots => Path.Combine(Root, "snapshots.json");

    public string ReadoutHolds => Path.Combine(Root, "readout-holds.json");

    public string ClaudeTokenGate => Path.Combine(Root, "claude-token-gate.json");

    public string ClaudeParseCache => Path.Combine(Root, "parsecache-claude.json");

    public string LogFile => Path.Combine(Root, "logs", "tokenwatch.log");

    // Own icons the user puts here, TokenWatch ships no brand marks.
    public string Icons => Path.Combine(Root, "icons");

    // Sample values must never reach the real snapshots or history.
    public StoragePaths ForFake() => new(Path.Combine(Root, "fake"));

    public string History(ToolId tool) => Path.Combine(Root, $"history-{Name(tool)}.json");

    public string Daily(ToolId tool) => Path.Combine(Root, $"daily-{Name(tool)}.json");

    public string Icon(ToolId tool, string extension) => Path.Combine(Icons, $"{Name(tool)}.{extension}");

    private static string Name(ToolId tool) => tool.ToString().ToLowerInvariant();
}
