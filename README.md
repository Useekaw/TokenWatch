# TokenWatch

Private Windows-App, die Limits, Tempo und Kosten von KI-Coding-Tools in der Taskleiste zeigt.

Das Design steht in [docs/design.md](docs/design.md), der Stand der Umsetzung in [docs/progress.md](docs/progress.md).

## Bauen und testen

Voraussetzung ist das .NET-10-SDK. Build und Tests laufen auch unter Linux, die App startet nur unter Windows.

```sh
dotnet build
dotnet test
```

## Paket bauen

`scripts/package.sh <Version>` baut `artifacts/TokenWatch-<Version>-win-x64.zip` mit dem festen Ordner `TokenWatch/`. Das Skript braucht nur das .NET-10-SDK, etwa im Container:

```sh
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 sh scripts/package.sh 1.0.0
```

Ohne Version entsteht `0.0.0-dev`.

## Release

Ein Tag `v<Major>.<Minor>.<Patch>` startet den Workflow `release`: Er testet, baut das Zip mit der Version aus dem Tag und legt ein Forgejo-Release mit dem Zip an.

```sh
git tag v1.0.0 && git push origin v1.0.0
```

## Installieren und aktualisieren

TokenWatch ist portabel und braucht die .NET-10-Desktop-Runtime. Einstellungen, Verlauf und Logs liegen in `%APPDATA%\TokenWatch`, nie im Programmordner.

- Installieren: Zip entpacken und `TokenWatch\TokenWatch.App.exe` starten.
- Aktualisieren: TokenWatch über das Tray-Menü beenden, den Ordner `TokenWatch` durch den aus dem neuen Zip ersetzen, neu starten.
- Autostart: Schalter „Mit Windows starten“ unter Einstellungen → Allgemein. Die App prüft den Eintrag bei jedem Start, ein verschobener Ordner muss also nur einmal von Hand gestartet werden.

Die Exe ist nicht signiert. Ein heruntergeladenes Zip trägt eine Download-Markierung, die der Explorer beim Entpacken auf die Exe überträgt. SmartScreen blockiert dann den ersten Start, bis man „Weitere Informationen“ und „Trotzdem ausführen“ wählt. Das lässt sich vermeiden, indem man die Markierung vor dem Entpacken entfernt:

```powershell
Unblock-File .\TokenWatch-1.0.0-win-x64.zip
```

Ist Smart App Control aktiv, startet eine unsignierte Exe gar nicht.
