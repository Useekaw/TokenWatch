namespace TokenWatch.Core.Display;

public sealed record ShellText(string Open, string Settings, string Quit, string Pin, string Unpin, string MuteUntilReset)
{
    private static readonly ShellText German = new(
        Open: "Öffnen",
        Settings: "Einstellungen",
        Quit: "Beenden",
        Pin: "Anpinnen",
        Unpin: "Lösen",
        MuteUntilReset: "Meldungen bis zum Reset stumm");

    private static readonly ShellText English = new(
        Open: "Open",
        Settings: "Settings",
        Quit: "Quit",
        Pin: "Pin",
        Unpin: "Unpin",
        MuteUntilReset: "Mute notifications until reset");

    public static ShellText For(Language language) => language == Language.English ? English : German;
}
