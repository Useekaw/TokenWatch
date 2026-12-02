using System.Collections.Concurrent;

namespace TokenWatch.Core.Storage;

public static class AtomicFile
{
    private const int MoveAttempts = 4;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly ConcurrentDictionary<string, object> Gates = new();

    public static void Write(string path, Action<Stream> write, Action<string, string>? move = null)
    {
        var target = Path.GetFullPath(path);
        var temp = target + ".tmp";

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

                MoveWithRetry(temp, target, move ?? MoveOver);
            }
            finally
            {
                DeleteLeftover(temp);
            }
        }
    }

    private static void DeleteLeftover(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover is overwritten next time and must not hide the real result.
        }
    }

    private static void MoveOver(string source, string target) => File.Move(source, target, overwrite: true);

    // Virus scanners and indexers can hold a file for a moment on Windows.
    private static void MoveWithRetry(string source, string target, Action<string, string> move) =>
        WithRetry(() =>
        {
            move(source, target);
            return true;
        });

    public static T WithRetry<T>(Func<T> action)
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
                Thread.Sleep(MoveRetryDelay);
            }
        }
    }
}
