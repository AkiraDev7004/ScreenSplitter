# macOS part

* `Engine/` – Swift package. `EngineCore` (arrangement, marker, layout file; tested on macOS and Linux),
  `CVirtualDisplay` (Objective-C wrapper for `CGVirtualDisplay`), `ScreenSplitterEngine` (program).
* `build.sh` – builds `ScreenSplitter.app` and the `.dmg`. The user interface comes from `src/ScreenSplitter.Desktop`.

The app starts `screensplitter-engine run <layout.json>` and keeps its stdin open; closing it stops the engine.
The engine writes one JSON object per line: `{"event":"ready"}` or `{"event":"error","code":"…","message":"…"}`.

| Exit code | Meaning | Reaction of the app |
|---|---|---|
| 0 | stopped normally | – |
| 2 / 6 | failure / capture problem | restart, at most three times in two minutes |
| 3 | screen recording not allowed | explain |
| 4 | emergency shortcut | switch the layout off |
| 10 / 11 | display disconnected / screen locked | wait, then start again |

User documentation: [docs/MACOS.md](../docs/MACOS.md)
