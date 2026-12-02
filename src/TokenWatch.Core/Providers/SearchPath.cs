namespace TokenWatch.Core.Providers;

internal static class SearchPath
{
    // Lazy, a caller that reuses the folders materializes them.
    public static IEnumerable<string> Folders(string? pathVariable) =>
        (pathVariable ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified);
}
