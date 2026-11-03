using TokenWatch.Core.Charts;
using TokenWatch.Core.Display;

namespace TokenWatch.Core.Tests;

public class ChartTextTests
{
    [Fact]
    public void Day_label_follows_the_language()
    {
        var day = new DateOnly(2026, 3, 7);

        Assert.Equal("07.03.", ChartText.For(Language.German).DayLabel(day));
        Assert.Equal("3/7", ChartText.For(Language.English).DayLabel(day));
    }

    [Fact]
    public void Range_and_span_texts_insert_their_values()
    {
        var german = ChartText.For(Language.German);
        var english = ChartText.For(Language.English);

        Assert.Equal("30 T.", german.RangeDays(30));
        Assert.Equal("30d", english.RangeDays(30));
        Assert.Equal("letzte 2 Std.", german.SpanLast("2 Std."));
        Assert.Equal("last 2h", english.SpanLast("2h"));
    }
}
