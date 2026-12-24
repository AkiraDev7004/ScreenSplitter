#!/bin/sh
# ScreenSplitter - installs for the current user, no root needed.
#   ./install.sh              install or update
#   ./install.sh --uninstall  remove (saved layouts are kept)
#   ./install.sh --update PID called by the program: wait until it ended, install, start again
set -eu
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
APP="$DATA/screensplitter"
BIN="$HOME/.local/bin/screensplitter"
DESKTOP="$DATA/applications/screensplitter.desktop"
ICON="$DATA/icons/hicolor/512x512/apps/screensplitter.png"
AUTOSTART="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/screensplitter.desktop"

if [ "${1:-}" = "--uninstall" ]; then
  [ -x "$APP/ScreenSplitter" ] && "$APP/ScreenSplitter" --off || true
  rm -rf "$APP"
  rm -f "$BIN" "$DESKTOP" "$ICON" "$AUTOSTART"
  echo "ScreenSplitter wurde entfernt."
  exit 0
fi

SRC="$(cd "$(dirname "$0")" && pwd)"
[ -f "$SRC/app/ScreenSplitter" ] || { echo "Bitte aus dem entpackten Ordner starten." >&2; exit 1; }
if [ "${1:-}" = "--update" ]; then
  trap '' HUP # goes on when the terminal of the old version is closed
  exec >"$SRC/../../install.log" 2>&1
  N=0
  while kill -0 "$2" 2>/dev/null && [ $N -lt 60 ]; do sleep 0.5; N=$((N + 1)); done
fi
mkdir -p "$(dirname "$APP")" "$(dirname "$BIN")" "$(dirname "$DESKTOP")" "$(dirname "$ICON")"
# Copy completely first, so a full disk never leaves a half installed program behind.
rm -rf "$APP.new"
cp -R "$SRC/app" "$APP.new"
chmod +x "$APP.new/ScreenSplitter"
rm -rf "$APP"
mv "$APP.new" "$APP"
ln -sf "$APP/ScreenSplitter" "$BIN"
cp "$SRC/screensplitter.png" "$ICON"
cat > "$DESKTOP" <<D
[Desktop Entry]
Type=Application
Name=ScreenSplitter
Comment=Einen Bildschirm in mehrere Monitore teilen
Exec="$APP/ScreenSplitter"
Icon=screensplitter
Categories=Utility;Settings;
Terminal=false
D
command -v xrandr >/dev/null 2>&1 || echo "Hinweis: „xrandr“ fehlt noch (Debian/Ubuntu/Mint: x11-xserver-utils, Arch: xorg-xrandr, sonst: xrandr)."
if [ "${1:-}" = "--update" ]; then
  "$APP/ScreenSplitter" &
  exit 0
fi
echo "Installiert. Start über das Menü oder mit: $BIN"
echo
echo "Wird dein System unterstützt?"
"$APP/ScreenSplitter" --check || true
