using TokenWatch.Core.Display;
using TokenWatch.Core.Parsing;

namespace TokenWatch.Core.Charts;

public sealed record ChartText(
    string RateTitle,
    string DailyTitle,
    string TokenTitle,
    string Trend,
    string Grid,
    string NotEnoughData,
    string NoTokens,
    string Period,
    string Input,
    string Output,
    string Cache,
    string Cost,
    string Today,
    string Last7Days,
    string ThisMonth,
    string Last30Days,
    string FilterHint,
    Func<int, string> RangeDays,
    Func<string, string> TodayValue,
    Func<string, string> SpanLast,
    Func<DateOnly, string> DayLabel)
{
    private static readonly ChartText German = new(
        RateTitle: "Tempo-Verlauf",
        DailyTitle: "Tagesnutzung",
        TokenTitle: "Token-Verbrauch",
        Trend: "Verlauf",
        Grid: "Kalender",
        NotEnoughData: "Noch zu wenig Daten",
        NoTokens: "Keine Token in den letzten 30 Tagen",
        Period: "Zeitraum",
        Input: "Input",
        Output: "Output",
        Cache: "Cache",
        Cost: "Kosten",
        Today: "Heute",
        Last7Days: "7 Tage",
        ThisMonth: "Monat",
        Last30Days: "30 Tage",
        FilterHint: "Klick filtert nach Modell",
        RangeDays: days => $"{days} T.",
        TodayValue: value => $"heute {value}",
        SpanLast: span => $"letzte {span}",
        DayLabel: day => $"{day.Day:00}.{day.Month:00}.");

    private static readonly ChartText English = new(
        RateTitle: "Pace history",
        DailyTitle: "Daily usage",
        TokenTitle: "Token usage",
        Trend: "Trend",
        Grid: "Calendar",
        NotEnoughData: "Not enough data yet",
        NoTokens: "No tokens in the last 30 days",
        Period: "Period",
        Input: "Input",
        Output: "Output",
        Cache: "Cache",
        Cost: "Cost",
        Today: "Today",
        Last7Days: "7 days",
        ThisMonth: "Month",
        Last30Days: "30 days",
        FilterHint: "Click to filter by model",
        RangeDays: days => $"{days}d",
        TodayValue: value => $"today {value}",
        SpanLast: span => $"last {span}",
        DayLabel: day => $"{day.Month}/{day.Day}");

    public static ChartText For(Language language) => language == Language.English ? English : German;

    public string PeriodLabel(UsagePeriod period) => period switch
    {
        UsagePeriod.Today => Today,
        UsagePeriod.Last7Days => Last7Days,
        UsagePeriod.ThisMonth => ThisMonth,
        _ => Last30Days,
    };
}
