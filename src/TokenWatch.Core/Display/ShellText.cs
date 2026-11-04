namespace TokenWatch.Core.Display;

public sealed record ShellText(string Open, string Settings, string Quit, string Pin, string Unpin, string MuteUntilReset, string HideUntilReset, string Overview)
{
    private static readonly ShellText German = new(
        Open: "Öffnen",
        Settings: "Einstellungen",
        Quit: "Beenden",
        Pin: "Anpinnen",
        Unpin: "Lösen",
        MuteUntilReset: "Meldungen bis zum Reset stumm",
        HideUntilReset: "Bis zum Reset im Readout ausblenden",
        Overview: "Übersicht");

    private static readonly ShellText English = new(
        Open: "Open",
        Settings: "Settings",
        Quit: "Quit",
        Pin: "Pin",
        Unpin: "Unpin",
        MuteUntilReset: "Mute notifications until reset",
        HideUntilReset: "Hide in the readout until reset",
        Overview: "Overview");

    public static ShellText For(Language language) => language == Language.English ? English : German;
}
