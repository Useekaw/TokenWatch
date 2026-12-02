using System.Windows.Automation;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Platform;

// The Windows 11 taskbar is XAML, its buttons have no windows of their own. UI Automation still finds them by id.
// Slow and across processes, so the readout host calls it off the UI thread and keeps the result.
internal static class TaskbarElements
{
    private const string StartId = "StartButton";
    private const string WidgetsId = "WidgetsButton";

    // Screen pixels like GetWindowRect, the app is per-monitor aware. Null for the start button means: not found.
    public static (PixelRect? Start, PixelRect? Widgets) Find(nint bar)
    {
        try
        {
            var root = AutomationElement.FromHandle(bar);
            return (Bounds(root, StartId), Bounds(root, WidgetsId));
        }
        catch (Exception exception) when (exception is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Explorer restarting, the next round asks again.
            return (null, null);
        }
    }

    private static PixelRect? Bounds(AutomationElement root, string id)
    {
        var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        if (element?.Current.BoundingRectangle is not { IsEmpty: false } rect || rect.Width <= 0)
        {
            return null;
        }

        return new PixelRect((int)Math.Round(rect.Left), (int)Math.Round(rect.Top), (int)Math.Round(rect.Right), (int)Math.Round(rect.Bottom));
    }
}
