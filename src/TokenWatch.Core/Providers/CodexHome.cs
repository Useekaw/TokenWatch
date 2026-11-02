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
    public static string Fingerprint(string home) => $"{Stamp(AuthFile(home))}|{Stamp(SecureFile(home))}";

    public static bool HasSignInFiles(string home) => File.Exists(AuthFile(home)) || File.Exists(SecureFile(home));

    public static bool UsesSecureStore(string home) => File.Exists(SecureFile(home)) || SelectsKeyring(home);

    private static bool SelectsKeyring(string home)
    {
        try
        {
            var config = Path.Combine(home, "config.toml");
            return File.Exists(config) && File.ReadLines(config).Any(IsKeyringLine);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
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

    private static string Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? $"{file.LastWriteTimeUtc.Ticks}:{file.Length}" : "-";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "?";
        }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
