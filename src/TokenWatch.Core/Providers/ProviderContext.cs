using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Providers;

public sealed record ProviderContext(
    HttpClient Http,
    StoragePaths Paths,
    TimeProvider Clock,
    string? ConfigDirectory = null)
{
    public ILogger Log { get; init; } = NullLogger.Instance;

    public ICredentialStore Credentials { get; init; } = NullCredentialStore.Instance;
}
