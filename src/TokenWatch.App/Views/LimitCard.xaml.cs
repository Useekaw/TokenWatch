using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

public partial class LimitCard : UserControl
{
    private const double HeroValue = 30;
    private const double PlainValue = 20;
    private const double HeroBar = 8;
    private const double SmallBar = 6;
    private const double MarkOverhang = 6;

    private double _fill;
    private double? _pace;

    public LimitCard() => InitializeComponent();

    // The hero is the first card of a tab: larger value and bar.
    public void Show(MeterDisplay meter, bool hero = false)
    {
        var band = ResourceKeyFor(PopoverContent.BandOf(meter.UsedPercent));
        Fill.SetResourceReference(Border.BackgroundProperty, band);

        var bar = hero ? HeroBar : SmallBar;
        Track.Height = Fill.Height = bar;
        Track.CornerRadius = Fill.CornerRadius = new CornerRadius(bar / 2);
        Bar.Height = PaceMark.Height = bar + MarkOverhang;
        Value.FontSize = hero ? HeroValue : PlainValue;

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

    // Over pace sits on a tinted chip, under pace stays plain text.
    private void ShowDelta(PaceDelta delta)
    {
        DeltaChip.Visibility = delta.Arrow is null ? Visibility.Collapsed : Visibility.Visible;
        Delta.Text = delta.Arrow is null
            ? null
            : $"{delta.Arrow} {Math.Round(delta.Points, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}";

        var over = delta.Direction == PaceDirection.Over;
        Delta.SetResourceReference(TextBlock.ForegroundProperty, over ? "StatusHighText" : "StatusLowText");
        if (over)
        {
            DeltaChip.SetResourceReference(Border.BackgroundProperty, "StatusHighSoft");
        }
        else
        {
            DeltaChip.Background = null;
        }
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
