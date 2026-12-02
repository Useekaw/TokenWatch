using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Providers;

// Sample history and logs for the fake mode, so every chart mode shows data on the first start.
// Only ever called with the fake paths: the generator overwrites what it finds.
public static class FakeData
{
    public const int Version = 1;
    public const string MarkerName = "fake-seed.json";

    private const int SeededDays = 89;
    private const int LoggedDays = 35;
    private const string MeterId = "five_hour";
    private static readonly TimeSpan RateSpan = TimeSpan.FromHours(3);
    private static readonly TimeSpan RateStep = TimeSpan.FromMinutes(1);
    private static readonly string[] Models = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-4-5"];

    public static string ClaudeHome(StoragePaths paths) => Path.Combine(paths.Root, "claude");

    // The log scanner of the fake mode reads the sample logs, never the configured or the real ones.
    public static ProviderContext ScannerContext(ProviderContext context) =>
        context with { ConfigDirectory = ClaudeHome(context.Paths) };

    public static void Seed(StoragePaths paths, DateTimeOffset now, TimeZoneInfo timeZone, ILogger? log = null)
    {
        log ??= NullLogger.Instance;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        var marker = Path.Combine(paths.Root, MarkerName);
        var current = JsonFile.Read<Marker>(marker, log)?.Version == Version;

        foreach (var tool in new[] { ToolId.Claude, ToolId.Codex })
        {
            if (!current)
            {
                JsonFile.Write(paths.Daily(tool), Days(tool, today), log);
            }

            if (!current || !HasRecentRate(paths, tool, now, log))
            {
                JsonFile.Write(paths.History(tool), Rate(tool, now), log);
            }
        }

        if (current)
        {
            return;
        }

        WriteLogs(paths, today, timeZone);

        // Keys from an earlier seed would count the new lines as duplicates.
        File.Delete(paths.ClaudeParseCache);
        JsonFile.Write(marker, new Marker(Version), log);
    }

    private static bool HasRecentRate(StoragePaths paths, ToolId tool, DateTimeOffset now, ILogger log) =>
        JsonFile.Read<List<RatePoint>>(paths.History(tool), log) is { } points
        && points.Any(point => point.At <= now && now - point.At <= UsageRateChart.Window);

    private static List<DailyUsageEntry> Days(ToolId tool, DateOnly today)
    {
        var phase = tool == ToolId.Claude ? 0.0 : 1.3;
        var days = new List<DailyUsageEntry>();

        for (var ago = SeededDays; ago >= 1; ago--)
        {
            // Gaps on a fixed pattern, so the grid and the average show missing days.
            if (ago % 7 == 3 || ago % 11 == 0)
            {
                continue;
            }

            var total = 15 + 75 * Math.Abs(Math.Sin(ago * 0.7 + phase)) + (ago % 13 == 0 && tool == ToolId.Claude ? 90 : 0);
            var peak = Math.Min(total, 60 + ago % 40);
            var completed = Math.Round(total - peak, 1);
            peak = Math.Round(peak, 1);

            days.Add(new DailyUsageEntry(today.AddDays(-ago), peak, completed > 0 ? 2 : 1, completed, null, peak)
            {
                MeterId = MeterId,
            });
        }

        return days;
    }

    private static List<RatePoint> Rate(ToolId tool, DateTimeOffset now)
    {
        // Ends near the deviation of the fake 5-hour meter, so live points continue the line.
        var end = tool == ToolId.Claude ? 22.0 : -42.0;
        var steps = (int)(RateSpan / RateStep);
        var points = new List<RatePoint>();

        for (var step = 0; step <= steps; step++)
        {
            var left = steps - step;
            var wave = 6 * (Math.Sin(step / 12.0) - Math.Sin(steps / 12.0));
            points.Add(new RatePoint(now - RateStep * (left + 1), Math.Round(end + wave - left * 0.05, 2)));
        }

        return points;
    }

    private static void WriteLogs(StoragePaths paths, DateOnly today, TimeZoneInfo timeZone)
    {
        var folder = Path.Combine(ClaudeHome(paths), "projects", "fake-project");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var lines = new StringBuilder();

        for (var ago = LoggedDays - 1; ago >= 0; ago--)
        {
            if (ago % 7 == 3)
            {
                continue;
            }

            var noon = today.AddDays(-ago).ToDateTime(new TimeOnly(12, 0));
            var stamp = new DateTimeOffset(noon, timeZone.GetUtcOffset(noon)).ToUniversalTime();

            for (var index = 0; index < Models.Length; index++)
            {
                lines.AppendLine(Line(Models[index], $"{ago}-{index}", stamp.AddMinutes(index), ago, index));
            }
        }

        File.WriteAllText(Path.Combine(folder, "fake-session.jsonl"), lines.ToString());
    }

    private static string Line(string model, string key, DateTimeOffset stamp, int ago, int index)
    {
        var scale = (ago % 5 + 1) * (Models.Length - index);
        var line = new
        {
            type = "assistant",
            timestamp = stamp.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            requestId = $"fake-request-{key}",
            message = new
            {
                id = $"fake-message-{key}",
                model,
                usage = new
                {
                    input_tokens = 1_200 * scale,
                    output_tokens = 9_000 * scale,
                    cache_read_input_tokens = 400_000 * scale,
                    cache_creation_input_tokens = 30_000 * scale,
                },
            },
        };

        return JsonSerializer.Serialize(line);
    }

    private sealed record Marker(int Version);
}
