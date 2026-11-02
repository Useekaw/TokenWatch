using TokenWatch.Core.Models;

namespace TokenWatch.Core.Storage;

public sealed record StoragePaths(string Root)
{
    public string Snapshots => Path.Combine(Root, "snapshots.json");

    public string ClaudeTokenGate => Path.Combine(Root, "claude-token-gate.json");

    public string ClaudeParseCache => Path.Combine(Root, "parsecache-claude.json");

    public string LogFile => Path.Combine(Root, "logs", "tokenwatch.log");

    public string History(ToolId tool) => Path.Combine(Root, $"history-{Name(tool)}.json");

    public string Daily(ToolId tool) => Path.Combine(Root, $"daily-{Name(tool)}.json");

    private static string Name(ToolId tool) => tool.ToString().ToLowerInvariant();
}
