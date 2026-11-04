using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Tests;

// The stand-in for gh is a shell script.
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class GhCliTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-gh-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static string Touch(string path)
    {
        File.WriteAllText(path, "");
        return path;
    }

    // A shell script stands in for gh, so the process handling runs for real on Linux.
    private string Script(string body)
    {
        var path = Path.Combine(_root, "gh");
        File.WriteAllText(path, $"#!/bin/sh\n{body}\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static Task<string?> Token(GhCli gh, string executable) =>
        gh.TokenAsync(executable, NullLogger.Instance, CancellationToken.None);

    [Fact]
    public void Finds_gh_on_the_path_first()
    {
        var first = Folder("first");
        var second = Folder("second");
        Touch(Path.Combine(second, "gh"));
        var gh = new GhCli(paths: () => new GhSearchPaths($"{first}{Path.PathSeparator}{second}", "/none", "/none"), windows: false);

        Assert.Equal(Path.Combine(second, "gh"), gh.Find());
    }

    [Fact]
    public void Windows_falls_back_to_the_install_folders()
    {
        var programs = Folder("programs");
        var local = Folder("local");
        var installed = Touch(Path.Combine(Folder(Path.Combine("local", "Programs", "GitHub CLI")), "gh.exe"));
        var gh = new GhCli(paths: () => new GhSearchPaths(null, programs, local), windows: true);

        Assert.Equal(installed, gh.Find());

        var machine = Touch(Path.Combine(Folder(Path.Combine("programs", "GitHub CLI")), "gh.exe"));
        Assert.Equal(machine, gh.Find());
    }

    [Fact]
    public void Linux_ignores_the_windows_install_folders()
    {
        Touch(Path.Combine(Folder(Path.Combine("programs", "GitHub CLI")), "gh"));
        var gh = new GhCli(paths: () => new GhSearchPaths("relative/path", Path.Combine(_root, "programs"), _root), windows: false);

        Assert.Null(gh.Find());
    }

    [Fact]
    public async Task Returns_the_printed_token_and_passes_the_arguments()
    {
        var gh = Script("""[ "$*" = "auth token --hostname github.com" ] && echo gho_from_cli""");

        Assert.Equal("gho_from_cli", await Token(new GhCli(), gh));
    }

    [Fact]
    public async Task Failed_exit_gives_no_token()
    {
        var gh = Script("echo 'no oauth token found' >&2; echo gho_partial; exit 1");

        Assert.Null(await Token(new GhCli(), gh));
    }

    [Fact]
    public async Task Empty_or_odd_output_gives_no_token()
    {
        Assert.Null(await Token(new GhCli(), Script("exit 0")));
        Assert.Null(await Token(new GhCli(), Script("echo 'two words'")));
    }

    [Fact]
    public async Task Hanging_gh_is_stopped_after_the_timeout()
    {
        var gh = Script("sleep 30; echo gho_late");
        var started = DateTime.UtcNow;

        Assert.Null(await Token(new GhCli(TimeSpan.FromMilliseconds(300)), gh));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Missing_executable_gives_no_token() =>
        Assert.Null(await Token(new GhCli(), Path.Combine(_root, "missing")));
}
