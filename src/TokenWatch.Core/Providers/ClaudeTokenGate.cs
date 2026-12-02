using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Providers;

public sealed class ClaudeTokenGate(StoragePaths paths, ILogger? log = null)
{
    private const int MaxEntries = 16;
    private const int KeyLength = 16;
    private const string SaveKey = "save:claude-token-gate";

    private readonly ILogger _log = log ?? NullLogger.Instance;

    public static string KeyOf(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..KeyLength];

    public bool IsBlocked(string token, DateTimeOffset now) =>
        Load().TryGetValue(KeyOf(token), out var until) && now < until;

    public void Block(string token, DateTimeOffset now, DateTimeOffset until)
    {
        var entries = Load();
        entries[KeyOf(token)] = until;

        var kept = entries
            .Where(entry => entry.Value > now)
            .OrderByDescending(entry => entry.Value)
            .Take(MaxEntries)
            .ToDictionary();

        try
        {
            JsonFile.Write(paths.ClaudeTokenGate, kept, _log);
            if (FailureMemory.End(_log, SaveKey))
            {
                _log.LogInformation("{File} saved again", Path.GetFileName(paths.ClaudeTokenGate));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without the file the next refresh asks again and gets the same 401.
            if (FailureMemory.Begin(_log, SaveKey))
            {
                _log.LogWarning(
                    "{File} not saved, the rejected token is asked again: {Error}",
                    Path.GetFileName(paths.ClaudeTokenGate),
                    LogSafety.Describe(exception));
            }
        }
    }

    // Read on every refresh, JsonFile logs a persistent read failure only once.
    private Dictionary<string, DateTimeOffset> Load() =>
        JsonFile.Read<Dictionary<string, DateTimeOffset>>(paths.ClaudeTokenGate, _log) ?? [];
}
