using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Providers;

public sealed record ProviderContext(
    HttpClient Http,
    StoragePaths Paths,
    TimeProvider Clock,
    string? ConfigDirectory = null);
