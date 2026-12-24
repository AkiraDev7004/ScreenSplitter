#!/bin/sh
# ScreenSplitter - packs published Linux builds into .tar.gz files.
# Usage: linux/package.sh <publish folder> <architecture name> <version> <output folder>
#   e.g. linux/package.sh out/linux-x64 x64 1.2.0 artifacts/release
set -eu
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SRC="$1"; ARCH="$2"; VERSION="$3"; OUT="$(mkdir -p "$4" && cd "$4" && pwd)"
NAME="ScreenSplitter-$VERSION-linux-$ARCH"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
mkdir -p "$TMP/$NAME/app"
cp -R "$SRC/." "$TMP/$NAME/app/"
cp "$ROOT/linux/install.sh" "$ROOT/LICENSE" "$ROOT/NOTICE.md" "$ROOT/docs/LINUX.md" "$TMP/$NAME/"
cp "$ROOT/src/ScreenSplitter.App/Assets/ScreenSplitter.png" "$TMP/$NAME/screensplitter.png"
find "$TMP" -type d -exec chmod 755 {} +
find "$TMP" -type f -exec chmod 644 {} +
chmod 755 "$TMP/$NAME/install.sh" "$TMP/$NAME/app/ScreenSplitter"
OWNER=""
tar --version 2>/dev/null | grep -q GNU && OWNER="--owner=0 --group=0" # BusyBox tar has no such option
tar -C "$TMP" $OWNER -czf "$OUT/$NAME.tar.gz" "$NAME"
echo "$OUT/$NAME.tar.gz"
