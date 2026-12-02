using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Storage;

public static class AtomicFile
{
    private const int MoveAttempts = 4;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly ConcurrentDictionary<string, object> Gates = new();

    public static void Write(string path, Action<Stream> write, Action<string, string>? move = null, ILogger? log = null)
    {
        var target = Path.GetFullPath(path);
        var temp = target + ".tmp";
        log ??= NullLogger.Instance;

        // The temp name is fixed, so two writers of one file must not overlap.
        lock (Gates.GetOrAdd(target, _ => new object()))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(flushToDisk: true);
                }

                MoveWithRetry(temp, target, move ?? MoveOver, log);
            }
            finally
            {
                DeleteLeftover(temp, log);
            }
        }
    }

    private static void DeleteLeftover(string temp, ILogger log)
    {
        var name = Path.GetFileName(temp);

        try
        {
            File.Delete(temp);
            FailureMemory.End(log, "leftover:" + name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover is overwritten next time and must not hide the real result.
            if (FailureMemory.Begin(log, "leftover:" + name))
            {
                log.LogWarning("{File} could not be deleted: {Error}", name, LogSafety.Describe(exception));
            }
        }
    }

    private static void MoveOver(string source, string target) => File.Move(source, target, overwrite: true);

    // Virus scanners and indexers can hold a file for a moment on Windows.
    private static void MoveWithRetry(string source, string target, Action<string, string> move, ILogger log) =>
        WithRetry(
            () =>
            {
                move(source, target);
                return true;
            },
            log);

    // Gives up after the last attempt by throwing, the caller logs that as the real failure.
    public static T WithRetry<T>(Func<T> action, ILogger? log = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception exception) when (
                attempt < MoveAttempts && exception is IOException or UnauthorizedAccessException)
            {
                log?.LogDebug(
                    "File access failed, attempt {Attempt} of {Attempts}: {Error}",
                    attempt,
                    MoveAttempts,
                    LogSafety.Describe(exception));
                Thread.Sleep(MoveRetryDelay);
            }
        }
    }
}
