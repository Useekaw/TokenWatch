using TokenWatch.Core.Display;

namespace TokenWatch.App.Platform;

// The primary Windows 11 taskbar. A child window of Shell_TrayWnd shares its visibility and z-order,
// so the readout stays in front after a click on the taskbar and hides with it.
internal static class Taskbar
{
    private const string BarClass = "Shell_TrayWnd";
    private const string NotifyClass = "TrayNotifyWnd";
    private const double BaseDpi = 96;
    private const int OutOfSight = -32000;
    private const nint HwndTop = 0;
    private const nint HwndTopmost = -1;

    public static nint? Find()
    {
        var bar = NativeMethods.FindWindow(BarClass, null);
        return bar == 0 ? null : bar;
    }

    public static double ScaleOf(nint hwnd)
    {
        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / BaseDpi : NativeMethods.GetDpiForSystem() / BaseDpi;
    }

    public static uint DpiOf(nint hwnd) => NativeMethods.GetDpiForWindow(hwnd);

    public static (PixelRect Bar, PixelRect Notify)? Layout(nint bar)
    {
        var notify = NativeMethods.FindWindowEx(bar, 0, NotifyClass, null);
        if (notify == 0
            || !NativeMethods.GetWindowRect(bar, out var barRect)
            || !NativeMethods.GetWindowRect(notify, out var notifyRect))
        {
            return null;
        }

        return (ToPixels(barRect), ToPixels(notifyRect));
    }

    // Returns false if Windows refused the new parent.
    public static bool Attach(nint hwnd, nint bar)
    {
        var style = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlStyle);
        NativeMethods.SetWindowLongPtr(
            hwnd,
            NativeMethods.GwlStyle,
            (nint)((style & ~NativeMethods.WsPopup) | NativeMethods.WsChild | NativeMethods.WsClipSiblings));

        var extended = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLongPtr(
            hwnd,
            NativeMethods.GwlExStyle,
            (nint)((extended | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate) & ~NativeMethods.WsExTopmost));

        NativeMethods.SetParent(hwnd, bar);
        if (NativeMethods.GetParent(hwnd) != bar)
        {
            return false;
        }

        NativeMethods.SetWindowPos(
            hwnd,
            0,
            0,
            0,
            0,
            0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpFrameChanged);
        return true;
    }

    public static bool IsAttached(nint hwnd, nint bar) =>
        NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindow(bar) && NativeMethods.GetParent(hwnd) == bar;

    // Without a place the window keeps a size and moves out of the bar, where the bar clips it.
    // WPF stops drawing a layered window that was hidden or had no size, and does not start again.
    // Always on top of its siblings: after an Explorer restart the taskbar adds its own content
    // windows after ours, they would cover the readout.
    public static void Place(nint hwnd, PixelRect? place, int width, int height)
    {
        var rect = place ?? new PixelRect(OutOfSight, 0, OutOfSight + Math.Max(1, width), Math.Max(1, height));
        NativeMethods.SetWindowPos(
            hwnd, HwndTop, rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
    }

    // A floating readout can lose its topmost flag, then it falls behind other windows. Puts the flag back,
    // true if it was gone. A window that keeps the flag stays where it is, behind other topmost windows if need be.
    public static bool KeepOnTop(nint hwnd)
    {
        var extended = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle);
        if ((extended & NativeMethods.WsExTopmost) != 0)
        {
            return false;
        }

        NativeMethods.SetWindowPos(
            hwnd, HwndTopmost, 0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        return true;
    }

    // Only for top-level windows: no focus on click, no Alt+Tab entry.
    public static void MakeTool(nint hwnd)
    {
        var extended = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLongPtr(
            hwnd,
            NativeMethods.GwlExStyle,
            (nint)(extended | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate));
    }

    private static PixelRect ToPixels(NativeMethods.Rect rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);
}
