using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TokenWatch.App.Platform;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using DrawingIcon = System.Drawing.Icon;

namespace TokenWatch.App.Tray;

// Own drawing on a 16 unit grid, scaled with the screen.
internal static class TrayIconRenderer
{
    private const double Grid = 16;
    private const double FullFont = 11.5;
    private const double WideFont = 8.5;
    private const double CornerSize = 5;

    private static readonly Typeface Face = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal,
        FontWeights.Bold,
        FontStretches.SemiCondensed);

    private static readonly Brush Idle = Frozen(0x8E, 0x8E, 0x93);
    private static readonly Brush Caution = Frozen(0xFF, 0x95, 0x00);
    private static readonly Brush Alert = Frozen(0xFF, 0x3B, 0x30);
    private static readonly Brush Over = Caution;
    private static readonly Brush Under = Frozen(0x34, 0xC7, 0x59);
    private static readonly Brush Warning = Frozen(0xFF, 0xCC, 0x00);
    private static readonly Brush WarningMark = Frozen(0x1A, 0x1A, 0x1C);
    private static readonly Brush OnDarkBar = Frozen(0xF2, 0xF2, 0xF7);
    private static readonly Brush OnLightBar = Frozen(0x1A, 0x1A, 0x1C);

    public static DrawingIcon Render(TrayIconModel model, bool taskbarIsLight)
    {
        var scale = ScreenInfo.Scale;
        var pixels = (int)Math.Round(Grid * scale);
        var visual = new DrawingVisual();

        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(pixels / Grid, pixels / Grid));
            if (model.ShowsWarning)
            {
                DrawWarning(context, scale);
            }
            else
            {
                DrawValue(context, model, taskbarIsLight, scale);
                DrawCorner(context, model.Pace);
            }
        }

        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return ToIcon(bitmap, pixels);
    }

    private static readonly Uri AppIconSource = new("pack://application:,,,/Assets/tokenwatch.ico");

    // The program icon at the size of the tray, with the warning triangle in the lower right corner if needed.
    public static DrawingIcon RenderApp(bool showsWarning)
    {
        var scale = ScreenInfo.Scale;
        var pixels = (int)Math.Round(Grid * scale);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        using (var context = visual.RenderOpen())
        {
            context.DrawImage(AppFrame(pixels), new Rect(0, 0, pixels, pixels));
            if (showsWarning)
            {
                context.PushTransform(new TranslateTransform(pixels * 0.4, pixels * 0.4));
                context.PushTransform(new ScaleTransform(pixels * 0.6 / Grid, pixels * 0.6 / Grid));
                DrawWarning(context, scale);
            }
        }

        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return ToIcon(bitmap, pixels);
    }

    // The smallest frame of the ICO that is not smaller than the tray icon.
    private static BitmapFrame AppFrame(int pixels)
    {
        var decoder = new IconBitmapDecoder(AppIconSource, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return decoder.Frames
            .OrderBy(frame => frame.PixelWidth < pixels ? int.MaxValue : frame.PixelWidth)
            .First();
    }

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static void DrawValue(DrawingContext context, TrayIconModel model, bool taskbarIsLight, double scale)
    {
        var brush = model.Danger switch
        {
            DangerLevel.Alert => Alert,
            DangerLevel.Caution => Caution,
            DangerLevel.Idle => Idle,
            _ => taskbarIsLight ? OnLightBar : OnDarkBar,
        };

        var text = new FormattedText(
            model.Text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Face,
            model.Text.Length > 2 ? WideFont : FullFont,
            brush,
            scale);

        context.DrawText(text, new Point((Grid - text.Width) / 2, (Grid - text.Height) / 2));
    }

    private static void DrawCorner(DrawingContext context, PaceDirection pace)
    {
        if (pace == PaceDirection.None)
        {
            return;
        }

        var corner = new StreamGeometry();
        using (var path = corner.Open())
        {
            path.BeginFigure(new Point(Grid - CornerSize, 0), isFilled: true, isClosed: true);
            path.LineTo(new Point(Grid, 0), isStroked: false, isSmoothJoin: false);
            path.LineTo(new Point(Grid, CornerSize), isStroked: false, isSmoothJoin: false);
        }

        corner.Freeze();
        context.DrawGeometry(pace == PaceDirection.Over ? Over : Under, null, corner);
    }

    private static void DrawWarning(DrawingContext context, double scale)
    {
        var triangle = new StreamGeometry();
        using (var path = triangle.Open())
        {
            path.BeginFigure(new Point(8, 1), isFilled: true, isClosed: true);
            path.LineTo(new Point(15.5, 15), isStroked: false, isSmoothJoin: false);
            path.LineTo(new Point(0.5, 15), isStroked: false, isSmoothJoin: false);
        }

        triangle.Freeze();
        context.DrawGeometry(Warning, null, triangle);

        var mark = new FormattedText(
            "!", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, WarningMark, scale);
        context.DrawText(mark, new Point((Grid - mark.Width) / 2, 3.5));
    }

    // An ICO with one PNG entry, which keeps the alpha channel of the text edges.
    private static DrawingIcon ToIcon(BitmapSource bitmap, int pixels)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var png = new MemoryStream();
        encoder.Save(png);

        using var ico = new MemoryStream();
        using (var writer = new BinaryWriter(ico, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            const int headerBytes = 22;
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write((byte)(pixels >= 256 ? 0 : pixels));
            writer.Write((byte)(pixels >= 256 ? 0 : pixels));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write((int)png.Length);
            writer.Write(headerBytes);
            writer.Write(png.ToArray());
        }

        ico.Position = 0;
        return new DrawingIcon(ico);
    }
}
