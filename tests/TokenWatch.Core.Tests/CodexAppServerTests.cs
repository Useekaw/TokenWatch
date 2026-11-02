using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Providers;

namespace TokenWatch.Core.Tests;

// Runs a real child process, a shell script stands in for codex.
public sealed class CodexAppServerTests : IDisposable
{
    private const string Protocol = """
        read line
        echo '{"method":"configWarning","params":{}}'
        echo '{"id":1,"result":{}}'
        read line; read line; read line
        echo '{"id":3,"result":{"account":{"type":"chatgpt","planType":"plus"},"requiresOpenaiAuth":true}}'
        echo 'secret stderr text' >&2
        echo '{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":4}}}}'
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("tokenwatch-").FullName;
    private readonly RecordingLogger _log = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Script(string body)
    {
        var path = Path.Combine(_root, "codex");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [Fact]
    public async Task Reads_limits_from_a_real_process()
    {
        var reading = await new CodexAppServer().ReadAsync(
            Script(Protocol + "\ncat >/dev/null"),
            _root,
            _log,
            CancellationToken.None);

        Assert.Contains("usedPercent", reading.LimitsJson);
        Assert.Equal("plus", reading.Plan);
        Assert.Contains("exited with 0, 1 stderr lines", _log.AllText);
        Assert.DoesNotContain("secret stderr", _log.AllText);
    }

    [Fact]
    public async Task Passes_arguments_and_home()
    {
        var script = Script("""
            printf '%s ' "$@" > "$CODEX_HOME/args"
            """ + "\n" + Protocol);

        await new CodexAppServer().ReadAsync(script, _root, _log, CancellationToken.None);

        Assert.Equal("-s read-only -a never app-server ", File.ReadAllText(Path.Combine(_root, "args")));
    }

    [Fact]
    public async Task Dying_process_gives_an_empty_reading()
    {
        var reading = await new CodexAppServer().ReadAsync(Script("exit 3"), _root, _log, CancellationToken.None);

        Assert.Null(reading.LimitsJson);
        Assert.False(reading.SignedOut);
    }

    [Fact]
    public async Task Hanging_process_is_cut_off_and_killed()
    {
        var script = Script("echo $$ > \"$CODEX_HOME/pid\"\nexec sleep 60");
        var server = new CodexAppServer(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => server.ReadAsync(script, _root, _log, CancellationToken.None));

        var pid = int.Parse(File.ReadAllText(Path.Combine(_root, "pid")));
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public async Task Process_that_keeps_running_after_answering_is_killed()
    {
        var reading = await new CodexAppServer().ReadAsync(
            Script(Protocol + "\nexec sleep 60"),
            _root,
            _log,
            CancellationToken.None);

        Assert.NotNull(reading.LimitsJson);
        Assert.Contains("killed", _log.AllText);
    }

    [Fact]
    public async Task Missing_binary_throws_for_the_provider_to_catch() =>
        await Assert.ThrowsAsync<Win32Exception>(() => new CodexAppServer().ReadAsync(
            Path.Combine(_root, "missing"),
            _root,
            _log,
            CancellationToken.None));
}
