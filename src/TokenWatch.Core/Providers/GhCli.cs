using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TokenWatch.Core.Providers;

// The GitHub CLI hands out its own token, wherever it keeps it, and renews an expiring one on the way.
public interface IGhCli
{
    string? Find();

    Task<string?> TokenAsync(string executable, ILogger log, CancellationToken ct);
}

public sealed record GhSearchPaths(string? PathVariable, string ProgramFiles, string LocalAppData)
{
    public static GhSearchPaths Current() => new(
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
}

public sealed class GhCli : IGhCli
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _timeout;
    private readonly Func<GhSearchPaths> _paths;
    private readonly bool _windows;

    public GhCli(TimeSpan? timeout = null, Func<GhSearchPaths>? paths = null, bool? windows = null)
    {
        _timeout = timeout ?? DefaultTimeout;
        _paths = paths ?? GhSearchPaths.Current;
        _windows = windows ?? OperatingSystem.IsWindows();
    }

    public string? Find() => Candidates(_paths(), _windows).FirstOrDefault(File.Exists);

    public async Task<string?> TokenAsync(string executable, ILogger log, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable)
            {
                ArgumentList = { "auth", "token", "--hostname", "github.com" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };

        try
        {
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);

            // Its text stays out of the log, only drained so the process cannot block on a full pipe.
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            var token = (await output).Trim();
            await errors;

            log.LogDebug("Copilot: gh exited with {ExitCode}, token {Token}", process.ExitCode, token.Length > 0);
            return process.ExitCode == 0 && token.Length > 0 && !token.Any(char.IsWhiteSpace) ? token : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Copilot: gh took longer than {Seconds} s", _timeout.TotalSeconds);
            Stop(process);
            return null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            log.LogWarning("Copilot: gh could not run: {Error}", exception.GetType().Name);
            return null;
        }
        finally
        {
            if (ct.IsCancellationRequested)
            {
                Stop(process);
            }
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Never started or already gone.
        }
    }

    private static IEnumerable<string> Candidates(GhSearchPaths paths, bool windows)
    {
        var binary = windows ? "gh.exe" : "gh";
        var folders = (paths.PathVariable ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified);

        foreach (var folder in folders)
        {
            yield return Path.Combine(folder, binary);
        }

        if (windows)
        {
            // Install folders of the MSI and of a per-user install, for an app started without the user's PATH.
            yield return Path.Combine(paths.ProgramFiles, "GitHub CLI", binary);
            yield return Path.Combine(paths.LocalAppData, "Programs", "GitHub CLI", binary);
        }
    }
}
