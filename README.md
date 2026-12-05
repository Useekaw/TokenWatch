# TokenWatch

TokenWatch is a small Windows 11 app. It shows in the taskbar how much of the usage limits of your AI coding tools you have already used, and whether you are on pace.

It supports exactly three tools:

- **Claude** (Claude Code with a Pro or Max plan)
- **Codex** (OpenAI Codex CLI signed in with ChatGPT)
- **GitHub Copilot** (premium requests)

TokenWatch is a private project. There are no accounts, no licence and no server of its own. Everything runs locally on your machine.

## What it is for

You usually notice plan limits such as "5 hours" or "week" only when you hit them. TokenWatch answers three questions at a glance:

1. **How much is used?** Percent per limit window, such as 5 h, week or month.
2. **Am I going too fast?** Usage compared with the time that has passed in the window. From that it projects the value at reset.
3. **When do I run out?** Estimated time until the limit and time until the reset.

When one tool runs low and another still has room, the overview suggests switching.

## What you see

| Surface | Content |
| --- | --- |
| **Readout** | Compact values right in the taskbar, one segment per tool. Embedded on the left or right of the taskbar, or as a floating window. Left click opens the popover, right click opens the menu. |
| **Tray icons** | One program icon and, optionally, one icon per tool with its percentage. The colour shows the danger level. |
| **Popover** | The main view: an overview of all tools and, per tool, limit cards with pace marker, projection and reset, plus pace history, daily usage and, for Claude, token usage and cost. Can be pinned. |
| **Notifications** | Windows notifications at 70 and 90 % (or every 10 %), after a reset and, if wanted, on under-use. Can be muted until the next reset. |
| **Settings** | Language (same as Windows, German, English), autostart, work days, readout, colour scheme, own icons, notifications, turning tools on and off. |

**Danger levels:**

- **Grey:** the tool is not in use.
- **Normal:** usage is on pace.
- **Orange:** at this pace the limit is reached before the reset.
- **Red:** the limit is reached or expected in under 30 minutes.

Colour schemes: Windows 11 or Gruvbox Material. Light or dark follows Windows.

## How it works

TokenWatch uses the sign-ins the tools store on your machine themselves. You do not enter an API key. A background loop fetches the limits, and the UI only draws the state that loop delivers.

| Tool | Sign-in | Source |
| --- | --- | --- |
| Claude | `~/.claude/.credentials.json` from Claude Code, read only | `api.anthropic.com/api/oauth/usage` |
| Claude cost | none | Local logs in `~/.claude/projects/**/*.jsonl`, prices from `pricing.json` |
| Codex | `auth.json` in `CODEX_HOME` or `~/.codex`, otherwise through `codex app-server` | `chatgpt.com/backend-api/wham/usage` or JSON-RPC to the Codex process |
| Copilot | Own token, otherwise `gh auth token`, otherwise `GH_TOKEN` or `GITHUB_TOKEN` | `api.github.com/copilot_internal/user` |

**Polling:**

- **Normal:** every minute, Claude every 2 minutes.
- **When idle:** the interval slowly grows to 15 minutes.
- **On errors and rate limits:** the interval grows step by step.
- **With a locked screen, standby, battery saver or no network:** no requests.

**Pace:** TokenWatch compares usage with the time that has passed in the window. If you have used 60 % after 40 % of the time, you are 20 points above pace. In week and month windows you can count only your work days as passed time.

**Data:** settings, last values, history (182 days) and logs live in `%APPDATA%\TokenWatch`. An own Copilot token is kept in Windows Credential Manager. Tokens never appear in TokenWatch's files or logs.

## Limitations

> [!WARNING]
> TokenWatch uses **internal, undocumented interfaces** of Anthropic, OpenAI and GitHub. They can change at any time. Values are then missing until TokenWatch is adapted.
>
> No provider explicitly allows using its CLI sign-in in a third-party tool. Anthropic reserves the right to stop such use without notice. You use TokenWatch at your own risk for your account.

- **Windows 11 only.** Windows 10, Linux and macOS are not supported.
- **The Claude token is never refreshed.** TokenWatch only reads it. Current Claude values are therefore only available while Claude Code runs on the same machine and keeps the token fresh.
- **Codex with the secure store** needs the `codex` program. Without it the Codex tab stays empty.
- **One account per tool.** Several Claude or Codex accounts are not supported.
- **Cost for Claude only.** It is an estimate from local logs and list prices, not a bill. Logs that Claude Code deleted before TokenWatch first ran are missing.
- **Readout on the main taskbar only.** Other monitors get no readout. Without room on the left, the readout moves to the right.
- **No agent activity.** TokenWatch does not show whether an agent is working.
- **No automatic updates.** An update means: download the new zip and replace the folder.
- **Not signed.** SmartScreen warns on first start. With Smart App Control turned on, TokenWatch does not start at all.

