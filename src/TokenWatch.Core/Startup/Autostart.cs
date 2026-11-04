namespace TokenWatch.Core.Startup;

public enum AutostartChange
{
    None,
    Write,
    Remove,
}

// The value under HKCU\...\Run. TokenWatch is portable, so its path can change with every move or update.
public static class Autostart
{
    public const string ValueName = "TokenWatch";

    public static string Command(string exePath) => $"\"{exePath}\"";

    // Off removes only the value of this name, which belongs to TokenWatch. Paths compare without case, as on Windows.
    public static AutostartChange Decide(bool enabled, string? current, string exePath)
    {
        if (!enabled)
        {
            return current is null ? AutostartChange.None : AutostartChange.Remove;
        }

        return string.Equals(current?.Trim(), Command(exePath), StringComparison.OrdinalIgnoreCase)
            ? AutostartChange.None
            : AutostartChange.Write;
    }

    // Task Manager keeps its own switch under Explorer\StartupApproved\Run. An odd first byte means switched off there.
    public static bool IsBlocked(byte[]? approved) => approved is { Length: > 0 } && (approved[0] & 1) == 1;
}
