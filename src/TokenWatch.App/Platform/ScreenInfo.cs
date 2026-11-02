using System.Runtime.InteropServices;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Platform;

// WPF works in device independent units, Win32 in pixels. This app is system DPI aware.
internal static class ScreenInfo
{
    private const double BaseDpi = 96;

    public static double Scale => NativeMethods.GetDpiForSystem() / BaseDpi;

    public static ScreenPoint Cursor()
    {
        NativeMethods.GetCursorPos(out var point);
        return new ScreenPoint(point.X / Scale, point.Y / Scale);
    }

    public static ScreenArea WorkAreaAt(ScreenPoint point)
    {
        var scale = Scale;
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.Point { X = (int)(point.X * scale), Y = (int)(point.Y * scale) },
            NativeMethods.MonitorDefaultToNearest);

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
}
