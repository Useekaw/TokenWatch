using System.Reflection;

namespace TokenWatch.App.Platform;

internal static class AppInfo
{
    // Set by the release build from the tag, a local build without one shows 0.0.0-dev.
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public static string ExePath { get; } = Environment.ProcessPath ?? "";
}
