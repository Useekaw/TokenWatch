using System.Security.Cryptography;
using System.Text;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Providers;

public sealed class ClaudeTokenGate(StoragePaths paths)
{
    private const int MaxEntries = 16;
    private const int KeyLength = 16;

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
            JsonFile.Write(paths.ClaudeTokenGate, kept);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without the file the next refresh asks again and gets the same 401.
        }
    }

    private Dictionary<string, DateTimeOffset> Load() =>
        JsonFile.Read<Dictionary<string, DateTimeOffset>>(paths.ClaudeTokenGate) ?? [];
}
