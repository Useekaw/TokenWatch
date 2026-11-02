namespace TokenWatch.Core.Providers;

// npm only puts a codex.cmd on PATH on Windows, a process cannot start that without a shell.
// The real binary sits in a platform package below the npm folder.
public sealed record CodexSearchPaths(string? PathVariable, string Home, string AppData, string LocalAppData)
{
    public static CodexSearchPaths Current() => new(
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
}

public static class CodexExecutable
{
    private static readonly (string Package, string Triple)[] WindowsPackages =
    [
        ("codex-win32-x64", "x86_64-pc-windows-msvc"),
        ("codex-win32-arm64", "aarch64-pc-windows-msvc"),
    ];

    public static string? Find(CodexSearchPaths paths, bool windows) =>
        Candidates(paths, windows).FirstOrDefault(File.Exists);

    private static IEnumerable<string> Candidates(CodexSearchPaths paths, bool windows)
    {
        var binary = windows ? "codex.exe" : "codex";
        var folders = (paths.PathVariable ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .ToList();

        // WindowsApps holds store stubs that cannot be started from another process.
        foreach (var folder in folders.Where(folder => !folder.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)))
        {
            yield return Path.Combine(folder, binary);
        }

        yield return Path.Combine(paths.Home, ".local", "bin", binary);

        if (!windows)
        {
            yield break;
        }

        yield return Path.Combine(paths.LocalAppData, "OpenAI", "Codex", "bin", binary);

        foreach (var root in folders.Append(Path.Combine(paths.AppData, "npm")))
        {
            foreach (var candidate in NpmCandidates(Path.Combine(root, "node_modules", "@openai"), binary))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> NpmCandidates(string scope, string binary)
    {
        foreach (var (package, triple) in WindowsPackages)
        {
            string[] packages =
            [
                Path.Combine(scope, "codex", "node_modules", "@openai", package),
                Path.Combine(scope, package),
                Path.Combine(scope, "codex"),
            ];

            foreach (var folder in packages)
            {
                yield return Path.Combine(folder, "vendor", triple, "bin", binary);
                yield return Path.Combine(folder, "vendor", triple, "codex", binary);
            }
        }
    }
}
