using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

public partial class LimitCard : UserControl
{
    private double _fill;
    private double? _pace;

    public LimitCard() => InitializeComponent();

    public void Show(MeterDisplay meter)
    {
        var band = ResourceKeyFor(PopoverContent.BandOf(meter.UsedPercent));
        Icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, band);
        Fill.SetResourceReference(Border.BackgroundProperty, band);

        Title.Text = meter.Label;
        Value.Text = meter.Value;

        ShowDelta(meter.Delta);
        // Counts like "6.058 / 55.000" share the line with the reset, the value already holds the percent.
        ShowLine(ResetLine, string.Join(" · ", new[] { meter.SecondaryText, meter.ResetLine }.OfType<string>()) is { Length: > 0 } line ? line : null);
        ShowLine(ForecastLine, meter.ForecastLine);

        _fill = PopoverContent.BarFill(meter.UsedPercent);
        _pace = meter.Pace?.ElapsedPercent;
        LayoutBar();
    }

    internal static string ResourceKeyFor(UsageBand band) => band switch
    {
        UsageBand.Low => "StatusLow",
        UsageBand.Moderate => "StatusModerate",
        UsageBand.High => "StatusHigh",
        UsageBand.Critical => "StatusCritical",
        _ => "StatusIdle",
    };

    private static void ShowLine(TextBlock line, string? text)
    {
        line.Text = text;
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowDelta(PaceDelta delta)
    {
        Delta.Visibility = delta.Arrow is null ? Visibility.Collapsed : Visibility.Visible;
        Delta.Text = delta.Arrow is null
            ? null
            : $"{delta.Arrow}{Math.Round(delta.Points, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}";
        Delta.SetResourceReference(
            TextBlock.ForegroundProperty,
            delta.Direction == PaceDirection.Over ? "StatusHigh" : "StatusLow");
    }

    private void OnBarSized(object sender, SizeChangedEventArgs e) => LayoutBar();

    private void LayoutBar()
    {
        var width = Bar.ActualWidth;
        Fill.Width = width * _fill;
        PaceMark.Visibility = _pace is null ? Visibility.Collapsed : Visibility.Visible;
        PaceMark.Margin = new Thickness(Math.Max(0, width * (_pace ?? 0) / 100 - PaceMark.Width / 2), 0, 0, 0);
    }
}
