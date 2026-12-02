namespace TokenWatch.Core.Display;

public sealed record ShellText(string Open, string Settings, string Quit, string MuteUntilReset, string HideUntilReset, string Overview,
    string All, string Pin, string Unpin, string Dock, string Undock)
{
    private static readonly ShellText German = new(
        Open: "Öffnen",
        Settings: "Einstellungen",
        Quit: "Beenden",
        MuteUntilReset: "Meldungen bis zum Reset stumm",
        HideUntilReset: "Bis zum Reset im Readout ausblenden",
        Overview: "Übersicht",
        All: "Alle",
        Pin: "Anpinnen",
        Unpin: "Lösen",
        Dock: "Readout in die Taskleiste",
        Undock: "Readout aus der Taskleiste lösen");

    private static readonly ShellText English = new(
        Open: "Open",
        Settings: "Settings",
        Quit: "Quit",
        MuteUntilReset: "Mute notifications until reset",
        HideUntilReset: "Hide in the readout until reset",
        Overview: "Overview",
        All: "All",
        Pin: "Pin",
        Unpin: "Unpin",
        Dock: "Dock the readout in the taskbar",
        Undock: "Undock the readout");

    public static ShellText For(Language language) => language == Language.English ? English : German;
}
