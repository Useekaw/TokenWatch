using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Models;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class FakeDataTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");
    private static readonly DateOnly Today = new(2026, 11, 3);

    private readonly StoragePaths _real = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_real.Root, recursive: true);

    private StoragePaths Fake => _real.ForFake();

    private UsageHistory History(ToolId tool) => new(tool, Fake, Zone);

    [Fact]
    public void Claude_home_lies_inside_the_fake_root()
    {
        var home = FakeData.ClaudeHome(Fake);

        Assert.StartsWith(Fake.Root + Path.DirectorySeparatorChar, home);
    }

    [Fact]
    public void Seed_fills_90_days_with_gaps_and_values_above_150()
    {
        FakeData.Seed(Fake, Now, Zone);

        foreach (var tool in new[] { ToolId.Claude, ToolId.Codex })
        {
            var days = History(tool).Days;
            Assert.Contains(days, day => day.Date == Today.AddDays(-89));
            Assert.DoesNotContain(days, day => day.Date >= Today);
            Assert.InRange(days.Count, 60, 88);
            Assert.Equal(days.OrderBy(day => day.Date), days);
        }

        Assert.Contains(History(ToolId.Claude).Days, day => day.TotalUsage >= 150);
    }

    [Fact]
    public void Seed_gives_a_rate_chart_for_both_tools()
    {
        FakeData.Seed(Fake, Now, Zone);

        Assert.NotNull(UsageRateChart.Describe(History(ToolId.Claude).RatePoints, Now));
        Assert.NotNull(UsageRateChart.Describe(History(ToolId.Codex).RatePoints, Now));
    }

    [Fact]
    public void Seed_is_deterministic()
    {
        FakeData.Seed(Fake, Now, Zone);
        var first = File.ReadAllText(Fake.Daily(ToolId.Claude));
        Directory.Delete(Fake.Root, recursive: true);

        FakeData.Seed(Fake, Now, Zone);

        Assert.Equal(first, File.ReadAllText(Fake.Daily(ToolId.Claude)));
    }

    [Fact]
    public void Seed_writes_nothing_outside_the_fake_root()
    {
        FakeData.Seed(Fake, Now, Zone);

        Assert.Equal([Fake.Root], Directory.GetFileSystemEntries(_real.Root));
    }

    [Fact]
    public void Existing_history_from_older_runs_is_replaced()
    {
        Directory.CreateDirectory(Fake.Root);
        File.WriteAllText(Fake.Daily(ToolId.Claude), "[]");

        FakeData.Seed(Fake, Now, Zone);

        Assert.NotEmpty(History(ToolId.Claude).Days);
    }

    [Fact]
    public void Second_seed_keeps_days_recorded_since()
    {
        FakeData.Seed(Fake, Now, Zone);
        var history = History(ToolId.Claude);
        history.Record(Live(), Now);
        history.Flush();

        FakeData.Seed(Fake, Now.AddMinutes(5), Zone);

        Assert.Contains(History(ToolId.Claude).Days, day => day.Date == Today);
    }

    [Fact]
    public void Old_seed_version_is_replaced()
    {
        FakeData.Seed(Fake, Now, Zone);
        File.WriteAllText(Path.Combine(Fake.Root, FakeData.MarkerName), """{ "Version": 0 }""");
        File.WriteAllText(Fake.Daily(ToolId.Claude), "[]");

        FakeData.Seed(Fake, Now, Zone);

        Assert.NotEmpty(History(ToolId.Claude).Days);
    }

    [Fact]
    public void Stale_rate_points_are_seeded_again()
    {
        FakeData.Seed(Fake, Now, Zone);
        var later = Now.AddHours(8);

        FakeData.Seed(Fake, later, Zone);

        Assert.NotNull(UsageRateChart.Describe(History(ToolId.Claude).RatePoints, later));
    }

    [Fact]
    public void Fresh_rate_points_are_kept()
    {
        FakeData.Seed(Fake, Now, Zone);
        var before = File.ReadAllText(Fake.History(ToolId.Claude));

        FakeData.Seed(Fake, Now.AddHours(1), Zone);

        Assert.Equal(before, File.ReadAllText(Fake.History(ToolId.Claude)));
    }

    [Fact]
    public void Scanner_reads_the_fake_logs_and_no_others()
    {
        FakeData.Seed(Fake, Now, Zone);
        using var http = new HttpClient();
        var clock = new FakeTimeProvider(Now);
        clock.SetLocalTimeZone(Zone);
        var decoy = Path.Combine(_real.Root, "decoy");
        Directory.CreateDirectory(Path.Combine(decoy, "projects"));
        File.WriteAllText(
            Path.Combine(decoy, "projects", "real.jsonl"),
            """{"type":"assistant","timestamp":"2026-11-03T10:00:00Z","requestId":"r","message":{"id":"m","model":"real-model","usage":{"input_tokens":5}}}""" + "\n");
        var context = new ProviderContext(http, Fake, clock, decoy);

        var scanner = new ClaudeLogScanner(FakeData.ScannerContext(context));
        scanner.ScanIfDue();

        Assert.Contains(Today, scanner.Days.Keys);
        Assert.Contains(Today.AddDays(-34), scanner.Days.Keys);
        Assert.All(scanner.Days.Values.SelectMany(models => models.Keys), model => Assert.StartsWith("claude-", model));
        Assert.DoesNotContain(scanner.Days.Values.SelectMany(models => models.Keys), model => model == "real-model");
        Assert.True(File.Exists(Fake.ClaudeParseCache));
    }

    [Fact]
    public void Reseed_drops_the_parse_cache()
    {
        FakeData.Seed(Fake, Now, Zone);
        File.WriteAllText(Fake.ClaudeParseCache, "{}");
        File.WriteAllText(Path.Combine(Fake.Root, FakeData.MarkerName), """{ "Version": 0 }""");

        FakeData.Seed(Fake, Now, Zone);

        Assert.False(File.Exists(Fake.ClaudeParseCache));
    }

    [Fact]
    public void Marker_holds_the_current_version()
    {
        FakeData.Seed(Fake, Now, Zone);

        using var marker = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fake.Root, FakeData.MarkerName)));
        Assert.Equal(FakeData.Version, marker.RootElement.GetProperty("Version").GetInt32());
    }

    private static ProviderState Live()
    {
        var meter = new ProviderMeter("five_hour", "5h", MeterKind.Percent)
        {
            Used = 30,
            ResetAt = Now.AddHours(2),
            WindowLength = TimeSpan.FromHours(5),
        };

        return new ProviderState(
            ToolId.Claude,
            new ProviderUsageSnapshot("Plan", [meter], Now, meter.Id),
            RefreshOutcomeKind.Changed,
            null,
            Now,
            null,
            IsConfigured: true);
    }
}
