#!/bin/sh
# ScreenSplitter - installs a package and updates it exactly like the program does.
# Usage: linux/test-update.sh <package.tar.gz>   (needs Xvfb and openbox)
set -eu
PACKAGE="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
HOME="$(mktemp -d)"; export HOME DISPLAY=":$((700 + $$ % 200))" XDG_SESSION_TYPE=x11 XDG_RUNTIME_DIR="$HOME/run"
unset WAYLAND_DISPLAY XDG_CONFIG_HOME XDG_DATA_HOME 2>/dev/null || true
mkdir -m 700 "$XDG_RUNTIME_DIR"
APP="$HOME/.local/share/screensplitter"; UPDATES="$APP-updates"
PIDS=""
trap 'kill $PIDS 2>/dev/null || true; pkill -f "$APP/ScreenSplitter" 2>/dev/null || true' EXIT
fail() { echo "FAIL $*" >&2; cat "$UPDATES/install.log" 2>/dev/null || true; exit 1; }
running() { pgrep -f "^$APP/ScreenSplitter" || true; }

Xvfb "$DISPLAY" -screen 0 1920x1080x24 >/dev/null 2>&1 & PIDS="$PIDS $!"
sleep 1.5
openbox >/dev/null 2>&1 & PIDS="$PIDS $!"
mkdir -p "$HOME/first" "$UPDATES/unpacked"
tar -C "$HOME/first" -xzf "$PACKAGE"
"$HOME"/first/*/install.sh >/dev/null
"$APP/ScreenSplitter" >/dev/null 2>&1 & OLD=$!
sleep 4
kill -0 $OLD || fail "the installed program does not start"
touch "$APP/old-version"

tar -C "$UPDATES/unpacked" -xzf "$PACKAGE"
sh "$UPDATES"/unpacked/*/install.sh --update $OLD &
sleep 2
[ -e "$APP/old-version" ] || fail "files were replaced while the program was running"
kill $OLD; wait $OLD 2>/dev/null || true
for _ in $(seq 40); do [ ! -e "$APP/old-version" ] && [ -n "$(running)" ] && break; sleep 0.5; done
[ ! -e "$APP/old-version" ] || fail "the program was not replaced"
[ -n "$(running)" ] || fail "the new version was not started"
[ ! -e "$APP.new" ] || fail "temporary files were left behind"
echo "ok   update waited for the program, replaced it and started the new version"
