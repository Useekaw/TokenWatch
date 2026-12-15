using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Pricing;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

using DayModels = System.Collections.Generic.Dictionary<string, TokenWatch.Core.Pricing.TokenUsage>;

namespace TokenWatch.Core.Parsing;

public sealed class ClaudeLogScanner
{
    public const int SchemaVersion = 1;

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private const int KeyLength = 16;
    private const string SaveKey = "save:claude-parse-cache";

    // Sits safely above Claude Code's 30-day log retention and the longest period shown, a month.
    private static readonly TimeSpan FileRetention = TimeSpan.FromDays(45);

    private static readonly EnumerationOptions AllLogs = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    private readonly ProviderContext _context;
    private readonly Lock _gate = new();
    private readonly ParseCache _cache;
    private readonly HashSet<string> _seen;
    private DateTimeOffset _nextScan = DateTimeOffset.MinValue;
    private volatile IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> _days;

    public ClaudeLogScanner(ProviderContext context)
    {
        _context = context;
        var stored = JsonFile.Read<ParseCache>(context.Paths.ClaudeParseCache, context.Log);
        _cache = stored?.SchemaVersion == SchemaVersion ? stored : new ParseCache(SchemaVersion, []);
        _seen = _cache.Files.Values.SelectMany(file => file.Keys).ToHashSet();
        _days = Merge(_cache);
    }

    public IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> Days => _days;

    public Task<bool> ScanIfDueAsync(CancellationToken ct = default) => Task.Run(() => ScanIfDue(ct), ct);

    public bool ScanIfDue(CancellationToken ct = default)
    {
        lock (_gate)
        {
            var now = _context.Clock.GetUtcNow();
            if (now < _nextScan)
            {
                return false;
            }

            Scan(ct);

            // A cancelled scan stopped early, the rest stays due.
            if (!ct.IsCancellationRequested)
            {
                _nextScan = now + Interval;
            }

            return true;
        }
    }

    private void Scan(CancellationToken ct)
    {
        var changed = false;

        // Ordinal order keeps the result stable when the same line sits in two files.
        var paths = LogFiles().Order(StringComparer.Ordinal).ToList();

        foreach (var path in paths)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            changed |= ScanFile(path);
        }

        if (!ct.IsCancellationRequested)
        {
            changed |= PruneFiles(paths);
        }

