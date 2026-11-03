using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Views;

public partial class UsageRateCard : UserControl
{
    private const double LineWidth = 1.75;
    private const double AreaOpacity = 0.18;

    private RateChart? _chart;

    public UsageRateCard() => InitializeComponent();

    public void Show(RateChart? chart, ChartText text, UsageFormatter format)
    {
        _chart = chart;
        Title.Text = text.RateTitle;
        Span.Text = chart is null ? null : text.SpanLast(format.Duration(chart.Span));
        Hint.Text = text.NotEnoughData;
        Hint.Visibility = chart is null ? Visibility.Visible : Visibility.Collapsed;
        Plot.Visibility = chart is null ? Visibility.Collapsed : Visibility.Visible;
        Draw();
    }

    private void OnPlotSized(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        Plot.Children.Clear();
        var width = Plot.ActualWidth;
        var height = Plot.Height;
        if (_chart is not { } chart || width <= 0)
        {
            return;
        }

        var middle = height / 2;
        var start = chart.Points[0].At;
        var points = new PointCollection(chart.Points.Select(point => new Point(
            (point.At - start) / chart.Span * width,
            middle - point.Deviation / chart.Axis * middle)));

        var area = new PointCollection(points) { new(points[^1].X, middle), new(points[0].X, middle) };
        var fill = new Polygon { Points = area, Opacity = AreaOpacity };
        fill.SetResourceReference(Shape.FillProperty, "Accent");

        var zero = new Line { X1 = 0, X2 = width, Y1 = middle, Y2 = middle, StrokeThickness = 1, StrokeDashArray = [3, 3] };
        zero.SetResourceReference(Shape.StrokeProperty, "TertiaryText");

        var line = new Polyline { Points = points, StrokeThickness = LineWidth, StrokeLineJoin = PenLineJoin.Round };
        line.SetResourceReference(Shape.StrokeProperty, "Accent");

        Plot.Children.Add(fill);
        Plot.Children.Add(zero);
        Plot.Children.Add(line);
        AddLabel(UsageRateChart.UpperLabel(chart.Axis), top: 0);
        AddLabel(UsageRateChart.LowerLabel(chart.Axis), top: null);
    }

    private void AddLabel(string text, double? top)
    {
        var label = new TextBlock { Text = text, Style = (Style)FindResource("SmallText"), FontSize = 10 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TertiaryText");
        Canvas.SetLeft(label, 2);
        if (top is { } value)
        {
            Canvas.SetTop(label, value);
        }
        else
        {
            Canvas.SetBottom(label, 0);
        }

        Plot.Children.Add(label);
    }
}
