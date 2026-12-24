#!/bin/bash
# ============================================================================
#  ScreenSplitter - end-to-end test of the engine on a real Mac
#  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
#
#  Splits the main display into three monitors, opens a window on the second one,
#  takes a picture of the physical display and checks that everything is restored.
#  Usage: macos/test-engine.sh <ScreenSplitter.app> <prefix for the pictures>
# ============================================================================
set -uo pipefail
E="$1/Contents/Helpers/screensplitter-engine"; OUT="$2"
W="$(mktemp -d)"; failed=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; failed=1; fi; }
# Compares two outputs of "list". The order of the fields differs from call to call.
same() { python3 -c "
import json, sys
a, b = (sorted(json.load(open(f)), key=lambda d: d['uuid']) for f in sys.argv[1:])
if a != b: print('before:', a); print('now:   ', b); sys.exit(1)" "$1" "$2"; }
displays() { system_profiler SPDisplaysDataType 2>/dev/null | grep -c "ScreenSplit [0-9]"; }

"$E" list > "$W/before.json"
read -r UUID WIDTH HEIGHT < <(python3 -c "
import json; d=[x for x in json.load(open('$W/before.json')) if x['primary']][0]; print(d['uuid'], d['width'], d['height'])")
echo "main display $UUID ${WIDTH}x${HEIGHT}"
python3 - "$W/plan.json" "$UUID" "$WIDTH" "$HEIGHT" <<'P'
import json, sys
path, uuid, w, h = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
a, b = w * 5 // 8 // 8 * 8, h // 2 // 8 * 8
json.dump({"schemaVersion": 1, "name": "test", "target": {"devicePath": uuid, "friendlyName": "t", "width": w, "height": h, "refreshHz": 60},
  "monitors": [{"x": 0, "y": 0, "width": a, "height": h, "isPrimary": True},
               {"x": a, "y": 0, "width": w - a, "height": b, "isPrimary": False},
               {"x": a, "y": b, "width": w - a, "height": h - b, "isPrimary": False}]}, open(path, "w"))
P
screencapture -x "$OUT-1-before.png"

mkfifo "$W/stdin"
"$E" run "$W/plan.json" < "$W/stdin" > "$W/out.txt" 2>&1 & PID=$!
exec 3> "$W/stdin"   # closing this ends the engine, like the app does
for _ in $(seq 60); do grep -q '"event"' "$W/out.txt" && break; sleep 0.5; done
cat "$W/out.txt"
check "engine reports ready" "grep -q '\"ready\"' '$W/out.txt'"
check "three virtual displays exist" "[ \$(displays) = 3 ]"
open -a Calculator 2>/dev/null; sleep 6
check "engine still runs" "kill -0 $PID"

# The physical display is the one the engine still lists.
"$E" list > "$W/during.json"; cat "$W/during.json"; echo
N=$(system_profiler SPDisplaysDataType 2>/dev/null | grep -c "Resolution:")
echo "$N displays connected"
for i in $(seq "$N"); do screencapture -x -D "$i" "$OUT-2-display$i.png"; done
echo "cpu of the engine: $(ps -o %cpu= -p $PID) %, memory: $(( $(ps -o rss= -p $PID) / 1024 )) MB"

exec 3>&-
for _ in $(seq 20); do kill -0 $PID 2>/dev/null || break; sleep 0.25; done
check "engine stops when the app closes the pipe" "! kill -0 $PID 2>/dev/null"
sleep 3
check "virtual displays are gone" "[ \$(displays) = 0 ]"
"$E" list > "$W/after.json"
check "arrangement is restored" "same '$W/before.json' '$W/after.json'"

# A crash must restore everything, too.
mkfifo "$W/stdin2"; "$E" run "$W/plan.json" < "$W/stdin2" > "$W/out2.txt" 2>&1 & PID=$!
exec 3> "$W/stdin2"
for _ in $(seq 60); do grep -q '"event"' "$W/out2.txt" && break; sleep 0.5; done
check "starts a second time" "grep -q '\"ready\"' '$W/out2.txt'"
kill -9 $PID; sleep 4
"$E" list > "$W/crash.json"
check "arrangement is restored after a crash" "same '$W/before.json' '$W/crash.json'"
exec 3>&-
exit $failed
