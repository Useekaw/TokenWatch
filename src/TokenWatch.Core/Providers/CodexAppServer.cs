using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TokenWatch.Core.Providers;

public interface ICodexAppServer
{
    Task<CodexRpcReading> ReadAsync(string executable, string home, ILogger log, CancellationToken ct);
}

public sealed class CodexAppServer : ICodexAppServer
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(2);

    private readonly TimeSpan _timeout;

    public CodexAppServer(TimeSpan? timeout = null) => _timeout = timeout ?? DefaultTimeout;

    public async Task<CodexRpcReading> ReadAsync(string executable, string home, ILogger log, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);

        using var process = new Process { StartInfo = StartInfo(executable, home) };
        process.Start();
        log.LogDebug("Codex: app-server started");

        // Reading stderr keeps the process from blocking on a full pipe. Its text stays out of the log.
        var errorLines = CountLinesAsync(process.StandardError, log);

        // On Windows a read from the pipe of a child does not end on cancel. The kill closes the pipe.
        using var kill = limit.Token.Register(() => Kill(process, log));

        try
        {
            var reading = await CodexRpc.ExchangeAsync(process.StandardInput, process.StandardOutput, log, limit.Token);

            // A killed process looks like one that closed stdout, the time limit must stay a time limit.
            limit.Token.ThrowIfCancellationRequested();
            process.StandardInput.Close();
            await WaitForExitAsync(process, log, ct);
            return reading;
        }
        catch (IOException) when (!limit.IsCancellationRequested)
        {
            // Died before reading stdin, which looks the same as closing stdout early.
            log.LogWarning("Codex: app-server closed stdin");
            return new CodexRpcReading(null, null, false);
        }
        finally
        {
            await StopAsync(process, errorLines, log);
        }
    }

    private static async Task StopAsync(Process process, Task<int> errorLines, ILogger log)
    {
        if (Kill(process, log))
        {
            return;
        }

        // A child that inherited stderr can keep it open past the exit.
        await Task.WhenAny(errorLines, Task.Delay(ExitGrace));
        log.LogDebug(
            "Codex: app-server exited with {ExitCode}, {Lines} stderr lines",
            process.ExitCode,
            errorLines.IsCompleted ? errorLines.Result : -1);
    }

    // False when the process had already exited by itself.
    private static bool Kill(Process process, ILogger log)
    {
        try
        {
            if (process.HasExited)
            {
                return false;
            }

            process.Kill(entireProcessTree: true);
            log.LogDebug("Codex: app-server killed");
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It ended between the check and the kill, or is already on its way out.
            log.LogDebug("Codex: app-server ended before it was killed");
        }

        return true;
    }

    private static async Task WaitForExitAsync(Process process, ILogger log, CancellationToken ct)
    {
        try
        {
            await process.WaitForExitAsync(ct).WaitAsync(ExitGrace, ct);
        }
        catch (TimeoutException)
        {
            log.LogDebug("Codex: app-server still running {Seconds} s after stdin closed", ExitGrace.TotalSeconds);
        }
    }

    private static ProcessStartInfo StartInfo(string executable, string home)
    {
        var info = new ProcessStartInfo(executable)
        {
            ArgumentList = { "-s", "read-only", "-a", "never", "app-server" },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        info.Environment["CODEX_HOME"] = home;
        return info;
    }

    private static async Task<int> CountLinesAsync(StreamReader reader, ILogger log)
    {
        var lines = 0;

        try
        {
            while (await reader.ReadLineAsync() is not null)
            {
                lines++;
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The pipe closed with the process, the count so far is all that is wanted.
            log.LogDebug("Codex: app-server stderr closed after {Lines} lines", lines);
            return lines;
        }

        return lines;
    }
}
