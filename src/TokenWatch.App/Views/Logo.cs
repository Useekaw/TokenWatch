using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

// Brand marks and own icons on a 24 grid, drawn in one colour like text.
public static class Logo
{
    private const double Grid = 24;

    public static string KeyOf(ToolId tool) => tool switch
    {
        ToolId.Claude => "LogoClaude",
        ToolId.Codex => "LogoCodex",
        _ => "LogoCopilot",
    };

    public static FrameworkElement Of(ToolId tool, double size, Brush? fill = null) => Icon(KeyOf(tool), size, fill);

    // Without a fill the icon takes the inherited text colour, so it follows hover and selection like a label.
    public static FrameworkElement Icon(string key, double size, Brush? fill = null)
    {
        var path = new Path { Data = (Geometry)Application.Current.FindResource(key) };
        if (fill is null)
        {
            path.SetBinding(Shape.FillProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
        }
        else
        {
            path.Fill = fill;
        }

        // The canvas keeps the 24 grid, so every mark scales the same and keeps its own margins.
        var canvas = new Canvas { Width = Grid, Height = Grid };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, SnapsToDevicePixels = true };
    }
}
