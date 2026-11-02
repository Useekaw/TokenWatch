using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Tests;

public sealed class CodexExecutableTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Create(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private CodexSearchPaths Paths(params string[] folders) => new(
        string.Join(Path.PathSeparator, folders),
        Path.Combine(_root, "home"),
        Path.Combine(_root, "roaming"),
        Path.Combine(_root, "local"));

    [Fact]
    public void Nothing_found_gives_null() => Assert.Null(CodexExecutable.Find(Paths(_root), windows: true));

    [Fact]
    public void Path_wins_on_linux()
    {
        var expected = Create("bin", "codex");
        Create("home", ".local", "bin", "codex");

        Assert.Equal(expected, CodexExecutable.Find(Paths(Path.Combine(_root, "bin")), windows: false));
    }

    [Fact]
    public void Local_bin_is_the_fallback()
    {
        var expected = Create("home", ".local", "bin", "codex");

        Assert.Equal(expected, CodexExecutable.Find(Paths(), windows: false));
    }

    [Fact]
    public void Cmd_shim_alone_is_not_a_binary()
    {
        Create("roaming", "npm", "codex.cmd");

        Assert.Null(CodexExecutable.Find(Paths(Path.Combine(_root, "roaming", "npm")), windows: true));
    }

    [Theory]
    [InlineData("codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin")]
    [InlineData("codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "codex")]
    [InlineData("codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "codex")]
    [InlineData("codex-win32-arm64", "vendor", "aarch64-pc-windows-msvc", "bin")]
    [InlineData("codex", "vendor", "x86_64-pc-windows-msvc", "codex")]
    public void Npm_layouts_resolve_to_the_real_binary(params string[] parts)
    {
        var expected = Create(["roaming", "npm", "node_modules", "@openai", .. parts, "codex.exe"]);

        Assert.Equal(expected, CodexExecutable.Find(Paths(), windows: true));
    }

    [Fact]
    public void Npm_prefix_on_path_is_searched()
    {
        var expected = Create("nvm", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");

        Assert.Equal(expected, CodexExecutable.Find(Paths(Path.Combine(_root, "nvm")), windows: true));
    }

    [Fact]
    public void Store_stub_is_skipped()
    {
        Create("WindowsApps", "codex.exe");

        Assert.Null(CodexExecutable.Find(Paths(Path.Combine(_root, "WindowsApps")), windows: true));
    }

    [Fact]
    public void Quoted_and_relative_path_entries_are_handled()
    {
        var expected = Create("bin", "codex");

        Assert.Equal(expected, CodexExecutable.Find(Paths("relative", $"\"{Path.Combine(_root, "bin")}\""), windows: false));
    }
}
