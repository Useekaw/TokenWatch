namespace TokenWatch.Core.Display;

public enum Language
{
    German,
    English,
}

internal sealed record UiText(
    string UnderOneMinute,
    string JustNow,
    string OnTrack,
    string Headroom,
    string CredentialMissing,
    string RateLimited,
    string NothingSetUp,
    string NoDataYet,
    string RefreshTimedOut,
    string SessionExpired,
    string ResponseUnreadable,
    string NetworkFailed,
    string FiveHours,
    string Week,
    Func<string, string> ServerError,
    Func<string, string> RefreshCrashed,
    Func<string, string> ResetIn,
    Func<string, string> Forecast,
    Func<string, string> LimitIn,
    Func<string, string> RateLimitedUntil,
    Func<string, string> Stale,
    Func<string, string> Updated)
{
    private static readonly UiText German = new(
        UnderOneMinute: "unter 1 Min.",
        JustNow: "gerade eben",
        OnTrack: "Im Plan",
        Headroom: "Reserve",
        CredentialMissing: "Anmeldung fehlt",
        RateLimited: "Rate-Limit aktiv",
        NothingSetUp: "Nichts eingerichtet",
        NoDataYet: "Noch keine Daten",
        RefreshTimedOut: "Abruf hat zu lange gedauert",
        SessionExpired: "Sitzung abgelaufen",
        ResponseUnreadable: "Antwort nicht lesbar",
        NetworkFailed: "Netzwerkfehler",
        FiveHours: "5 Stunden",
        Week: "Woche",
        ServerError: status => $"Serverfehler ({status})",
        RefreshCrashed: type => $"Abruf fehlgeschlagen ({type})",
        ResetIn: duration => $"Reset in {duration}",
        Forecast: range => $"Prognose {range}",
        LimitIn: duration => $"Limit in {duration}",
        RateLimitedUntil: clock => $"Rate-Limit bis {clock}",
        Stale: duration => $"Keine neuen Daten seit {duration}",
        Updated: age => $"Stand {age}");

    private static readonly UiText English = new(
        UnderOneMinute: "under 1m",
        JustNow: "just now",
        OnTrack: "Within pace",
        Headroom: "headroom",
        CredentialMissing: "Sign-in required",
        RateLimited: "Rate limited",
        NothingSetUp: "Nothing set up",
        NoDataYet: "No data yet",
        RefreshTimedOut: "Refresh took too long",
        SessionExpired: "Session expired",
        ResponseUnreadable: "Unreadable response",
        NetworkFailed: "Network error",
        FiveHours: "5 hours",
        Week: "Week",
        ServerError: status => $"Server error ({status})",
        RefreshCrashed: type => $"Refresh failed ({type})",
        ResetIn: duration => $"Resets in {duration}",
        Forecast: range => $"Forecast {range}",
        LimitIn: duration => $"limit in {duration}",
        RateLimitedUntil: clock => $"Rate limited until {clock}",
        Stale: duration => $"No new data for {duration}",
        Updated: age => $"Refreshed {age}");

    public static UiText For(Language language) => language == Language.English ? English : German;
}
