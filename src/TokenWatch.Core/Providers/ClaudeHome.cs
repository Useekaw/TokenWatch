namespace TokenWatch.Core.Providers;

internal static class ClaudeHome
{
    public static string Of(ProviderContext context) =>
        context.ConfigDirectory
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
}
