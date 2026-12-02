using System.Net.Http.Headers;

namespace TokenWatch.Core.Providers;

internal static class UserAgents
{
    public static readonly ProductInfoHeaderValue TokenWatch = new(
        "TokenWatch",
        typeof(UserAgents).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
}
