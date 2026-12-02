namespace TokenWatch.Core.Display;

// Win32 pixels, edges as GetWindowRect returns them.
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;
}

public static class ReadoutPlacement
{
    // At 100 %, scaled with the taskbar.
    private const double NotifyGap = 6;
    private const double IconGap = 8;
    private const double BarMargin = 8;
    private const double FloatingMargin = 8;

    // The readout is a child of the taskbar, so the result is relative to the bar.
    // On Windows 11 TrayNotifyWnd spans the whole notification area, the readout ends left of it.
    // Null means: no room, or the bar is not laid out yet, e.g. right after an Explorer restart.
    public static PixelRect? Docked(PixelRect bar, PixelRect notify, int width, double scale)
    {
        if (width <= 0 || notify.Width <= 0 || bar.Width <= 0 || bar.Height >= bar.Width)
        {
            return null;
        }

        var right = notify.Left - bar.Left - (int)Math.Round(NotifyGap * scale);
        var left = Math.Max((int)Math.Round(BarMargin * scale), right - width);
        return left < right ? new PixelRect(left, 0, right, bar.Height) : null;
    }

    // Left of the centred app icons, after the widgets button if there is one. Screen pixels in, relative to the bar out.
    // Null means no room: a left-aligned taskbar starts with its icons, then the readout goes back to the right.
    public static PixelRect? DockedLeft(PixelRect bar, PixelRect? widgets, PixelRect start, int width, double scale)
    {
        if (width <= 0 || bar.Width <= 0 || bar.Height >= bar.Width || start.Width <= 0
            || start.Left < bar.Left || start.Right > bar.Right)
        {
            return null;
        }

        var after = widgets is { Width: > 0 } button && button.Right <= start.Left && button.Left >= bar.Left
            ? button.Right - bar.Left + (int)Math.Round(IconGap * scale)
            : (int)Math.Round(BarMargin * scale);
        var before = start.Left - bar.Left - (int)Math.Round(IconGap * scale);
        return before - after >= width ? new PixelRect(after, 0, after + width, bar.Height) : null;
    }

    // Device independent units like the popover. Without a saved position it starts in the bottom right corner.
    public static ScreenPoint Floating(double? left, double? top, double width, double height, ScreenArea work)
    {
        var x = left ?? work.Right - FloatingMargin - width;
        var y = top ?? work.Bottom - FloatingMargin - height;

        // Math.Max last: content larger than the area keeps its start edge visible.
        return new ScreenPoint(
            Math.Max(work.Left, Math.Min(x, work.Right - width)),
            Math.Max(work.Top, Math.Min(y, work.Bottom - height)));
    }
}
