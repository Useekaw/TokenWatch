using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Tests;

public sealed class TokenWatchLogTests : IDisposable
{
    private readonly StoragePaths _paths = new(Directory.CreateTempSubdirectory("tokenwatch-").FullName);

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private string LogFolder => Path.GetDirectoryName(_paths.LogFile)!;

    [Fact]
    public void All_levels_from_debug_reach_the_file()
    {
        using (var factory = TokenWatchLog.CreateFactory(_paths))
        {
            var log = factory.CreateLogger("test");
            log.LogTrace("trace line");
            log.LogDebug("debug line");
            log.LogInformation("info line");
            log.LogWarning("warning line");
            log.LogError("error line");
            log.LogCritical("fatal line");
        }

        var lines = File.ReadAllLines(_paths.LogFile);

        Assert.Equal(5, lines.Length);
        Assert.Contains("[DBG] debug line", lines[0]);
        Assert.Contains("[INF] info line", lines[1]);
        Assert.Contains("[WRN] warning line", lines[2]);
        Assert.Contains("[ERR] error line", lines[3]);
        Assert.Contains("[FTL] fatal line", lines[4]);
    }

    [Fact]
    public void Exception_objects_never_reach_the_file()
    {
        using (var factory = TokenWatchLog.CreateFactory(_paths))
        {
            factory.CreateLogger("test").LogError(new IOException("/home/someone/secret"), "failed");
        }

        Assert.DoesNotContain("someone", File.ReadAllText(_paths.LogFile));
    }

    [Fact]
    public void Files_roll_at_the_size_limit_and_stay_bounded()
    {
        var line = new string('x', 64 * 1024);

        using (var factory = TokenWatchLog.CreateFactory(_paths))
        {
            var log = factory.CreateLogger("test");
            for (var index = 0; index < 400; index++)
            {
                log.LogInformation("{Line}", line);
            }
        }

        var files = Directory.GetFiles(LogFolder).Select(file => new FileInfo(file)).ToList();

        Assert.Equal(TokenWatchLog.RetainedFiles, files.Count);

        // Serilog checks the size before a write, one line can pass the limit.
        Assert.All(files, file => Assert.True(file.Length <= TokenWatchLog.MaxFileBytes + (2 * line.Length)));
        Assert.Contains(files, file => file.Name.StartsWith("tokenwatch_0", StringComparison.Ordinal));
    }
}
