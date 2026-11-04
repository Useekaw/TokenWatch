#!/bin/sh
# Builds artifacts/TokenWatch-<version>-win-x64.zip with a fixed folder TokenWatch/ inside.
# Needs only the .NET 10 SDK, so it runs the same in the SDK container and in CI.
set -eu

version="${1:-0.0.0-dev}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="$root/artifacts"
stage="$out/stage/TokenWatch"
zip="$out/TokenWatch-$version-win-x64.zip"

rm -rf "$out/stage" "$zip"
mkdir -p "$stage"

dotnet publish "$root/src/TokenWatch.App/TokenWatch.App.csproj" \
  -c Release -r win-x64 --self-contained false \
  -p:Version="$version" -o "$stage"

dotnet run "$root/scripts/Zip.cs" -- "$stage" "$zip"
rm -rf "$out/stage"
echo "$zip"
