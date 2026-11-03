namespace TokenWatch.Core.Notifications;

internal sealed record NoticeText(
    string TestBody,
    Func<string, string, string, string> ThresholdTitle,
    Func<string, string> Current,
    Func<string, string, string> CurrentAndReset,
    Func<string, string> ResetTitle,
    Func<string, string> ResetBody,
    Func<string, string, string> UnderUseTitle,
    Func<string, string, string> UnderUseBody)
{
    private static readonly NoticeText German = new(
        TestBody: "Testmeldung: So sehen Meldungen von TokenWatch aus.",
        ThresholdTitle: (tool, meter, percent) => $"{tool}: {meter} über {percent}",
        Current: value => $"Aktuell {value}",
        CurrentAndReset: (value, duration) => $"Aktuell {value}, Reset in {duration}",
        ResetTitle: tool => $"{tool}: Limit wieder frei",
        ResetBody: meters => $"{meters} zurückgesetzt",
        UnderUseTitle: (tool, meter) => $"{tool}: {meter} wenig genutzt",
        UnderUseBody: (projected, duration) => $"Hochrechnung {projected} bis zum Reset in {duration}");

    private static readonly NoticeText English = new(
        TestBody: "Test notification: this is how TokenWatch alerts look.",
        ThresholdTitle: (tool, meter, percent) => $"{tool}: {meter} above {percent}",
        Current: value => $"Now {value}",
        CurrentAndReset: (value, duration) => $"Now {value}, reset in {duration}",
        ResetTitle: tool => $"{tool}: limit available again",
        ResetBody: meters => $"{meters} reset",
        UnderUseTitle: (tool, meter) => $"{tool}: {meter} underused",
        UnderUseBody: (projected, duration) => $"Projected {projected} by the reset in {duration}");

    public static NoticeText For(Display.Language language) =>
        language == Display.Language.English ? English : German;
}
