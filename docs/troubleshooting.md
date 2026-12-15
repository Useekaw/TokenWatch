# Troubleshooting

- **Log.** `%APPDATA%\TokenWatch\logs\tokenwatch.log` contains no tokens and no response bodies.
- **"Session expired" for Claude.** Start Claude Code once so that it refreshes the token.
- **Copilot without values.** Check with `gh auth status` that the GitHub CLI is signed in.
- **Test without real accounts.** `TokenWatch.App.exe --fake` starts with sample values in a separate data folder. It has three variants:
  - `--fake=signed-out`: without sign-in
  - `--fake=rising`: rising values
  - `--fake=switch`: with a switch suggestion
