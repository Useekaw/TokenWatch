using System.IO;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Startup;

namespace TokenWatch.App.Platform;

// HKCU needs no admin rights. Task Manager's own switch is only read, never overruled.
internal static class AutostartRegistry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static void Apply(bool enabled, string exePath, ILogger log)
    {
        // Without a known path an empty command would land in the Run key.
        if (exePath.Length == 0)
        {
            log.LogWarning("Autostart not changed: path of the exe unknown");
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var current = key.GetValue(Autostart.ValueName) as string;

            switch (Autostart.Decide(enabled, current, exePath))
            {
                case AutostartChange.Write:
                    key.SetValue(Autostart.ValueName, Autostart.Command(exePath));
                    log.LogInformation("Autostart set to {Path}", exePath);
                    break;
                case AutostartChange.Remove:
                    key.DeleteValue(Autostart.ValueName, throwOnMissingValue: false);
                    log.LogInformation("Autostart removed");
                    break;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            log.LogWarning("Autostart not changed: {Error}", LogSafety.Describe(exception));
        }
    }

    public static bool IsBlocked()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return Autostart.IsBlocked(key?.GetValue(Autostart.ValueName) as byte[]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
