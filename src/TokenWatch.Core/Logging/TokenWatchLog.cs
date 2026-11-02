using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Logging;

public static class TokenWatchLog
{
    public const long MaxFileBytes = 1024 * 1024;
    public const int RetainedFiles = 10;

    // The template has no {Exception} on purpose: exception messages and stacks can carry paths.
    private const string Template =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}";

    public static ILoggerFactory CreateFactory(StoragePaths paths)
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                paths.LogFile,
                outputTemplate: Template,
                rollingInterval: RollingInterval.Infinite,
                fileSizeLimitBytes: MaxFileBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: RetainedFiles)
            .CreateLogger();

        return new SerilogLoggerFactory(logger, dispose: true);
    }
}
