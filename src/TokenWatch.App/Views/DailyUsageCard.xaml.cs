using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

public partial class DailyUsageCard : UserControl
{
    private const double BarShare = 0.7;
    private const double OtherDayOpacity = 0.7;
    private const double AverageOpacity = 0.6;
    private const double CellGap = 2;
    private const int Rows = 7;

    private static readonly double[] LevelOpacity = [1, 0.3, 0.5, 0.75, 1];

    private ChartText? _text;
    private UsageFormatter? _format;
    private TrendChart? _trend;
    private GridChart? _grid;

    public DailyUsageCard() => InitializeComponent();

    public event Action? ModeClicked;

    public event Action? RangeClicked;

    public void Show(
        IReadOnlyList<DailyUsageEntry> days,
        DateOnly today,
        DailyChartMode mode,
        int range,
        DayOfWeek weekStart,
        ChartText text,
        UsageFormatter format)
    {
        _text = text;
        _format = format;
        Title.Text = text.DailyTitle;
        ModeText.Text = mode == DailyChartMode.Trend ? text.Trend : text.Grid;
        RangeText.Text = text.RangeDays(range);
        TodayValue.Text = DailyUsageChart.TodayUsage(days, today) is { } usage ? text.TodayValue(format.Percent(usage)) : null;

        var hasData = DailyUsageChart.HasData(days, today, range);
        _trend = hasData && mode == DailyChartMode.Trend ? DailyUsageChart.Trend(days, today, range) : null;
        _grid = hasData && mode == DailyChartMode.Grid ? DailyUsageChart.Grid(days, today, range, weekStart) : null;

        Hint.Text = text.NotEnoughData;
        Hint.Visibility = hasData ? Visibility.Collapsed : Visibility.Visible;
        Plot.Visibility = hasData ? Visibility.Visible : Visibility.Collapsed;
        Draw();
    }

    private void OnModeClicked(object sender, RoutedEventArgs e) => ModeClicked?.Invoke();

    private void OnRangeClicked(object sender, RoutedEventArgs e) => RangeClicked?.Invoke();

    private void OnPlotSized(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        Plot.Children.Clear();
        if (Plot.ActualWidth <= 0)
        {
            return;
        }

        if (_trend is { } trend)
        {
            DrawTrend(trend, Plot.ActualWidth, Plot.Height);
        }
        else if (_grid is { } grid)
        {
            DrawGrid(grid, Plot.ActualWidth, Plot.Height);
        }
    }

    private void DrawTrend(TrendChart trend, double width, double height)
    {
        var slot = width / trend.Bars.Count;
        var barWidth = Math.Max(1, slot * BarShare);
        var average = new Polyline { StrokeThickness = 1, Opacity = AverageOpacity };
        average.SetResourceReference(Shape.StrokeProperty, "PrimaryText");

        for (var index = 0; index < trend.Bars.Count; index++)
        {
            var bar = trend.Bars[index];
            var center = slot * (index + 0.5);
            var barHeight = bar.Usage / trend.Scale * height;

            if (barHeight > 0)
            {
                var rectangle = new Rectangle
                {
                    Width = barWidth,
                    Height = barHeight,
                    RadiusX = Math.Min(1.5, barWidth / 2),
                    RadiusY = Math.Min(1.5, barWidth / 2),
                    Opacity = bar.IsToday ? 1 : OtherDayOpacity,
                    ToolTip = DayTip(bar.Date, bar.Usage),
                };
                rectangle.SetResourceReference(Shape.FillProperty, LimitCard.ResourceKeyFor(bar.Band));
                Canvas.SetLeft(rectangle, center - barWidth / 2);
                Canvas.SetTop(rectangle, height - barHeight);
                Plot.Children.Add(rectangle);
            }

            if (bar.Average is { } value)
            {
                average.Points.Add(new Point(center, height - value / trend.Scale * height));
            }
        }

        Plot.Children.Add(average);
    }

    private void DrawGrid(GridChart grid, double width, double height)
    {
        var cell = Math.Min((width - (grid.Columns - 1) * CellGap) / grid.Columns, (height - (Rows - 1) * CellGap) / Rows);
        var left = (width - (grid.Columns * cell + (grid.Columns - 1) * CellGap)) / 2;

        foreach (var day in grid.Cells)
        {
            var rectangle = new Rectangle
            {
                Width = cell,
                Height = cell,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Opacity = LevelOpacity[day.Level],
                ToolTip = DayTip(day.Date, day.Usage),
            };
            rectangle.SetResourceReference(Shape.FillProperty, day.Level == 0 ? "Track" : "Accent");
            Canvas.SetLeft(rectangle, left + day.Column * (cell + CellGap));
            Canvas.SetTop(rectangle, day.Row * (cell + CellGap));
            Plot.Children.Add(rectangle);
        }
    }

    private string DayTip(DateOnly date, double usage) => $"{_text!.DayLabel(date)}  {_format!.Percent(usage)}";
}
