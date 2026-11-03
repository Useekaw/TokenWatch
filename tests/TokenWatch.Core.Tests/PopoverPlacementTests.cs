using TokenWatch.Core.Display;

namespace TokenWatch.Core.Tests;

public class PopoverPlacementTests
{
    private static readonly ScreenArea Work = new(0, 0, 1920, 1032);

    [Fact]
    public void Max_height_leaves_the_margin_on_both_sides() =>
        Assert.Equal(1016, PopoverPlacement.MaxHeight(Work));

    [Fact]
    public void Centers_horizontally_on_the_anchor() =>
        Assert.Equal(850, PopoverPlacement.Anchored(new ScreenPoint(1000, 900), 300, 400, Work).X);

    [Fact]
    public void Stays_inside_the_left_margin() =>
        Assert.Equal(8, PopoverPlacement.Anchored(new ScreenPoint(20, 900), 300, 400, Work).X);

    [Fact]
    public void Stays_inside_the_right_margin() =>
        Assert.Equal(1612, PopoverPlacement.Anchored(new ScreenPoint(1915, 900), 300, 400, Work).X);

    [Fact]
    public void Anchor_in_the_lower_half_sits_at_the_bottom_edge() =>
        Assert.Equal(624, PopoverPlacement.Anchored(new ScreenPoint(1000, 900), 300, 400, Work).Y);

    [Fact]
    public void Anchor_in_the_upper_half_sits_at_the_top_edge() =>
        Assert.Equal(8, PopoverPlacement.Anchored(new ScreenPoint(1000, 100), 300, 400, Work).Y);

    [Fact]
    public void Anchor_exactly_in_the_middle_counts_as_lower_half() =>
        Assert.Equal(624, PopoverPlacement.Anchored(new ScreenPoint(1000, 516), 300, 400, Work).Y);

    [Fact]
    public void The_half_is_relative_to_the_work_area()
    {
        var second = new ScreenArea(1920, -500, 1000, 1000);

        var position = PopoverPlacement.Anchored(new ScreenPoint(2400, 100), 300, 400, second);

        Assert.Equal(new ScreenPoint(2250, 92), position);
    }

    [Fact]
    public void Anchor_in_the_lower_half_opens_upward() =>
        Assert.True(PopoverPlacement.OpensUpward(new ScreenPoint(1000, 900), Work));

    [Fact]
    public void Anchor_in_the_upper_half_opens_downward() =>
        Assert.False(PopoverPlacement.OpensUpward(new ScreenPoint(1000, 100), Work));

    [Fact]
    public void Anchor_exactly_in_the_middle_opens_upward() =>
        Assert.True(PopoverPlacement.OpensUpward(new ScreenPoint(1000, 516), Work));

    [Fact]
    public void Anchor_just_above_the_middle_opens_downward() =>
        Assert.False(PopoverPlacement.OpensUpward(new ScreenPoint(1000, 515.9), Work));

    [Fact]
    public void Direction_is_relative_to_the_work_area() =>
        Assert.False(PopoverPlacement.OpensUpward(new ScreenPoint(2400, -100), new ScreenArea(1920, -500, 1000, 1000)));

    [Fact]
    public void Too_tall_content_starts_at_the_top_margin() =>
        Assert.Equal(8, PopoverPlacement.Anchored(new ScreenPoint(1000, 900), 300, 2000, Work).Y);

    [Fact]
    public void Too_wide_content_starts_at_the_left_margin()
    {
        var narrow = new ScreenArea(0, 0, 200, 1000);

        Assert.Equal(8, PopoverPlacement.Anchored(new ScreenPoint(100, 100), 300, 400, narrow).X);
    }

    [Fact]
    public void Corner_anchor_is_the_bottom_right_margin() =>
        Assert.Equal(new ScreenPoint(1912, 1024), PopoverPlacement.CornerAnchor(Work));

    [Fact]
    public void Pinned_keeps_left_and_bottom_edge() =>
        Assert.Equal(new ScreenPoint(300, 200), PopoverPlacement.Pinned(300, 600, 300, 400, Work));

    [Fact]
    public void Pinned_outside_the_work_area_is_pulled_back() =>
        Assert.Equal(new ScreenPoint(1612, 624), PopoverPlacement.Pinned(5000, 5000, 300, 400, Work));
}