        if (changed)
        {
            _days = Merge(_cache);
            Save();
        }
    }

    // Deleted logs lose their dedupe data after a while. Once all their days are that old as well,
    // no period shown reaches them any more and the whole entry goes.
    private bool PruneFiles(List<string> found)
    {
        var present = found.ToHashSet();
        var now = _context.Clock.GetUtcNow();
        var limit = now.UtcDateTime - FileRetention;
        var oldestDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now - FileRetention, _context.Clock.LocalTimeZone).DateTime);
        var pruned = false;

        foreach (var (path, file) in _cache.Files.ToList())
        {
            if (file.ModifiedUtc >= limit || present.Contains(path))
            {
                continue;
            }

            if (file.Days.Keys.All(day => day < oldestDay))
            {
                _cache.Files.Remove(path);
                pruned = true;
            }
            else if (file.Keys.Count > 0 || file.Last is not null)
            {
                file.Keys.Clear();
                file.Last = null;
                pruned = true;
            }
        }

        if (pruned)
        {
            RebuildSeen();
        }

        return pruned;
    }

    private IEnumerable<string> LogFiles()
    {
        var folder = Path.Combine(ClaudeHome.Of(_context), "projects");
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.jsonl", AllLogs) : [];
    }

    private bool ScanFile(string path)
    {
        var known = _cache.Files.TryGetValue(path, out var file);
        file ??= new CachedFile();

        try
        {
            var info = new FileInfo(path);
            var modified = info.LastWriteTimeUtc;
            var length = info.Length;

            if (known && file.ModifiedUtc == modified && file.Length == length)
            {
                return false;
            }

            _cache.Files[path] = file;

            IncrementalJsonlReader.Read(
                path,
                file.Offset,
                (line, end) =>
                {
                    if (ClaudeLogParser.Parse(line) is { } entry)
                    {
                        Book(file, entry);
                    }

                    file.Offset = end;
                },
                () => Forget(file));

            file.ModifiedUtc = modified;
            file.Length = length;
            if (FailureMemory.End(_context.Log, ScanKey(path)))
            {
                _context.Log.LogInformation("Claude: log {File} readable again", Path.GetFileName(path));
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The offset follows each line, the next scan continues behind the last booked one.
            // The scan repeats every few minutes, so a file that stays locked is logged once.
            if (FailureMemory.Begin(_context.Log, ScanKey(path)))
            {
                _context.Log.LogWarning(
                    "Claude: log {File} not readable, retried next scan: {Error}",
                    Path.GetFileName(path),
                    LogSafety.Describe(exception));
            }

            return _cache.Files.ContainsKey(path);
        }
    }

    private void Forget(CachedFile file)
    {
        file.Keys.Clear();
        file.Days.Clear();
        file.Last = null;
        file.Offset = 0;
        RebuildSeen();
    }

    // A key may sit in several files, it stays known while any of them holds it.
    private void RebuildSeen()
    {
        _seen.Clear();
        _seen.UnionWith(_cache.Files.Values.SelectMany(file => file.Keys));
    }

    private void Book(CachedFile file, ClaudeLogEntry entry)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(entry.Timestamp, _context.Clock.LocalTimeZone).DateTime);

        if (entry.Key is null)
        {
            Add(file, day, entry.Model, entry.Usage);
            return;
        }

        var key = Shorten(entry.Key);

        if (file.Last is { } last && last.Key == key)
        {
            Remove(file, last);
        }
        else
        {
            // Every keyed message is recorded in its file, booked or not, so it outlives the file that booked it.
            file.Keys.Add(key);

            if (!_seen.Add(key))
            {
                return;
            }
        }

        Add(file, day, entry.Model, entry.Usage);
        file.Last = new BookedLine(key, day, entry.Model, entry.Usage);
    }

    private static void Add(CachedFile file, DateOnly day, string model, TokenUsage usage)
    {
        if (!file.Days.TryGetValue(day, out var models))
        {
            file.Days[day] = models = [];
        }

        models[model] = models.TryGetValue(model, out var sum) ? sum + usage : usage;
    }

    private static void Remove(CachedFile file, BookedLine line)
    {
        var models = file.Days[line.Day];
        var rest = models[line.Model] - line.Usage;

        if (rest == new TokenUsage())
        {
            models.Remove(line.Model);
        }
        else
        {
            models[line.Model] = rest;
        }

        if (models.Count == 0)
        {
            file.Days.Remove(line.Day);
        }
    }

    private static string Shorten(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..KeyLength];

    private static Dictionary<DateOnly, IReadOnlyDictionary<string, TokenUsage>> Merge(ParseCache cache)
    {
        var merged = new Dictionary<DateOnly, DayModels>();

        foreach (var (day, models) in cache.Files.Values.SelectMany(file => file.Days))
        {
            if (!merged.TryGetValue(day, out var target))
            {
                merged[day] = target = [];
            }

            foreach (var (model, usage) in models)
            {
                target[model] = target.TryGetValue(model, out var sum) ? sum + usage : usage;
            }
        }

        return merged.ToDictionary(pair => pair.Key, pair => (IReadOnlyDictionary<string, TokenUsage>)pair.Value);
    }

    private void Save()
    {
        try
        {
            JsonFile.Write(_context.Paths.ClaudeParseCache, _cache, _context.Log);
            if (FailureMemory.End(_context.Log, SaveKey))
            {
                _context.Log.LogInformation("{File} saved again", Path.GetFileName(_context.Paths.ClaudeParseCache));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Values stay in memory and the next change writes them again.
            if (FailureMemory.Begin(_context.Log, SaveKey))
            {
                _context.Log.LogWarning(
                    "{File} not saved, will retry with the next change: {Error}",
                    Path.GetFileName(_context.Paths.ClaudeParseCache),
                    LogSafety.Describe(exception));
            }
        }
    }

    private static string ScanKey(string path) => "scan:" + Path.GetFileName(path);

    internal sealed record ParseCache(int SchemaVersion, Dictionary<string, CachedFile> Files);

    internal sealed record BookedLine(string Key, DateOnly Day, string Model, TokenUsage Usage);

    internal sealed class CachedFile
    {
        public long Offset { get; set; }

        public long Length { get; set; }

        public DateTime ModifiedUtc { get; set; }

        public BookedLine? Last { get; set; }

        public HashSet<string> Keys { get; set; } = [];

        public Dictionary<DateOnly, DayModels> Days { get; set; } = [];
    }
}
