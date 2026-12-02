using TokenWatch.Core.Display;

namespace TokenWatch.Core.Tests;

public class ReadoutPlacementTests
{
    // Measured on the test machine at 100 % and 150 %, taskbar at the bottom of 2548 × 1337.
    private static readonly PixelRect Bar100 = new(0, 1289, 2548, 1337);
    private static readonly PixelRect Notify100 = new(2327, 1289, 2548, 1337);
    private static readonly PixelRect Bar150 = new(0, 1265, 2548, 1337);
    private static readonly PixelRect Notify150 = new(2216, 1265, 2548, 1337);

    [Fact]
    public void Sits_left_of_the_notification_area_at_100_percent()
    {
        var place = ReadoutPlacement.Docked(Bar100, Notify100, 160, 1.0);

        Assert.Equal(new PixelRect(2161, 0, 2321, 48), place);
    }

    [Fact]
    public void Sits_left_of_the_notification_area_at_150_percent()
    {
        // 6 px gap become 9 px, the width is already in pixels.
        var place = ReadoutPlacement.Docked(Bar150, Notify150, 240, 1.5);

        Assert.Equal(new PixelRect(1967, 0, 2207, 72), place);
    }

    [Fact]
    public void Coordinates_are_relative_to_the_bar()
    {
        // A bar that does not start at the screen edge, e.g. on a second monitor to the left.
        var bar = new PixelRect(-1920, 1032, 0, 1080);
        var notify = new PixelRect(-200, 1032, 0, 1080);

        var place = ReadoutPlacement.Docked(bar, notify, 100, 1.0);

        Assert.Equal(new PixelRect(1614, 0, 1714, 48), place);
    }

    [Fact]
    public void Too_wide_content_is_cut_at_the_left_margin()
    {
        var notify = new PixelRect(300, 1289, 2548, 1337);

        var place = ReadoutPlacement.Docked(Bar100, notify, 500, 1.0);

        Assert.Equal(new PixelRect(8, 0, 294, 48), place);
    }

    [Fact]
    public void Left_margin_scales_with_the_screen()
    {
        var notify = new PixelRect(300, 1265, 2548, 1337);

        var place = ReadoutPlacement.Docked(Bar150, notify, 500, 1.5);

        Assert.Equal(12, place!.Value.Left);
    }

    [Fact]
    public void Empty_notification_area_gives_no_place()
    {
        // Right after an Explorer restart the area exists but has no size yet.
        var notify = new PixelRect(0, 1289, 0, 1289);

        Assert.Null(ReadoutPlacement.Docked(Bar100, notify, 160, 1.0));
    }

    [Fact]
    public void No_room_at_all_gives_no_place()
    {
        var notify = new PixelRect(10, 1289, 2548, 1337);

        Assert.Null(ReadoutPlacement.Docked(Bar100, notify, 160, 1.0));
    }

    [Fact]
    public void Vertical_taskbar_gives_no_place()
    {
        var bar = new PixelRect(0, 0, 48, 1337);
        var notify = new PixelRect(0, 1100, 48, 1337);

        Assert.Null(ReadoutPlacement.Docked(bar, notify, 160, 1.0));
    }

    [Fact]
    public void Empty_content_gives_no_place() =>
        Assert.Null(ReadoutPlacement.Docked(Bar100, Notify100, 0, 1.0));

    private static readonly ScreenArea Work = new(0, 0, 1700, 860);

    [Fact]
    public void Floating_keeps_a_position_inside_the_work_area() =>
        Assert.Equal(new ScreenPoint(400, 300), ReadoutPlacement.Floating(400, 300, 160, 32, Work));

    [Fact]
    public void Floating_is_pulled_back_from_the_right_and_bottom_edge() =>
        Assert.Equal(new ScreenPoint(1540, 828), ReadoutPlacement.Floating(1690, 850, 160, 32, Work));

    [Fact]
    public void Floating_is_pulled_back_from_the_left_and_top_edge() =>
        Assert.Equal(new ScreenPoint(0, 0), ReadoutPlacement.Floating(-50, -20, 160, 32, Work));

    [Fact]
    public void Floating_without_position_starts_bottom_right() =>
        Assert.Equal(new ScreenPoint(1532, 820), ReadoutPlacement.Floating(null, null, 160, 32, Work));

    [Fact]
    public void Floating_wider_than_the_area_keeps_its_left_edge_visible() =>
        Assert.Equal(new ScreenPoint(0, 300), ReadoutPlacement.Floating(400, 300, 2000, 32, Work));

    // Centred icons start at 1000, the widgets button ends at 180.
    private static readonly PixelRect Start100 = new(1000, 1289, 1044, 1337);
    private static readonly PixelRect Widgets100 = new(12, 1289, 180, 1337);

    [Fact]
    public void Left_sits_after_the_widgets_button()
    {
        var place = ReadoutPlacement.DockedLeft(Bar100, Widgets100, Start100, 160, 1.0);

        Assert.Equal(new PixelRect(188, 0, 348, 48), place);
    }

    [Fact]
    public void Left_without_widgets_starts_at_the_bar_margin()
    {
        var place = ReadoutPlacement.DockedLeft(Bar100, null, Start100, 160, 1.0);

        Assert.Equal(new PixelRect(8, 0, 168, 48), place);
    }

    [Fact]
    public void Left_scales_its_gaps()
    {
        var bar = new PixelRect(0, 1265, 2548, 1337);
        var place = ReadoutPlacement.DockedLeft(bar, new PixelRect(18, 1265, 270, 1337), new PixelRect(900, 1265, 966, 1337), 240, 1.5);

        Assert.Equal(new PixelRect(282, 0, 522, 72), place);
    }

    [Fact]
    public void Left_fits_exactly_up_to_the_gap_before_the_icons()
    {
        Assert.Equal(new PixelRect(188, 0, 992, 48), ReadoutPlacement.DockedLeft(Bar100, Widgets100, Start100, 804, 1.0));
        Assert.Null(ReadoutPlacement.DockedLeft(Bar100, Widgets100, Start100, 805, 1.0));
    }

    [Fact]
    public void Left_aligned_taskbar_leaves_no_room() =>
        Assert.Null(ReadoutPlacement.DockedLeft(Bar100, null, new PixelRect(12, 1289, 56, 1337), 160, 1.0));

    [Fact]
    public void Widgets_right_of_the_icons_are_ignored()
    {
        var place = ReadoutPlacement.DockedLeft(Bar100, new PixelRect(2100, 1289, 2200, 1337), Start100, 160, 1.0);

        Assert.Equal(new PixelRect(8, 0, 168, 48), place);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Left_needs_a_width(int width) =>
        Assert.Null(ReadoutPlacement.DockedLeft(Bar100, Widgets100, Start100, width, 1.0));

    [Fact]
    public void Left_needs_a_start_button_on_the_bar()
    {
        Assert.Null(ReadoutPlacement.DockedLeft(Bar100, Widgets100, new PixelRect(3000, 0, 3044, 48), 160, 1.0));
        Assert.Null(ReadoutPlacement.DockedLeft(Bar100, Widgets100, new PixelRect(1000, 1289, 1000, 1337), 160, 1.0));
    }

    [Fact]
    public void Left_needs_a_horizontal_bar()
    {
        var vertical = new PixelRect(0, 0, 48, 1337);

        Assert.Null(ReadoutPlacement.DockedLeft(vertical, null, new PixelRect(0, 600, 48, 644), 30, 1.0));
    }
}
