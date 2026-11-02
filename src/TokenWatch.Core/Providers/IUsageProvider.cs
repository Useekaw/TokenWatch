using TokenWatch.Core.Models;

namespace TokenWatch.Core.Providers;

public interface IUsageProvider
{
    ToolId Id { get; }

    bool IsConfigured(ProviderContext context);

    Task<RefreshOutcome> RefreshAsync(
        ProviderContext context,
        ProviderUsageSnapshot? previous,
        CancellationToken ct);
}
