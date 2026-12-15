# Install, update, and uninstall TokenWatch

TokenWatch is portable. It needs no installer and no admin rights.

## Requirements

- Windows 11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), x64
- At least one of the tools, signed in:
  - **Claude:** [Claude Code](https://code.claude.com), signed in with a Claude plan.
  - **Codex:** [Codex CLI](https://github.com/openai/codex), signed in with ChatGPT. You need the `codex` program only for the secure store.
  - **Copilot:** a Copilot plan and either the [GitHub CLI](https://cli.github.com) with `gh auth login` or your own token in the settings.

## Install

1. If the .NET 10 Desktop Runtime is missing, install it.
2. Download `TokenWatch-<version>-win-x64.zip` from the [releases page](https://github.com/Useekaw/TokenWatch/releases).
3. SmartScreen blocks the first start of a downloaded zip. Before you extract the zip, remove the download mark:

   ```powershell
   Unblock-File .\TokenWatch-<version>-win-x64.zip
   ```

4. Extract the zip to a fixed place, for example `%LOCALAPPDATA%\Programs`.
5. Start `TokenWatch\TokenWatch.App.exe`.
6. To start TokenWatch with Windows, open **Settings**, select **General**, and turn on **Start with Windows**.

If you did not remove the download mark, choose **More info** and then **Run anyway** in the SmartScreen warning.

Windows first puts new tray icons in the overflow behind the arrow. To show them permanently, open the Windows settings and go to **Personalization**, **Taskbar**, **Other system tray icons**.

The app follows the display language of Windows. It is German on a German Windows and English otherwise. To set a fixed language, open **Settings**, select **General**, and change **Language**. The change takes effect after a restart.

## Update

1. Quit TokenWatch from the tray menu.
2. Replace the `TokenWatch` folder with the folder from the new zip.
3. Start TokenWatch.

Settings and history stay, because they live in `%APPDATA%\TokenWatch` and never in the program folder. The app checks the autostart entry on every start. After you move the folder, start TokenWatch once by hand.

## Uninstall

1. Turn off autostart.
2. Quit TokenWatch.
3. Delete the program folder.
4. To remove settings and history too, delete `%APPDATA%\TokenWatch`.
