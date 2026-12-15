# TokenWatch

TokenWatch is a small Windows 11 app. It shows in the taskbar how much of each usage limit of your AI coding tools you have used, and whether you are on pace.

It supports exactly three tools:

- **Claude:** Claude Code with a Pro or Max plan.
- **Codex:** OpenAI Codex CLI, signed in with ChatGPT.
- **GitHub Copilot:** premium requests.

TokenWatch is a private project. There are no accounts, no licence, and no server of its own. Everything runs locally on your machine.

## What it is for

You usually notice a plan limit such as "5 hours" or "week" only when you hit it. TokenWatch answers three questions:

1. **How much is used?** Percent per limit window, such as 5 h, week, or month.
2. **Am I going too fast?** Usage compared with the time that has passed in the window. From that comparison, TokenWatch projects the value at reset.
3. **When do I run out?** Estimated time until the limit and time until the reset.

When one tool runs low and another tool still has room, the overview suggests that you switch.

## What you see

| Part | Content |
| --- | --- |
| **Readout** | Compact values in the taskbar, one segment per tool. The readout is embedded on the left or right of the taskbar, or it is a floating window. A left click opens the popover. A right click opens the menu. |
| **Tray icons** | One program icon and, optionally, one icon per tool with its percentage. The colour shows the danger level. |
| **Popover** | The main view. It has an overview of all tools. Per tool, it has limit cards with pace marker, projection, and reset, plus pace history and daily usage. For Claude, it also has token usage and cost. You can pin the popover. |
| **Notifications** | Windows notifications at 70 % and 90 %, or at every 10 %. TokenWatch also notifies after a reset and, if you turn it on, on under-use. You can mute notifications until the next reset. |
| **Settings** | Language, autostart, work days, readout, colour scheme, own icons, notifications, and which tools are on. |

**Danger levels:**

- **Grey:** the tool is not in use.
- **Normal:** usage is on pace.
- **Orange:** at this pace, you reach the limit before the reset.
- **Red:** you have reached the limit, or you will reach it in under 30 minutes.

The colour scheme is Windows 11 or Gruvbox Material. Light or dark mode follows Windows.

## How it works

TokenWatch uses the sign-ins that the tools store on your machine. You do not enter an API key. A background loop fetches the limits, and the UI draws only the state that the loop delivers.

| Tool | Sign-in | Source |
| --- | --- | --- |
| Claude | `~/.claude/.credentials.json` from Claude Code, read only | `api.anthropic.com/api/oauth/usage` |
| Claude cost | none | Local logs in `~/.claude/projects/**/*.jsonl`, prices from `pricing.json` |
| Codex | `auth.json` in `CODEX_HOME` or `~/.codex`, otherwise through `codex app-server` | `chatgpt.com/backend-api/wham/usage` or JSON-RPC to the Codex process |
| Copilot | Your own token, otherwise `gh auth token`, otherwise `GH_TOKEN` or `GITHUB_TOKEN` | `api.github.com/copilot_internal/user` |

**Polling:**

- **Normal:** every minute, Claude every 2 minutes.
- **When idle:** the interval grows to 15 minutes.
- **On errors and rate limits:** the interval doubles with each failure, up to 30 minutes.
- **With a locked screen, standby, battery saver, or no network:** no requests.

**Pace.** TokenWatch compares usage with the time that has passed in the window. If you have used 60 % after 40 % of the time, you are 20 points above pace. In week and month windows, you can count only your work days as passed time.

**Data.** Settings, last values, history, and logs live in `%APPDATA%\TokenWatch`. TokenWatch keeps 182 days of history. TokenWatch keeps your own Copilot token in Windows Credential Manager. Tokens never appear in TokenWatch's files or logs.

## Limitations

> [!WARNING]
> TokenWatch uses **internal, undocumented interfaces** of Anthropic, OpenAI, and GitHub. They can change at any time. Values are then missing until a TokenWatch update follows the change.
>
> No provider explicitly allows the use of its CLI sign-in in a third-party tool. Anthropic reserves the right to stop such use without notice. You use TokenWatch at your own risk for your account.

- **Windows 11 only.** Windows 10, Linux, and macOS are not supported.
- **TokenWatch never refreshes the Claude token.** TokenWatch only reads the token. Current Claude values are therefore available only while Claude Code runs on the same machine and keeps the token fresh.
- **Codex with the secure store** needs the `codex` program. Without the program, the Codex tab stays empty.
- **One account per tool.** Several Claude or Codex accounts are not supported.
- **Cost for Claude only.** The cost is an estimate from local logs and list prices, not a bill. Logs that Claude Code deleted before TokenWatch first ran are missing.
- **Readout on the main taskbar only.** Other monitors get no readout. Without room on the left, the readout moves to the right.
- **No agent activity.** TokenWatch does not show whether an agent is working.
- **No automatic updates.** To update, download the new zip and replace the folder.
- **Not signed.** SmartScreen warns on first start. With Smart App Control turned on, TokenWatch does not start at all.

## Requirements

To run TokenWatch, you need:

