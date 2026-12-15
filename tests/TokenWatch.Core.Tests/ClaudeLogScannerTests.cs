using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Parsing;
using TokenWatch.Core.Pricing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class ClaudeLogScannerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 11, 2);

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly HttpClient _http = new();
    private readonly ProviderContext _context;

    public ClaudeLogScannerTests()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test"));
        _context = new ProviderContext(_http, new StoragePaths(Path.Combine(_root, "data")), _clock, Path.Combine(_root, "config"));
        Directory.CreateDirectory(Projects);
    }

    private string Projects => Path.Combine(_root, "config", "projects");

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static string Line(
        string id = "m1",
        long output = 10,
        string time = "2026-11-02T10:00:00Z",
        string model = "claude-opus-5-5",
        string? request = "r1")
    {
        var requestId = request is null ? "" : $"\"requestId\":\"{request}\",";
        var message = $"\"id\":\"{id}\",\"model\":\"{model}\",\"usage\":{{\"output_tokens\":{output}}}";
        return $"{{\"type\":\"assistant\",\"timestamp\":\"{time}\",{requestId}\"message\":{{{message}}}}}\n";
    }

    private string Log(string name = "a.jsonl") => Path.Combine(Projects, name);

    private void Write(string content, string name = "a.jsonl")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Log(name))!);
        File.WriteAllText(Log(name), content);
    }

    private void Append(string content, string name = "a.jsonl") => File.AppendAllText(Log(name), content);

    private ClaudeLogScanner NextScan(ClaudeLogScanner scanner)
    {
        _clock.Advance(ClaudeLogScanner.Interval);
        Assert.True(scanner.ScanIfDue());
        return scanner;
    }

    private ClaudeLogScanner FirstScan()
    {
        var scanner = new ClaudeLogScanner(_context);
        Assert.True(scanner.ScanIfDue());
        return scanner;
    }

    private static long Output(ClaudeLogScanner scanner, DateOnly? day = null, string model = "claude-opus-5-5") =>
        scanner.Days.TryGetValue(day ?? Day, out var models) && models.TryGetValue(model, out var usage) ? usage.Output : 0;

    [Fact]
    public void Missing_projects_folder_is_no_error()
    {
        Directory.Delete(Projects);

        Assert.Empty(FirstScan().Days);
    }

    [Fact]
    public void Lines_add_up_per_day_and_model()
    {
        Write(Line("m1", 1) + Line("m2", 2) + Line("m3", 4, model: "claude-sonnet-5-5"));

        var scanner = FirstScan();

        Assert.Equal(3, Output(scanner));
        Assert.Equal(4, Output(scanner, model: "claude-sonnet-5-5"));
    }

    [Fact]
    public void Each_line_goes_to_its_local_day()
    {
        Write(Line("m1", 1, "2026-11-01T21:59:59Z") + Line("m2", 2, "2026-11-01T22:00:00Z"));

        var scanner = FirstScan();

        Assert.Equal(1, Output(scanner, new DateOnly(2026, 11, 1)));
        Assert.Equal(2, Output(scanner));
    }

    [Fact]
    public void Subfolders_count_too()
    {
        Write(Line("m1", 1), Path.Combine("proj", "s1", "subagents", "agent.jsonl"));

        Assert.Equal(1, Output(FirstScan()));
    }

    [Fact]
    public void Broken_lines_do_not_stop_the_scan()
    {
        Write("kaputt \"assistant\"\n" + Line("m1", 1) + "{\"type\":\"assistant\"\n" + Line("m2", 2));

        Assert.Equal(3, Output(FirstScan()));
    }

    [Fact]
    public void Last_line_of_a_duplicate_group_wins()
    {
        Write(Line("m1", 1) + Line("m1", 5) + Line("m1", 7));

        Assert.Equal(7, Output(FirstScan()));
    }

    [Fact]
    public void Duplicate_group_may_span_two_scans()
    {
        Write(Line("m1", 1));
        var scanner = FirstScan();
        Assert.Equal(1, Output(scanner));

        Append(Line("m1", 7));
        NextScan(scanner);

        Assert.Equal(7, Output(scanner));
    }

    [Fact]
    public void Duplicate_group_may_span_a_restart()
    {
        Write(Line("m1", 1));
        FirstScan();

        Append(Line("m1", 7));

        Assert.Equal(7, Output(FirstScan()));
    }

    [Fact]
    public void Replacing_line_may_move_to_another_day_and_model()
    {
        Write(Line("m1", 1, "2026-11-01T21:59:00Z") + Line("m1", 7, "2026-11-01T22:01:00Z", model: "claude-sonnet-5-5"));

        var scanner = FirstScan();

        Assert.Equal(0, Output(scanner, new DateOnly(2026, 11, 1)));
        Assert.Equal(7, Output(scanner, model: "claude-sonnet-5-5"));
    }

    [Fact]
    public void Later_repeat_after_another_message_counts_once()
    {
        Write(Line("m1", 1) + Line("m2", 2) + Line("m1", 1));

        Assert.Equal(3, Output(FirstScan()));
    }

    [Fact]
    public void Same_id_with_other_request_counts_twice()
    {
        Write(Line("m1", 1, request: "r1") + Line("m1", 2, request: "r2"));

        Assert.Equal(3, Output(FirstScan()));
    }

    [Fact]
    public void History_copied_into_a_new_file_counts_once()
    {
        Write(Line("m1", 1) + Line("m2", 2));
        var scanner = FirstScan();

        Write(Line("m1", 1) + Line("m2", 2) + Line("m3", 4), "b.jsonl");
        NextScan(scanner);

        Assert.Equal(7, Output(scanner));
    }

    [Fact]
    public void Copy_found_in_the_same_scan_counts_once()
    {
        Write(Line("m1", 1));
        Write(Line("m1", 1), "b.jsonl");

        Assert.Equal(1, Output(FirstScan()));
    }

    [Fact]
    public void Lines_without_ids_count_each()
    {
        Write(Line("m1", 1, request: null) + Line("m1", 2, request: null));

        Assert.Equal(3, Output(FirstScan()));
    }

    [Fact]
    public void Open_last_line_is_counted_once_it_is_complete()
    {
        var line = Line("m1", 1);
        Write(Line("m0", 2) + line[..20]);
        var scanner = FirstScan();
        Assert.Equal(2, Output(scanner));

        Append(line[20..]);
        NextScan(scanner);

        Assert.Equal(3, Output(scanner));
    }

    [Fact]
    public void Unchanged_files_are_not_read_again()
    {
        Write(Line("m1", 1));
        var time = File.GetLastWriteTimeUtc(Log());
        var scanner = FirstScan();

        // Same size and time, only a real read would notice the new value.
        Write(Line("m1", 9));
        File.SetLastWriteTimeUtc(Log(), time);
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Shorter_file_replaces_its_own_buckets()
    {
        Write(Line("m1", 1) + Line("m2", 2));
        Write(Line("m9", 4), "b.jsonl");
        var scanner = FirstScan();

        Write(Line("m3", 8));
        NextScan(scanner);

        Assert.Equal(12, Output(scanner));
    }

    [Fact]
    public void Shorter_file_may_count_its_old_lines_again()
    {
        Write(Line("m1", 1) + Line("m2", 2));
        var scanner = FirstScan();

        Write(Line("m1", 1));
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Deleted_files_keep_their_buckets()
    {
        Write(Line("m1", 1));
        var scanner = FirstScan();

        File.Delete(Log());
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Deleted_files_keep_their_buckets_across_a_restart()
    {
        Write(Line("m1", 1));
        FirstScan();

        File.Delete(Log());

        Assert.Equal(1, Output(FirstScan()));
    }

    private void WriteAged(string content, string name, TimeSpan age)
    {
        Write(content, name);
        File.SetLastWriteTimeUtc(Log(name), (Now - age).UtcDateTime);
    }

    [Fact]
    public void Old_deleted_file_forgets_its_keys_but_keeps_its_buckets()
    {
        WriteAged(Line("m1", 1), "a.jsonl", TimeSpan.FromDays(46));
        var scanner = FirstScan();

        File.Delete(Log());
        NextScan(scanner);

        Write(Line("m1", 1), "b.jsonl");
        NextScan(scanner);

        // The copy counts again, so the key is gone; the old total stays.
        Assert.Equal(2, Output(scanner));
    }

    [Fact]
    public void Old_deleted_file_with_only_old_days_leaves_the_cache()
    {
        WriteAged(Line("m1", 1, time: "2026-09-01T10:00:00Z"), "a.jsonl", TimeSpan.FromDays(46));
        Write(Line("m2", 2), "b.jsonl");
        var scanner = FirstScan();
        Assert.Equal(1, Output(scanner, new DateOnly(2026, 9, 1)));

        File.Delete(Log());
        NextScan(scanner);

        Assert.Equal(0, Output(scanner, new DateOnly(2026, 9, 1)));
        Assert.Equal(2, Output(scanner));
        Assert.DoesNotContain("a.jsonl", File.ReadAllText(_context.Paths.ClaudeParseCache));
        Assert.Contains("b.jsonl", File.ReadAllText(_context.Paths.ClaudeParseCache));
    }

    [Fact]
    public void Key_stays_known_while_another_file_still_holds_it()
    {
        WriteAged(Line("m1", 1), "a.jsonl", TimeSpan.FromDays(46));
        var scanner = FirstScan();
        Write(Line("m1", 1), "b.jsonl");
        NextScan(scanner);

        File.Delete(Log());
        NextScan(scanner);

        Write(Line("m1", 1), "c.jsonl");
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Truncated_file_does_not_double_count_what_another_file_holds()
    {
        Write(Line("m1", 1) + Line("m2", 2));
        Write(Line("m1", 1) + Line("m5", 5), "b.jsonl");
        var scanner = FirstScan();
        Assert.Equal(8, Output(scanner));

        // b is rewritten with one line: shorter than its offset, so it is read again from 0.
        Write(Line("m3", 4), "b.jsonl");
        NextScan(scanner);

        Assert.Equal(7, Output(scanner));
    }

    [Fact]
    public void Truncated_file_books_again_what_only_it_held()
    {
        Write(Line("m1", 1) + Line("m2", 2));
        Write(Line("m1", 1) + Line("m9", 8), "b.jsonl");
        var scanner = FirstScan();
        Assert.Equal(11, Output(scanner));

        Write(Line("m9", 8), "b.jsonl");
        NextScan(scanner);

        Assert.Equal(11, Output(scanner));
    }

    [Fact]
    public void Repeated_key_replaces_even_when_another_file_holds_it()
    {
        Write(Line("m1", 1), "a.jsonl");
        Write(Line("m1", 1) + Line("m1", 5), "b.jsonl");

        Assert.Equal(1, Output(FirstScan()));
    }

    [Fact]
    public void Young_deleted_file_keeps_its_keys()
    {
        WriteAged(Line("m1", 1), "a.jsonl", TimeSpan.FromDays(44));
        var scanner = FirstScan();

        File.Delete(Log());
        NextScan(scanner);

        Write(Line("m1", 1), "b.jsonl");
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Old_existing_file_keeps_its_keys()
    {
        WriteAged(Line("m1", 1), "a.jsonl", TimeSpan.FromDays(100));
        var scanner = FirstScan();

        Write(Line("m1", 1), "b.jsonl");
        NextScan(scanner);

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Pruning_keeps_the_totals_across_a_restart()
    {
        WriteAged(Line("m1", 1) + Line("m2", 2), "a.jsonl", TimeSpan.FromDays(46));
        var scanner = FirstScan();
        File.Delete(Log());
        NextScan(scanner);
        Assert.Equal(3, Output(scanner));

        var restarted = FirstScan();
        Assert.Equal(3, Output(restarted));

        Write(Line("m3", 4), "b.jsonl");
        NextScan(restarted);
        Assert.Equal(7, Output(restarted));
    }

    [Fact]
    public void Cancelled_scan_prunes_nothing()
    {
        WriteAged(Line("m1", 1), "a.jsonl", TimeSpan.FromDays(46));
        var scanner = FirstScan();
        File.Delete(Log());
        var saved = File.ReadAllText(_context.Paths.ClaudeParseCache);

        _clock.Advance(ClaudeLogScanner.Interval);
        scanner.ScanIfDue(new CancellationToken(canceled: true));

        Assert.Equal(saved, File.ReadAllText(_context.Paths.ClaudeParseCache));

        // The next complete scan prunes.
        NextScan(scanner);
        Assert.NotEqual(saved, File.ReadAllText(_context.Paths.ClaudeParseCache));
        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Cache_values_are_there_before_the_first_scan()
    {
        Write(Line("m1", 1));
        FirstScan();

        Assert.Equal(1, Output(new ClaudeLogScanner(_context)));
    }

    [Fact]
    public void Restart_continues_at_the_offset()
    {
        Write(Line("m1", 1));
        FirstScan();

        Append(Line("m2", 2));

        Assert.Equal(3, Output(FirstScan()));
    }

    [Fact]
    public void Other_schema_version_scans_again()
    {
        Write(Line("m1", 1));
        FirstScan();
        var cache = _context.Paths.ClaudeParseCache;
        File.WriteAllText(cache, File.ReadAllText(cache).Replace(
            $"\"SchemaVersion\":{ClaudeLogScanner.SchemaVersion}",
            "\"SchemaVersion\":0"));

        Write(Line("m1", 5));
        var scanner = new ClaudeLogScanner(_context);
        Assert.Empty(scanner.Days);
        scanner.ScanIfDue();

        Assert.Equal(5, Output(scanner));
    }

    [Fact]
    public void Corrupt_cache_scans_again()
    {
        Write(Line("m1", 1));
        FirstScan();
        File.WriteAllText(_context.Paths.ClaudeParseCache, "kaputt");

        Assert.Equal(1, Output(FirstScan()));
    }

    [Fact]
    public void Scan_runs_at_most_every_five_minutes()
    {
        Write(Line("m1", 1));
        var scanner = FirstScan();
        Append(Line("m2", 2));

        _clock.Advance(ClaudeLogScanner.Interval - TimeSpan.FromSeconds(1));
        Assert.False(scanner.ScanIfDue());
        Assert.Equal(1, Output(scanner));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(scanner.ScanIfDue());
        Assert.Equal(3, Output(scanner));
    }

    [Fact]
    public void Cancelled_scan_stays_due()
    {
        Write(Line("m1", 1));
        var scanner = new ClaudeLogScanner(_context);

        scanner.ScanIfDue(new CancellationToken(canceled: true));
        Assert.Empty(scanner.Days);

        Assert.True(scanner.ScanIfDue());
        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public async Task Async_scan_gives_the_same_result()
    {
        Write(Line("m1", 1));
        var scanner = new ClaudeLogScanner(_context);

        Assert.True(await scanner.ScanIfDueAsync());
        Assert.False(await scanner.ScanIfDueAsync());

        Assert.Equal(1, Output(scanner));
    }

    [Fact]
    public void Cache_holds_neither_ids_nor_text()
    {
        Write(Line("msg_secret", 1, request: "req_secret"));

        FirstScan();

        var content = File.ReadAllText(_context.Paths.ClaudeParseCache);
        Assert.DoesNotContain("msg_secret", content);
        Assert.DoesNotContain("req_secret", content);
    }
}