## Requirements

To run:

- Windows 11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- At least one of the tools, signed in:
  - **Claude:** [Claude Code](https://code.claude.com), signed in with a Claude plan.
  - **Codex:** [Codex CLI](https://github.com/openai/codex), signed in with ChatGPT. The `codex` program is only needed for the secure store.
  - **Copilot:** a Copilot plan and either the [GitHub CLI](https://cli.github.com) with `gh auth login` or an own token in the settings.

To build:

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (version as in `global.json`), on Windows or Linux. Or the container `mcr.microsoft.com/dotnet/sdk:10.0`.

Bundled libraries: [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) (tray icons and notifications) and [Serilog](https://serilog.net) (log file). The tests use xUnit.

## Install

TokenWatch is portable. It needs no installer and no admin rights.

1. Install the .NET 10 Desktop Runtime if it is missing.
2. Download `TokenWatch-<version>-win-x64.zip` from the releases page.
3. Remove the download mark before you extract the zip, otherwise SmartScreen blocks the first start:

   ```powershell
   Unblock-File .\TokenWatch-<version>-win-x64.zip
   ```

4. Extract the zip to a fixed place, for example `%LOCALAPPDATA%\Programs`.
5. Start `TokenWatch\TokenWatch.App.exe`.
6. Optional: turn on "Settings → General → Start with Windows".

If you did not remove the mark, choose "More info" and then "Run anyway" in the SmartScreen warning.

Windows puts new tray icons in the overflow behind the arrow first. Under "Settings → Personalization → Taskbar → Other system tray icons" you can show them permanently.

The app follows the display language of Windows: German on a German Windows, English otherwise. "Settings → General → Language" sets a fixed language instead. The change takes effect after a restart.

### Update

1. Quit TokenWatch from the tray menu.
2. Replace the `TokenWatch` folder with the one from the new zip.
3. Start TokenWatch.

Settings and history stay, because they live in `%APPDATA%\TokenWatch` and never in the program folder. The app checks the autostart entry on every start. After moving the folder, one manual start is enough.

### Uninstall

1. Turn off autostart.
2. Quit TokenWatch.
3. Delete the program folder.
4. Delete `%APPDATA%\TokenWatch` if settings and history should go too.

## Own icons

TokenWatch ships no logos of the tools. It shows the letters `Cl`, `Cx` and `Cp` instead. Put own icons named `claude`, `codex` and `copilot` with the extension `.svg` or `.png` into `%APPDATA%\TokenWatch\icons`. "Settings → Display → Open folder" creates the folder. New files take effect after a restart.

- SVG needs a `viewBox` and filled `path` elements, like the files from [Simple Icons](https://simpleicons.org). At most 256 KB.
- PNG at most 1 MB.
- "Settings → Display → Icon colours" chooses between one colour, the text colour (default), and the colours of the file. In SVG, `fill` counts as an attribute or style, also inherited from `<g>`, as `#rgb`, `#rrggbb`, `rgb()` or a colour name. Paths without their own colour, with `currentColor` or with a gradient take the text colour. In one colour, a PNG becomes a silhouette.

Whether you may use a logo is up to the trademark guidelines of its owner.

## Troubleshooting

- **Log:** `%APPDATA%\TokenWatch\logs\tokenwatch.log`. It contains no tokens and no response bodies.
- **"Session expired" for Claude:** start Claude Code once so it refreshes the token.
- **Copilot without values:** check with `gh auth status` that the GitHub CLI is signed in.
- **Test without real accounts:** `TokenWatch.App.exe --fake` starts with sample values in a separate data folder. Variants:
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

The design is in [docs/design.md](docs/design.md), the progress and all deviations from the design in [docs/progress.md](docs/progress.md). Both are in German.

### Build and test

Build and tests also run on Linux. The app itself only starts on Windows.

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

`scripts/package.sh <version>` builds `artifacts/TokenWatch-<version>-win-x64.zip` with the fixed folder `TokenWatch/`. Without a version it builds `0.0.0-dev`.

```sh
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 sh scripts/package.sh 1.0.0
```

### Release

A tag `v<major>.<minor>.<patch>` starts the `release` workflow. It runs the tests, builds the zip with the version from the tag and creates a Forgejo release.

```sh
git tag v1.0.0 && git push origin v1.0.0
```

Tags such as `v1.2.0-beta.1` also create a normal release. Mark it as a pre-release by hand afterwards.

## Trademarks

TokenWatch is an independent project. It is not affiliated with, endorsed by or sponsored by Anthropic, OpenAI, GitHub or Microsoft. Claude is a trademark of Anthropic, PBC. OpenAI and Codex are trademarks of OpenAI. GitHub and GitHub Copilot are trademarks of GitHub, Inc. Microsoft and Windows are trademarks of the Microsoft group of companies. All trademarks belong to their respective owners.
