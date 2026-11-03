using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public class DailyUsageChartTests
{
    // A Tuesday.
    private static readonly DateOnly Today = new(2026, 11, 3);

    private static DailyUsageEntry Day(int daysAgo, double peak, double completed = 0) =>
        new(Today.AddDays(-daysAgo), peak, 1, completed, null, peak);

    [Theory]
    [InlineData(0, UsageBand.Idle)]
    [InlineData(0.1, UsageBand.Low)]
    [InlineData(49.9, UsageBand.Low)]
    [InlineData(50, UsageBand.Moderate)]
    [InlineData(99.9, UsageBand.Moderate)]
    [InlineData(100, UsageBand.High)]
    [InlineData(149.9, UsageBand.High)]
    [InlineData(150, UsageBand.Critical)]
    [InlineData(400, UsageBand.Critical)]
    public void Day_bands_use_their_own_limits(double usage, UsageBand band) =>
        Assert.Equal(band, DailyUsageChart.BandOf(usage));

    [Theory]
    [InlineData(0, 100)]
    [InlineData(99, 100)]
    [InlineData(100, 100)]
    [InlineData(100.1, 150)]
    [InlineData(150, 150)]
    [InlineData(151, 200)]
    [InlineData(260, 300)]
    public void Trend_scale_is_at_least_100_in_steps_of_50(double max, double scale) =>
        Assert.Equal(scale, DailyUsageChart.Scale(max));

    [Theory]
    [InlineData(7, 30)]
    [InlineData(30, 90)]
    [InlineData(90, 7)]
    public void Range_cycles_through_7_30_90(int range, int next) =>
        Assert.Equal(next, DailyUsageChart.NextRange(range));

    [Theory]
    [InlineData(7, 7)]
    [InlineData(30, 30)]
    [InlineData(90, 90)]
    [InlineData(14, 7)]
    [InlineData(0, 7)]
    public void Unknown_ranges_fall_back_to_7(int range, int normalized) =>
        Assert.Equal(normalized, DailyUsageChart.NormalizeRange(range));

    [Fact]
    public void Today_value_is_the_total_of_today()
    {
        Assert.Equal(130, DailyUsageChart.TodayUsage([Day(1, 20), Day(0, 30, completed: 100)], Today));
        Assert.Null(DailyUsageChart.TodayUsage([Day(1, 20)], Today));
    }

    [Fact]
    public void Has_data_only_with_an_entry_in_the_range()
    {
        Assert.True(DailyUsageChart.HasData([Day(6, 10)], Today, 7));
        Assert.False(DailyUsageChart.HasData([Day(7, 10)], Today, 7));
        Assert.True(DailyUsageChart.HasData([Day(7, 10)], Today, 30));
    }

    [Fact]
    public void Days_without_usage_are_no_data() =>
        Assert.False(DailyUsageChart.HasData([Day(2, 0), Day(0, 0)], Today, 7));

    [Fact]
    public void Trend_has_one_bar_per_day_with_gaps_as_zero()
    {
        var chart = DailyUsageChart.Trend([Day(5, 40), Day(2, 60, completed: 100), Day(0, 10)], Today, 7);

        Assert.Equal(7, chart.Bars.Count);
        Assert.Equal(Today.AddDays(-6), chart.Bars[0].Date);
        Assert.Equal(Today, chart.Bars[^1].Date);
        Assert.Equal([0, 40, 0, 0, 160, 0, 10], chart.Bars.Select(bar => bar.Usage));
        Assert.Equal(UsageBand.Critical, chart.Bars[4].Band);
        Assert.Equal(UsageBand.Idle, chart.Bars[0].Band);
        Assert.Equal([false, false, false, false, false, false, true], chart.Bars.Select(bar => bar.IsToday));
        Assert.Equal(200, chart.Scale);
    }

    [Fact]
    public void Average_counts_missing_days_as_zero_and_includes_days_before_the_range()
    {
        // Day 8 lies before the 7-day range but inside the window of day 6 and older bars.
        var chart = DailyUsageChart.Trend([Day(20, 0), Day(8, 70), Day(6, 0), Day(0, 14)], Today, 7);

        // Bar for 6 days ago: window 12..6 days ago holds 70 and zeros, divisor 7.
        Assert.Equal(10, chart.Bars[0].Average!.Value, precision: 6);

        // Bar for today: window 6..0 days ago holds only 14.
        Assert.Equal(2, chart.Bars[^1].Average!.Value, precision: 6);
    }

    [Fact]
    public void Average_ignores_days_before_the_first_entry()
    {
        var chart = DailyUsageChart.Trend([Day(3, 30), Day(1, 60)], Today, 7);

        Assert.Null(chart.Bars[0].Average);
        Assert.Null(chart.Bars[2].Average);
        Assert.Equal(30, chart.Bars[3].Average!.Value, precision: 6);
        Assert.Equal(15, chart.Bars[4].Average!.Value, precision: 6);
        Assert.Equal(30, chart.Bars[5].Average!.Value, precision: 6);
        Assert.Equal(22.5, chart.Bars[6].Average!.Value, precision: 6);
    }

    [Fact]
    public void Levels_are_0_for_inactive_days()
    {
        var levels = DailyUsageChart.Levels([0, 0]);

        Assert.Equal([0, 0], levels);
    }

    [Fact]
    public void Single_active_day_gets_level_4() =>
        Assert.Equal([0, 4], DailyUsageChart.Levels([0, 12]));

    [Fact]
    public void Two_active_days_split_into_levels_2_and_4() =>
        Assert.Equal([4, 2], DailyUsageChart.Levels([80, 10]));

    [Fact]
    public void Three_active_days_give_levels_2_3_4() =>
        Assert.Equal([2, 3, 4], DailyUsageChart.Levels([10, 20, 30]));

    [Fact]
    public void Ties_share_the_highest_rank_of_their_group() =>
        Assert.Equal([1, 4, 4, 4], DailyUsageChart.Levels([5, 9, 9, 9]));

    [Fact]
    public void Eight_active_days_fill_all_quartiles() =>
        Assert.Equal([1, 1, 2, 2, 3, 3, 4, 4], DailyUsageChart.Levels([1, 2, 3, 4, 5, 6, 7, 8]));

    [Fact]
    public void Grid_for_7_days_starting_on_a_wednesday_needs_two_columns()
    {
        // Range runs from Wednesday 2026-10-28 to Tuesday 2026-11-03.
        var chart = DailyUsageChart.Grid([Day(0, 20)], Today, 7);

        Assert.Equal(2, chart.Columns);
        Assert.Equal(7, chart.Cells.Count);
        Assert.Equal((0, 2), (chart.Cells[0].Column, chart.Cells[0].Row));
        Assert.Equal((1, 1), (chart.Cells[^1].Column, chart.Cells[^1].Row));
        Assert.Equal(4, chart.Cells[^1].Level);
        Assert.All(chart.Cells.SkipLast(1), cell => Assert.Equal(0, cell.Level));
    }

    [Fact]
    public void Grid_for_7_days_starting_on_a_monday_needs_one_column()
    {
        var sunday = new DateOnly(2026, 11, 8);

        var chart = DailyUsageChart.Grid([], sunday, 7);

        Assert.Equal(1, chart.Columns);
        Assert.Equal(Enumerable.Range(0, 7), chart.Cells.Select(cell => cell.Row));
    }

    [Fact]
    public void Grid_honours_another_week_start()
    {
        var chart = DailyUsageChart.Grid([], Today, 7, DayOfWeek.Sunday);

        // Wednesday sits in row 3 when weeks start on Sunday.
        Assert.Equal(3, chart.Cells[0].Row);
        Assert.Equal(2, chart.Cells[^1].Row);
    }

    [Theory]
    [InlineData(30, 5)]
    [InlineData(90, 14)]
    public void Grid_columns_cover_every_week_touching_the_range(int range, int columns)
    {
        var chart = DailyUsageChart.Grid([], Today, range);

        Assert.Equal(columns, chart.Columns);
        Assert.Equal(range, chart.Cells.Count);
        Assert.Equal(Today, chart.Cells[^1].Date);
    }

    [Fact]
    public void Grid_levels_only_count_days_inside_the_range()
    {
        // The 200 lies outside the 7-day range and must not push the others down.
        var chart = DailyUsageChart.Grid([Day(10, 200), Day(1, 10), Day(0, 20)], Today, 7);

        Assert.Equal(2, chart.Cells[^2].Level);
        Assert.Equal(4, chart.Cells[^1].Level);
    }
}
