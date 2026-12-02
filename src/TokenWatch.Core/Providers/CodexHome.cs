using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Providers;

internal static class CodexHome
{
    public static string Of(ProviderContext context) =>
        context.ConfigDirectory
        ?? NonEmpty(Environment.GetEnvironmentVariable("CODEX_HOME"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    public static string AuthFile(string home) => Path.Combine(home, "auth.json");

    public static string SecureFile(string home) => Path.Combine(home, "secrets", "codex_auth.age");

    // Size and write time of the sign-in files. A new sign-in changes it without reading the contents.
    public static string Fingerprint(string home, ILogger log) =>
        $"{Stamp(AuthFile(home), log)}|{Stamp(SecureFile(home), log)}";

    public static bool HasSignInFiles(string home) => File.Exists(AuthFile(home)) || File.Exists(SecureFile(home));

    public static bool UsesSecureStore(string home, ILogger log) =>
        File.Exists(SecureFile(home)) || SelectsKeyring(home, log);

    // Asked on every coordinator loop, so a persistent failure is logged once until a read works again.
    private static bool SelectsKeyring(string home, ILogger log)
    {
        const string key = "read:config.toml";

        try
        {
            var config = Path.Combine(home, "config.toml");
            var selects = File.Exists(config) && File.ReadLines(config).Any(IsKeyringLine);
            if (FailureMemory.End(log, key))
            {
                log.LogInformation("Codex: config.toml readable again");
            }

            return selects;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (FailureMemory.Begin(log, key))
            {
                log.LogWarning("Codex: config.toml not readable: {Error}", LogSafety.Describe(exception));
            }

            return false;
        }
    }

    private static bool IsKeyringLine(string line)
    {
        var parts = line.Split('#')[0].Split('=', 2);
        return parts.Length == 2
            && parts[0].Trim() == "cli_auth_credentials_store"
            && parts[1].Trim().Trim('"', '\'') is "keyring" or "auto";
    }

    private static string Stamp(string path, ILogger log)
    {
        var key = "stamp:" + Path.GetFileName(path);

        try
        {
            var file = new FileInfo(path);
            var stamp = file.Exists ? $"{file.LastWriteTimeUtc.Ticks}:{file.Length}" : "-";
            FailureMemory.End(log, key);
            return stamp;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Part of the sign-in fingerprint, read on every refresh.
            if (FailureMemory.Begin(log, key))
            {
                log.LogWarning(
                    "Codex: {File} not inspectable: {Error}",
                    Path.GetFileName(path),
                    LogSafety.Describe(exception));
            }

            return "?";
        }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
