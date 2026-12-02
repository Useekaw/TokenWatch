using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TokenWatch.Core.Charts;

namespace TokenWatch.App.Views;

public partial class TokenUsageCard : UserControl
{
    private const double CellGap = 8;

    public TokenUsageCard() => InitializeComponent();

    public event Action<string>? ModelClicked;

    public void Show(TokenTable table, ChartText text)
    {
        Title.Text = text.TokenTitle;
        Hint.Text = text.NoTokens;
        Hint.Visibility = table.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        Table.Visibility = table.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        Table.Children.Clear();
        Table.RowDefinitions.Clear();
        if (table.IsEmpty)
        {
            return;
        }

        AddRow([text.Period, text.Input, text.Output, text.Cache, text.Cost], "TertiaryText");
        foreach (var row in table.Periods)
        {
            AddRow([row.Label, row.Input, row.Output, row.Cache, row.Cost], "PrimaryText");
        }

        AddSeparator();
        foreach (var row in table.Models)
        {
            AddModel(row, text.FilterHint);
        }
    }

    private int AddRow(string[] cells, string brush)
    {
        var index = Table.RowDefinitions.Count;
        Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var column = 0; column < cells.Length; column++)
        {
            var cell = new TextBlock
            {
                Text = cells[column],
                Style = (Style)FindResource("SmallText"),
                Margin = new Thickness(column == 0 ? 4 : CellGap, 2, column == cells.Length - 1 ? 4 : 0, 2),
                HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                IsHitTestVisible = false,
            };
            cell.SetResourceReference(TextBlock.ForegroundProperty, brush);
            Grid.SetRow(cell, index);
            Grid.SetColumn(cell, column);
            Table.Children.Add(cell);
        }

        return index;
    }

    private void AddSeparator()
    {
        var index = Table.RowDefinitions.Count;
        Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var line = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
        line.SetResourceReference(Border.BackgroundProperty, "CardStroke");
        Grid.SetRow(line, index);
        Grid.SetColumnSpan(line, 5);
        Table.Children.Add(line);
    }

    private void AddModel(TokenRow row, string hint)
    {
        var index = Table.RowDefinitions.Count;

        // Behind the cells and spanning all columns, so the whole row reacts to the mouse.
        var target = new Border { Cursor = Cursors.Hand, ToolTip = hint };
        target.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
        target.SetResourceReference(Border.BackgroundProperty, row.Selected ? "Track" : "CardFill");
        target.MouseEnter += (_, _) => target.SetResourceReference(Border.BackgroundProperty, "Hover");
        target.MouseLeave += (_, _) => target.SetResourceReference(Border.BackgroundProperty, row.Selected ? "Track" : "CardFill");
        target.MouseLeftButtonUp += (_, _) => ModelClicked?.Invoke(row.Model!);
        Grid.SetRow(target, index);
        Grid.SetColumnSpan(target, 5);
        Table.Children.Add(target);

        AddRow([row.Label, row.Input, row.Output, row.Cache, row.Cost], row.Selected ? "PrimaryText" : "SecondaryText");
    }
}
