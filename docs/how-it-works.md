# How TokenWatch works

TokenWatch uses the sign-ins that the tools store on your machine. You do not enter an API key. A background loop fetches the limits, and the UI draws only the state that the loop delivers.

## Sign-ins and sources

| Tool | Sign-in | Source |
| --- | --- | --- |
| Claude | `~/.claude/.credentials.json` from Claude Code, read only | `api.anthropic.com/api/oauth/usage` |
| Claude cost | none | Local logs in `~/.claude/projects/**/*.jsonl`, prices from `pricing.json` |
| Codex | `auth.json` in `CODEX_HOME` or `~/.codex`, otherwise through `codex app-server` | `chatgpt.com/backend-api/wham/usage` or JSON-RPC to the Codex process |
| Copilot | Your own token, otherwise `gh auth token`, otherwise `GH_TOKEN` or `GITHUB_TOKEN` | `api.github.com/copilot_internal/user` |

## Polling

- **Normal:** every minute, Claude every 2 minutes.
- **When idle:** the interval grows to 15 minutes.
- **On errors and rate limits:** the interval doubles with each failure, up to 30 minutes.
- **With a locked screen, standby, battery saver, or no network:** no requests.

## Pace

TokenWatch compares usage with the time that has passed in the window. If you have used 60 % after 40 % of the time, you are 20 points above pace. In week and month windows, you can count only your work days as passed time.

## Danger levels

- **Grey:** the tool is not in use.
- **Normal:** usage is on pace.
- **Orange:** at this pace, you reach the limit before the reset.
- **Red:** you have reached the limit, or you will reach it in under 30 minutes.

## Data

Settings, last values, history, and logs live in `%APPDATA%\TokenWatch`. TokenWatch keeps 182 days of history. TokenWatch keeps your own Copilot token in Windows Credential Manager. Tokens never appear in TokenWatch's files or logs.
