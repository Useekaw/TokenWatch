# Build, test, and release TokenWatch

The repository holds three projects:

| Project | Content |
| --- | --- |
| `src/TokenWatch.Core` | Models, providers, pace, scheduler, storage. No Windows dependency. |
| `src/TokenWatch.App` | WPF UI, tray, taskbar, Windows calls |
| `tests/TokenWatch.Core.Tests` | xUnit tests for Core |

To regenerate the list, run `ls -d src/* tests/*`.

The design is in [design.md](design.md). The progress and all deviations from the design are in [progress.md](progress.md). Both documents are in German.

## Requirements

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows or Linux, in the version that `global.json` names. The container `mcr.microsoft.com/dotnet/sdk:10.0` also works.

TokenWatch bundles two libraries. [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) draws the tray icons and sends the notifications. [Serilog](https://serilog.net) writes the log file. The tests use xUnit.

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

A tag `v<major>.<minor>.<patch>` starts the `release` workflow. The workflow runs the tests, builds the zip with the version from the tag, and creates a release.

```sh
git tag v1.0.0 && git push origin v1.0.0
```

A tag such as `v1.2.0-beta.1` also creates a normal release. Mark that release as a pre-release by hand afterwards.
