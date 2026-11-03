using System.Runtime.InteropServices;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Platform;

// WPF works in device independent units, Win32 in pixels. The app is per monitor aware,
// so every conversion uses the scale of the monitor it is about.
internal static class ScreenInfo
{
    private const double BaseDpi = 96;

    // The tray icons live in the primary taskbar.
    public static double Scale => Taskbar.Find() is { } bar ? Taskbar.ScaleOf(bar) : ScaleAt(default);

    public static ScreenPoint Cursor()
    {
        NativeMethods.GetCursorPos(out var point);
        var scale = ScaleAt(point);
        return new ScreenPoint(point.X / scale, point.Y / scale);
    }

    public static ScreenArea WorkAreaAt(ScreenPoint point)
    {
        // A point in units maps back to pixels with the scale of the monitor under the cursor,
        // good enough for one monitor or several with the same scale.
        NativeMethods.GetCursorPos(out var cursor);
        var scale = ScaleAt(cursor);
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.Point { X = (int)(point.X * scale), Y = (int)(point.Y * scale) },
            NativeMethods.MonitorDefaultToNearest);
        scale = ScaleOf(monitor);

        var info = new NativeMethods.MonitorInfo
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.MonitorInfo>(),
        };
        NativeMethods.GetMonitorInfo(monitor, ref info);

        var work = info.Work;
        return new ScreenArea(
            work.Left / scale,
            work.Top / scale,
            (work.Right - work.Left) / scale,
            (work.Bottom - work.Top) / scale);
    }

    private static double ScaleAt(NativeMethods.Point point) =>
        ScaleOf(NativeMethods.MonitorFromPoint(point, NativeMethods.MonitorDefaultToNearest));

    private static double ScaleOf(nint monitor) =>
        NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MdtEffectiveDpi, out var dpi, out _) == 0 && dpi > 0
            ? dpi / BaseDpi
            : NativeMethods.GetDpiForSystem() / BaseDpi;
}
