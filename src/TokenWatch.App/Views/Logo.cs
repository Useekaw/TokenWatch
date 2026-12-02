using System.IO;
using IoPath = System.IO.Path;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.App.Views;

// Tool marks and own icons. TokenWatch ships no brand marks: a tool shows the icon file the user put into
// the icons folder, otherwise its two letters in a field. Own icons sit on a 24 grid and draw in one colour like text.
public static class Logo
{
    private const double Grid = 24;
    private const int MaxImageBytes = 1024 * 1024;
    private const int ImagePixels = 64;

    // The letter field at its own scale, the viewbox sizes it to the caller's height.
    private const double GlyphHeight = 20;
    private const double GlyphFont = 13;

    private static readonly Dictionary<ToolId, object> Custom = [];

    // Read once at start, a changed file takes a restart.
    public static void Load(StoragePaths paths, ILogger log)
    {
        Custom.Clear();
        foreach (var tool in Enum.GetValues<ToolId>())
        {
            if (LoadSvg(paths.Icon(tool, "svg"), log) is { } mark)
            {
                Custom[tool] = mark;
            }
            else if (LoadPng(paths.Icon(tool, "png"), log) is { } image)
            {
                Custom[tool] = image;
            }
        }

        log.LogInformation("Own icons: {Tools}", Custom.Count == 0 ? "none" : string.Join(", ", Custom.Keys));
    }

    public static FrameworkElement Of(ToolId tool, double size, Brush? fill = null) => Custom.GetValueOrDefault(tool) switch
    {
        SvgMark mark => Outline(mark.Geometry, mark.Width, mark.Height, size, fill),
        ImageSource image => Picture(image, size),
        _ => Glyph(tool, size, fill),
    };

    // Without a fill the icon takes the inherited text colour, so it follows hover and selection like a label.
    public static FrameworkElement Icon(string key, double size, Brush? fill = null) =>
        Outline((Geometry)Application.Current.FindResource(key), Grid, Grid, size, fill);

    private static Viewbox Outline(Geometry geometry, double width, double height, double size, Brush? fill)
    {
        var path = new System.Windows.Shapes.Path { Data = geometry };
        if (fill is null)
        {
            path.SetBinding(Shape.FillProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
        }
        else
        {
            path.Fill = fill;
        }

        // The canvas keeps the view box, so every mark scales the same and keeps its own margins.
        var canvas = new Canvas { Width = width, Height = height };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, SnapsToDevicePixels = true };
    }

    private static Image Picture(ImageSource image, double size)
    {
        var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        return picture;
    }

    // As high as an icon, as wide as the letters need.
    private static Viewbox Glyph(ToolId tool, double size, Brush? fill)
    {
        var letters = new TextBlock
        {
            Text = ToolGlyph.Letters(tool),
            FontFamily = (FontFamily)Application.Current.FindResource("AppFont"),
            FontSize = GlyphFont,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var field = new Border
        {
            Height = GlyphHeight,
            MinWidth = GlyphHeight,
            Padding = new Thickness(3, 0, 3, 1),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(5),
            Child = letters,
        };

        if (fill is null)
        {
            field.SetBinding(Border.BorderBrushProperty, new Binding(nameof(TextBlock.Foreground)) { Source = letters });
        }
        else
        {
            letters.Foreground = fill;
            field.BorderBrush = fill;
        }

        return new Viewbox { Height = size, Stretch = Stretch.Uniform, Child = field, SnapsToDevicePixels = true };
    }

    private static SvgMark? LoadSvg(string file, ILogger log)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            if (new FileInfo(file).Length > SvgIcon.MaxCharacters * 4L || SvgIcon.Parse(File.ReadAllText(file)) is not { } icon)
            {
                log.LogWarning("Icon {File} is not usable: it needs a view box and filled paths", IoPath.GetFileName(file));
                return null;
            }

            var group = new GeometryGroup { FillRule = FillRule.Nonzero, Transform = new TranslateTransform(-icon.Left, -icon.Top) };
            foreach (var data in icon.Paths)
            {
                group.Children.Add(Geometry.Parse(data));
            }

            group.Freeze();
            return new SvgMark(group, icon.Width, icon.Height);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            log.LogWarning("Icon {File} not loaded: {Error}", IoPath.GetFileName(file), exception.GetType().Name);
            return null;
        }
    }

    private static BitmapImage? LoadPng(string file, ILogger log)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            if (new FileInfo(file).Length > MaxImageBytes)
            {
                log.LogWarning("Icon {File} is larger than 1 MB", IoPath.GetFileName(file));
                return null;
            }

            // Read at once, so the file is not kept open and can be replaced while the app runs.
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(file);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelHeight = ImagePixels;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            log.LogWarning("Icon {File} not loaded: {Error}", IoPath.GetFileName(file), exception.GetType().Name);
            return null;
        }
    }

    private sealed record SvgMark(Geometry Geometry, double Width, double Height);
}
