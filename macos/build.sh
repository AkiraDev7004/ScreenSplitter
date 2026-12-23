#!/bin/bash
# ============================================================================
#  ScreenSplitter - builds ScreenSplitter.app and the .dmg (run on a Mac)
#  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
#
#  Needs: Xcode command line tools (xcode-select --install) and the .NET 10 SDK.
#  Usage: macos/build.sh [output folder]
#    ARCH=x86_64          build for Intel Macs (default: architecture of this Mac)
#    SIGN_ID="Developer ID Application: ..."  sign with a certificate (default: ad hoc)
# ============================================================================
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="${1:-artifacts/release}"
ARCH="${ARCH:-$(uname -m)}"
SIGN_ID="${SIGN_ID:--}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
case "$ARCH" in arm64) RID=osx-arm64 ;; x86_64) RID=osx-x64 ;; *) echo "unknown architecture $ARCH" >&2; exit 1 ;; esac

[ "$(uname -s)" = Darwin ] || { echo "This script has to run on macOS." >&2; exit 1; }
command -v swift >/dev/null || { echo "Xcode command line tools are missing. Run: xcode-select --install" >&2; exit 1; }
command -v dotnet >/dev/null || { echo ".NET 10 SDK is missing: https://dotnet.microsoft.com/download/dotnet/10.0" >&2; exit 1; }

WORK="artifacts/macos-$ARCH"
APP="$WORK/ScreenSplitter.app"
rm -rf "$WORK"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources" "$OUT"

echo "== engine ($ARCH)"
swift build --package-path macos/Engine -c release --arch "$ARCH"
cp "$(swift build --package-path macos/Engine -c release --arch "$ARCH" --show-bin-path)/screensplitter-engine" "$APP/Contents/Helpers/"

echo "== app ($RID)"
dotnet publish src/ScreenSplitter.Desktop -c Release -r "$RID" --self-contained true -o "$APP/Contents/MacOS" --nologo -v q \
  -p:PublishSingleFile=true -p:DebugType=none "-p:OutputPath=$PWD/obj/publish-build/$RID/"

echo "== bundle"
ICONS="$WORK/ScreenSplitter.iconset"
mkdir -p "$ICONS"
for s in 16 32 128 256 512; do
  sips -z $s $s src/ScreenSplitter.App/Assets/ScreenSplitter.png --out "$ICONS/icon_${s}x${s}.png" >/dev/null
  [ $s -lt 512 ] && sips -z $((s * 2)) $((s * 2)) src/ScreenSplitter.App/Assets/ScreenSplitter.png --out "$ICONS/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONS" -o "$APP/Contents/Resources/ScreenSplitter.icns"
rm -rf "$ICONS"
sed "s/@VERSION@/$VERSION/g" macos/Info.plist > "$APP/Contents/Info.plist"
cp LICENSE NOTICE.md "$APP/Contents/Resources/"

echo "== sign ($SIGN_ID)"
# Inside out: libraries and helpers first, the bundle last.
find "$APP/Contents/MacOS" "$APP/Contents/Helpers" -type f ! -name ScreenSplitter -print0 | while IFS= read -r -d '' f; do codesign --force --sign "$SIGN_ID" "$f"; done
codesign --force --sign "$SIGN_ID" "$APP"
codesign --verify --deep --strict "$APP"

echo "== disk image"
STAGE="$WORK/dmg"
mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
DMG="$OUT/ScreenSplitter-$VERSION-macos-$ARCH.dmg"
rm -f "$DMG"
hdiutil create -quiet -volname ScreenSplitter -srcfolder "$STAGE" -format UDZO "$DMG"
rm -rf "$STAGE"
echo "done: $DMG"
