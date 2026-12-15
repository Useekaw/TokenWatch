# Build, test, and release TokenWatch

The repository holds three projects:

| Project | Content |
| --- | --- |
| `src/TokenWatch.Core` | Models, providers, pace, scheduler, storage. No Windows dependency. |
| `src/TokenWatch.App` | WPF UI, tray, taskbar, Windows calls |
| `tests/TokenWatch.Core.Tests` | xUnit tests for Core |

To regenerate the list, run `ls -d src/* tests/*`.

## Requirements

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows or Linux, in the version that `global.json` names. The container `mcr.microsoft.com/dotnet/sdk:10.0` also works.

TokenWatch bundles two libraries. [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) draws the tray icons and sends the notifications. [Serilog](https://serilog.net) writes the log file. The tests use xUnit.

## Tooling

[mise](https://mise.jdx.dev) installs the .NET SDK, [commitizen](https://commitizen-tools.github.io/commitizen/), and [pre-commit](https://pre-commit.com), and runs the tasks. Run `mise tasks` to list them.

```sh
mise install
mise run setup
```

`mise run setup` installs the git hooks. They check whitespace, line endings, and YAML, JSON, and TOML files on every commit. The commit message must follow [Conventional Commits](https://www.conventionalcommits.org).

## Build and test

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

## Build the package

`scripts/package.sh <version>` builds `artifacts/TokenWatch-<version>-win-x64.zip` with the fixed folder `TokenWatch/`. Without a version, the script builds `0.0.0-dev`.

```sh
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src \
	mcr.microsoft.com/dotnet/sdk:10.0 sh scripts/package.sh 1.0.0
```

## Release

A tag `v<major>.<minor>.<patch>` starts the `release` workflow. The workflow runs the tests, builds the zip with the version from the tag, and creates a GitHub release with the zip.

`mise run release` takes the next version from the commits since the last tag, then creates and pushes the tag. It runs only on an up-to-date `main`.

```sh
mise run release
mise run release -- --prerelease beta
```

A tag with a suffix, such as `v1.2.0-beta.1`, creates a pre-release. The release notes come from the commits: a pre-release lists the changes since the last tag, a final release all changes since the last final release. Only `feat`, `fix`, `refactor`, `perf`, and breaking changes appear.
