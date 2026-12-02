using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.App.Views;

// One tool in the overview tab. A click opens the tool's own tab.
public partial class OverviewCard : UserControl
{
    private const double LabelWidth = 70;
    private const double ValueWidth = 84;
    private const double MarkSize = 16;

    public OverviewCard()
    {
        InitializeComponent();
        MouseLeftButtonUp += (_, _) => Clicked?.Invoke();
    }

    public event Action? Clicked;

    public void Show(ProviderCard card)
    {
        Mark.Content = Logo.Of(card.Tool, MarkSize);
        ToolName.Text = card.Name;
        Plan.Text = card.Plan;
        AutomationProperties.SetName(this, card.Name);
        Dot.SetResourceReference(Shape.FillProperty, DotKey(card));

        Windows.Children.Clear();
        foreach (var window in card.Windows)
        {
            Windows.Children.Add(Row(window));
        }

        ShowLine(Hint, card.Hint);
        ShowLine(ResetLine, card.ResetLine);
        ShowLine(Detail, card.Detail);
    }

    // Same colors as the tray icon: yellow for a missing sign-in like its warning, normal in the text color.
    internal static string DotKey(ProviderCard card) => card.NeedsSignIn
        ? "StatusModerate"
        : card.Status switch
        {
            DangerLevel.Alert => "StatusCritical",
            DangerLevel.Caution => "StatusHigh",
            DangerLevel.Idle => "StatusIdle",
            _ => "PrimaryText",
        };

    private static void ShowLine(TextBlock line, string? text)
    {
        line.Text = text;
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private Grid Row(OverviewWindow window)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ValueWidth) });

        var label = new TextBlock { Text = window.Label, Style = (Style)FindResource("SmallText"), VerticalAlignment = VerticalAlignment.Center };

        var bar = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
        fill.SetResourceReference(Border.BackgroundProperty, LimitCard.ResourceKeyFor(PopoverContent.BandOf(window.UsedPercent)));
        var track = new Border { CornerRadius = new CornerRadius(3) };
        track.SetResourceReference(Border.BackgroundProperty, "Track");
        bar.Children.Add(track);
        bar.Children.Add(fill);
        var share = PopoverContent.BarFill(window.UsedPercent);
        bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * share;
        Grid.SetColumn(bar, 1);

        var value = new TextBlock
        {
            Text = window.Value,
            Style = (Style)FindResource("NumberText"),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        value.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryText");
        Grid.SetColumn(value, 2);

        row.Children.Add(label);
        row.Children.Add(bar);
        row.Children.Add(value);
        return row;
    }
}