- Windows 11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), x64
- At least one of the tools, signed in:
  - **Claude:** [Claude Code](https://code.claude.com), signed in with a Claude plan.
  - **Codex:** [Codex CLI](https://github.com/openai/codex), signed in with ChatGPT. You need the `codex` program only for the secure store.
  - **Copilot:** a Copilot plan and either the [GitHub CLI](https://cli.github.com) with `gh auth login` or your own token in the settings.

To build TokenWatch, you need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows or Linux, in the version that `global.json` names. The container `mcr.microsoft.com/dotnet/sdk:10.0` also works.

TokenWatch bundles two libraries. [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) draws the tray icons and sends the notifications. [Serilog](https://serilog.net) writes the log file. The tests use xUnit.

## Install

TokenWatch is portable. It needs no installer and no admin rights.

1. If the .NET 10 Desktop Runtime is missing, install it.
2. Download `TokenWatch-<version>-win-x64.zip` from the releases page.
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

### Update

1. Quit TokenWatch from the tray menu.
2. Replace the `TokenWatch` folder with the folder from the new zip.
3. Start TokenWatch.

Settings and history stay, because they live in `%APPDATA%\TokenWatch` and never in the program folder. The app checks the autostart entry on every start. After you move the folder, start TokenWatch once by hand.

### Uninstall

1. Turn off autostart.
2. Quit TokenWatch.
3. Delete the program folder.
4. To remove settings and history too, delete `%APPDATA%\TokenWatch`.

## Use your own icons

TokenWatch ships no logos of the tools. It shows the letters `Cl`, `Cx`, and `Cp` instead. To use your own icons:

1. Open **Settings**, select **Display**, and choose **Open folder**. TokenWatch creates the folder `%APPDATA%\TokenWatch\icons`.
2. Put files named `claude`, `codex`, and `copilot` with the extension `.svg` or `.png` into the folder.
3. Restart TokenWatch.

The files have these limits:

- An SVG needs a `viewBox` and filled `path` elements, like the files from [Simple Icons](https://simpleicons.org). An SVG is at most 256 KB.
- A PNG is at most 1 MB.

**Icon colours**, under **Display** in **Settings**, chooses between one colour, the text colour, and the colours of the file. The text colour is the default.

- In an SVG, TokenWatch reads `fill` as an attribute or a style, also when a `<g>` element passes it down. The value is `#rgb`, `#rrggbb`, `rgb()`, or a colour name.
- A path without its own colour, with `currentColor`, or with a gradient takes the text colour.
- In one colour, a PNG becomes a silhouette.

The trademark guidelines of the owner of a logo decide whether you may use the logo.

## Troubleshooting

- **Log.** `%APPDATA%\TokenWatch\logs\tokenwatch.log` contains no tokens and no response bodies.
- **"Session expired" for Claude.** Start Claude Code once so that it refreshes the token.
- **Copilot without values.** Check with `gh auth status` that the GitHub CLI is signed in.
- **Test without real accounts.** `TokenWatch.App.exe --fake` starts with sample values in a separate data folder. It has three variants:
  - `--fake=signed-out`: without sign-in
  - `--fake=rising`: rising values
  - `--fake=switch`: with a switch suggestion

## Development

The repository holds three projects:

| Project | Content |
| --- | --- |
| `src/TokenWatch.Core` | Models, providers, pace, scheduler, storage. No Windows dependency. |
| `src/TokenWatch.App` | WPF UI, tray, taskbar, Windows calls |
| `tests/TokenWatch.Core.Tests` | xUnit tests for Core |

To regenerate the list, run `ls -d src/* tests/*`.

The design is in [docs/design.md](docs/design.md). The progress and all deviations from the design are in [docs/progress.md](docs/progress.md). Both documents are in German.

### Build and test

Build and tests also run on Linux. The app itself starts only on Windows.

```sh
dotnet build
dotnet test
```

Without a local SDK, use the container:

```sh
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src \
	mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

### Build the package

`scripts/package.sh <version>` builds `artifacts/TokenWatch-<version>-win-x64.zip` with the fixed folder `TokenWatch/`. Without a version, the script builds `0.0.0-dev`.

```sh
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src \
	mcr.microsoft.com/dotnet/sdk:10.0 sh scripts/package.sh 1.0.0
```

### Release

A tag `v<major>.<minor>.<patch>` starts the `release` workflow. The workflow runs the tests, builds the zip with the version from the tag, and creates a Forgejo release.

```sh
git tag v1.0.0 && git push origin v1.0.0
```

A tag such as `v1.2.0-beta.1` also creates a normal release. Mark that release as a pre-release by hand afterwards.

## Trademarks

TokenWatch is an independent project. It is not affiliated with, endorsed by, or sponsored by Anthropic, OpenAI, GitHub, or Microsoft. Claude is a trademark of Anthropic, PBC. OpenAI and Codex are trademarks of OpenAI. GitHub and GitHub Copilot are trademarks of GitHub, Inc. Microsoft and Windows are trademarks of the Microsoft group of companies. All trademarks belong to their respective owners.
