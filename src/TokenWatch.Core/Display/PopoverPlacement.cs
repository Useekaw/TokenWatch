namespace TokenWatch.Core.Display;

public readonly record struct ScreenPoint(double X, double Y);

public readonly record struct ScreenArea(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;
}

public static class PopoverPlacement
{
    public const double Margin = 8;

    public static double MaxHeight(ScreenArea workArea) => workArea.Height - 2 * Margin;

    public static ScreenPoint CornerAnchor(ScreenArea workArea) =>
        new(workArea.Right - Margin, workArea.Bottom - Margin);

    // An anchor in the lower half keeps the bottom edge fixed, so the popover grows upward.
    public static bool OpensUpward(ScreenPoint anchor, ScreenArea workArea) =>
        anchor.Y >= workArea.Top + workArea.Height / 2;

    public static ScreenPoint Anchored(ScreenPoint anchor, double width, double height, ScreenArea workArea)
    {
        var top = OpensUpward(anchor, workArea) ? workArea.Bottom - Margin - height : workArea.Top + Margin;

        return new ScreenPoint(
            ClampLeft(anchor.X - width / 2, width, workArea),
            ClampTop(top, height, workArea));
    }

    public static ScreenPoint Pinned(double left, double bottom, double width, double height, ScreenArea workArea) =>
        new(ClampLeft(left, width, workArea), ClampTop(bottom - height, height, workArea));

    // Math.Max last: content larger than the area keeps its start edge visible.
    private static double ClampLeft(double left, double width, ScreenArea area) =>
        Math.Max(area.Left + Margin, Math.Min(left, area.Right - Margin - width));

    private static double ClampTop(double top, double height, ScreenArea area) =>
        Math.Max(area.Top + Margin, Math.Min(top, area.Bottom - Margin - height));
}
