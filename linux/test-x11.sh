#!/bin/sh
# ScreenSplitter - end-to-end test on an invisible X server (needs Xvfb, xrandr, xprop, xdotool, xwininfo, xterm; wmctrl if xdotool is older than 3.20210804).
# Usage: linux/test-x11.sh <ScreenSplitter program> <window manager command>
#   Splits a 3840x2160 screen into three monitors, maximizes a window and checks that it
#   fills exactly one of them.
set -eu
APP="$1"; shift
HOME="$(mktemp -d)"; XDG_RUNTIME_DIR="$HOME/run"; DISPLAY=":$((100 + $$ % 500))"
export HOME XDG_RUNTIME_DIR DISPLAY LC_ALL=C XDG_SESSION_TYPE=x11
unset WAYLAND_DISPLAY XDG_CONFIG_HOME XDG_CURRENT_DESKTOP 2>/dev/null || true
mkdir -p "$XDG_RUNTIME_DIR" "$HOME/.config/ScreenSplitter/Layouts"; chmod 700 "$XDG_RUNTIME_DIR"
PIDS=""
DONE=""
trap '[ -n "$DONE" ] || echo "FAIL: test stopped early" >&2; kill $PIDS 2>/dev/null || true; rm -rf "$HOME"' EXIT
fail() { DONE=1; echo "FAIL: $*" >&2; exit 1; }

Xvfb "$DISPLAY" -screen 0 3840x2160x24 >/dev/null 2>&1 & PIDS="$PIDS $!"
sleep 1.5
"$@" >"$HOME/wm.log" 2>&1 & PIDS="$PIDS $!"
sleep 2
"$APP" --check | head -1 | grep -q '^Ready' || fail "window manager not accepted: $("$APP" --check | head -1)"

OUTPUT="$(xrandr --query | awk '/ connected/{print $1; exit}')"
cat > "$HOME/.config/ScreenSplitter/Layouts/t.json" <<J
{"schemaVersion":1,"name":"t","target":{"devicePath":"$OUTPUT","friendlyName":"TV","width":3840,"height":2160,"refreshHz":60},
 "monitors":[{"x":0,"y":0,"width":2560,"height":2160,"isPrimary":true},{"x":2560,"y":0,"width":1280,"height":1080,"isPrimary":false},{"x":2560,"y":1080,"width":1280,"height":1080,"isPrimary":false}]}
J
echo '{"layoutActive":true,"lastLayoutFile":"t.json","gridSize":40}' > "$HOME/.config/ScreenSplitter/settings.json"
"$APP" --restore
[ "$(xrandr --listmonitors | grep -c ScreenSplit-)" = 3 ] || fail "expected 3 monitors"

sleep 1
xterm -geometry 60x20+2700+1200 -T probe -e sleep 30 >/dev/null 2>&1 & PIDS="$PIDS $!"
sleep 2
W="$(xdotool search --name '^probe$' | tail -1)"
[ -n "$W" ] || fail "test window did not open"
if command -v wmctrl >/dev/null 2>&1; then wmctrl -i -r "$W" -b add,maximized_vert,maximized_horz
else xdotool windowstate --add MAXIMIZED_VERT "$W"; xdotool windowstate --add MAXIMIZED_HORZ "$W"; fi # one state per call
sleep 1.5
SIZE="$(xwininfo -id "$W" | awk '/Absolute upper-left X/{x=$4}/Absolute upper-left Y/{y=$4}/Width/{w=$2}/Height/{h=$2}END{print x, y, w, h}')"
MONITOR="$(echo "$SIZE" | awk '
  function on(n, mx, my, mw, mh) { if ($1 >= mx && $2 >= my && $1 + $3 <= mx + mw && $2 + $4 <= my + mh && $3 * $4 >= 0.9 * mw * mh) print n }
  { on(1, 0, 0, 2560, 2160); on(2, 2560, 0, 1280, 1080); on(3, 2560, 1080, 1280, 1080) }')"
[ -n "$MONITOR" ] || fail "window does not fill exactly one monitor (x y w h: $SIZE)"

"$APP" --off
[ "$(xrandr --listmonitors | grep -c ScreenSplit- || true)" = 0 ] || fail "monitors were not removed"
DONE=1
echo "ok: maximized window fills monitor $MONITOR (x y w h: $SIZE), screen restored"
