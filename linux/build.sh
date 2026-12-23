#!/bin/sh
# ScreenSplitter - builds all Linux packages (needs the .NET 10 SDK).
# Usage: linux/build.sh [output folder]
set -eu
cd "$(dirname "$0")/.."
OUT="${1:-artifacts/release}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
for pair in linux-x64:x64 linux-arm64:arm64 linux-musl-x64:musl-x64; do
  rid="${pair%%:*}"
  dotnet publish src/ScreenSplitter.Desktop -c Release -r "$rid" --self-contained true -o "artifacts/$rid" --nologo -v q -p:DebugType=none "-p:OutputPath=$PWD/obj/publish-build/$rid/"
  sh linux/package.sh "artifacts/$rid" "${pair#*:}" "$VERSION" "$OUT"
done
