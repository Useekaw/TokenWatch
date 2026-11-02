using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Display;

namespace TokenWatch.Core.Tests;

public class PopoverToggleTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void Opens_when_nothing_closed_it() =>
        Assert.True(new PopoverToggle(_clock).MayOpen());

    [Fact]
    public void Click_that_just_took_the_foreground_away_does_not_reopen()
    {
        var toggle = new PopoverToggle(_clock);
        toggle.Dismissed();

        _clock.Advance(TimeSpan.FromMilliseconds(299));

        Assert.False(toggle.MayOpen());
    }

    [Fact]
    public void A_later_click_opens_again()
    {
        var toggle = new PopoverToggle(_clock);
        toggle.Dismissed();

        _clock.Advance(TimeSpan.FromMilliseconds(300));

        Assert.True(toggle.MayOpen());
    }

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, true, true, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, false, true, true)]
    public void Foreground_rule(bool pinned, bool isPopover, bool ownProcess, bool visible, bool closes) =>
        Assert.Equal(closes, PopoverToggle.ClosesOnForeground(pinned, isPopover, ownProcess, visible));
}
