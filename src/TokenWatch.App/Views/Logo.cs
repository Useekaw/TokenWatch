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
// the icons folder, otherwise its two letters in a field. Icon files draw in one colour like text or in their own colours,
// as the setting says. Own icons sit on a 24 grid and draw in one colour like text.
public static class Logo
{
    private const double Grid = 24;
    private const int MaxImageBytes = 1024 * 1024;
    private const int ImagePixels = 64;

    // The letter field at its own scale, the viewbox sizes it to the caller's height.
    private const double GlyphHeight = 20;
    private const double GlyphFont = 13;

    private static readonly Dictionary<ToolId, object> Custom = [];

    // Callers draw anew after a change, so it takes effect without a restart.
    public static IconColors Colors { get; set; }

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

    public static FrameworkElement Of(ToolId tool, double size, Brush? fill = null) => (Custom.GetValueOrDefault(tool), Colors) switch
    {
        (SvgMark mark, IconColors.Original) => Coloured(mark, size, fill),
        (SvgMark mark, _) => Outline(mark.Geometry, mark.Width, mark.Height, size, fill),
        (ImageSource image, IconColors.Original) => Picture(image, size),
        (ImageSource image, _) => Silhouette(image, size, fill),
        _ => Glyph(tool, size, fill),
    };

    // Without a fill the icon takes the inherited text colour, so it follows hover and selection like a label.
    public static FrameworkElement Icon(string key, double size, Brush? fill = null) =>
        Outline((Geometry)Application.Current.FindResource(key), Grid, Grid, size, fill);

    private static Viewbox Outline(Geometry geometry, double width, double height, double size, Brush? fill) =>
        Box([Shape(geometry, fill)], width, height, size);

    // In file order, so later paths cover earlier ones as in SVG. A path without its own colour takes the fill or text colour.
    private static Viewbox Coloured(SvgMark mark, double size, Brush? fill) =>
        Box(mark.Parts.Select(part => Shape(part.Geometry, part.Fill ?? fill)), mark.Width, mark.Height, size);

    private static System.Windows.Shapes.Path Shape(Geometry geometry, Brush? fill)
    {
        var path = new System.Windows.Shapes.Path { Data = geometry };
        if (fill is null)
        {
            path.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
        }
        else
        {
            path.Fill = fill;
        }

        return path;
    }

    // The canvas keeps the view box, so every mark scales the same and keeps its own margins.
    private static Viewbox Box(IEnumerable<System.Windows.Shapes.Path> paths, double width, double height, double size)
    {
        var canvas = new Canvas { Width = width, Height = height };
        foreach (var path in paths)
        {
            canvas.Children.Add(path);
        }

        return new Viewbox { Width = size, Height = size, Child = canvas, SnapsToDevicePixels = true };
    }

    private static Image Picture(ImageSource image, double size)
    {
        var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        return picture;
    }

    // The picture as a mask: its opaque pixels in the fill or text colour.
    private static Rectangle Silhouette(ImageSource image, double size, Brush? fill)
    {
        var shape = new Rectangle { Width = size, Height = size, OpacityMask = new ImageBrush(image) { Stretch = Stretch.Uniform } };
        if (fill is null)
        {
            shape.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
        }
        else
        {
            shape.Fill = fill;
        }

        return shape;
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

            var shift = new TranslateTransform(-icon.Left, -icon.Top);
            shift.Freeze();
            var group = new GeometryGroup { FillRule = FillRule.Nonzero, Transform = shift };
            var parts = new List<SvgPart>();
            foreach (var (data, colour) in icon.Paths.Zip(icon.Fills))
            {
                var geometry = Geometry.Parse(data);
                group.Children.Add(geometry);

                var part = geometry.CloneCurrentValue();
                part.Transform = shift;
                part.Freeze();
                parts.Add(new SvgPart(part, Paint(colour)));
            }

            group.Freeze();
            return new SvgMark(group, parts, icon.Width, icon.Height);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            log.LogWarning("Icon {File} not loaded: {Error}", IoPath.GetFileName(file), exception.GetType().Name);
            return null;
        }
    }

    private static SolidColorBrush? Paint(string? colour)
    {
        try
        {
            if (colour is not null && ColorConverter.ConvertFromString(colour) is Color value)
            {
                var brush = new SolidColorBrush(value);
                brush.Freeze();
                return brush;
            }
        }
        catch (FormatException)
        {
            // An unknown colour name takes the text colour.
        }

        return null;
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

    private sealed record SvgMark(Geometry Geometry, IReadOnlyList<SvgPart> Parts, double Width, double Height);

    private sealed record SvgPart(Geometry Geometry, Brush? Fill);
}
