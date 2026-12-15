# TokenWatch

TokenWatch is a small Windows 11 app. It shows in the taskbar how much of each usage limit of your AI coding tools you have used, and whether you are on pace.

It supports exactly three tools:

- **Claude:** Claude Code with a Pro or Max plan.
- **Codex:** OpenAI Codex CLI, signed in with ChatGPT.
- **GitHub Copilot:** premium requests.

TokenWatch is a private project. It has no accounts and no server of its own, and it is licensed under the [MIT License](LICENSE). Everything runs locally on your machine.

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

The colour scheme is Windows 11 or Gruvbox Material. Light or dark mode follows Windows.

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

## Documentation

- [Install, update, and uninstall TokenWatch](docs/install.md). The guide starts with the requirements.
- [Use your own icons](docs/icons.md)
- [Troubleshooting](docs/troubleshooting.md)
- [How TokenWatch works](docs/how-it-works.md): sign-ins, sources, polling, pace, danger levels, and data.
- [Build, test, and release TokenWatch](docs/development.md)

## Trademarks

TokenWatch is an independent project. It is not affiliated with, endorsed by, or sponsored by Anthropic, OpenAI, GitHub, or Microsoft. Claude is a trademark of Anthropic, PBC. OpenAI and Codex are trademarks of OpenAI. GitHub and GitHub Copilot are trademarks of GitHub, Inc. Microsoft and Windows are trademarks of the Microsoft group of companies. All trademarks belong to their respective owners.
