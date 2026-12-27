# Changelog

All notable changes to this project are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the
project uses [Semantic Versioning](https://semver.org/).

## [1.4.0] – 2026-12-27

### Added
- **Gamma, brightness, contrast and colour** for the whole screen (Windows, section *Bild* in the editor). They replace
  the colour sliders of the NVIDIA control panel, which have no visible effect while a layout is active. The compositor
  corrects the finished picture on the graphics card; unchanged settings cost nothing. Streams and screenshots of a
  virtual monitor keep the original colours.

### Tests
- The build server checks the colours on the display of a real layout.

## [1.3.2] – 2026-12-26

### Changed
- Less delay between a change and the real screen: every picture is shown at once and replaces an older one that is
  still waiting. Before, the compositor waited for the previous picture first, up to 50 ms while a game uses the
  graphics card completely. Measured with a real layout: 36.5 ms → 29.8 ms on average, 72.5 ms → 62 ms with other
  movement (Windows Server 2025); no difference on Windows Server 2022.

### Tests
- The build server measures the time from a change on a virtual monitor until it is on the physical display.

## [1.3.1] – 2026-12-26

### Fixed
- **Stutter on all monitors while a game uses the graphics card completely.** The tiny copy job of the compositor had
  to wait for whole frames of the game: 31 ms instead of 1 ms (Rust, GTX 1070). Of the 33 pictures per second of
  the game only 14 reached the screen. The compositor now runs in the realtime class of the GPU scheduler.
- The mouse was locked into Steam and into fullscreen videos. It is now only held in games that take hold of the
  pointer themselves (hide it while the mouse moves). Steam, launchers, browsers and other programs never hold it.

### Changed
- The log shows the GPU priority and the longest wait for the graphics card per minute.

## [1.3.0] – 2026-12-24

### Added
- **The mouse stays in the game**: while a game is in front, the pointer cannot leave it. Fullscreen games
  hold it the whole time, games in a window while the pointer is hidden (looking around). Alt+Tab releases
  it at once. Games are recognized by the list Windows itself keeps, by well-known game folders and engines.
  Can be switched off in the settings ("Maus in Spielen festhalten").

### Changed
- Updates: the program only says that there is a new version, in a small window with a button. Nothing is
  downloaded before the click on "Jetzt aktualisieren"; then it loads (with progress) and installs. The
  message never takes the focus and waits until a fullscreen game or video has ended.

### Fixed
- A fullscreen video could be stretched across all monitors and could not be closed. A window that got onto the
  hidden physical display was moved back without a new size and therefore still belonged to that display for
  Windows; the browser went back there, once per second. Windows now always get the size of their monitor.
- Windows that were brought back were restored and maximized again, which showed the animation of Windows over and
  over and took the focus away from other programs. They are now moved without any animation or activation, and
  return to the monitor on which they were last.
- A mouse area set by a game that stuck out by a few pixels was replaced by the whole desktop.

### Tests
- Every change is now also tried out with a real layout on a Windows build server: fullscreen, minimized and
  maximized windows and a fast mouse in games.

## [1.2.1] – 2026-12-24

### Changed
- Setup: no longer offers to enable the test mode of Windows if the driver is rejected. The driver does
  not need it, and games with Easy Anti-Cheat (e.g. Rust) do not start in that mode.

## [1.2.0] – 2026-12-24

### Added
- **Automatic updates**: the program looks for a new version at start and every 30 minutes,
  downloads it in the background and reports when it is ready. One click installs it; the active
  layout comes back by itself. Can be switched off in the settings.
  - Updates are signed. A download that was changed, truncated or replaced is never installed.
  - Linux: works for copies installed with `install.sh`. macOS: opens the download page.
- macOS (experimental): disk images for Apple chips and Intel. With every change GitHub's Macs (macOS 26
  on an Apple chip, macOS 15 on Intel) split their screen into three monitors, capture the pictures and
  check that everything is restored, also after a crash. Not tested yet: a real monitor, long use.

### Fixed
- Setup: waits until the old service has really ended, reports a service or driver that does not
  start instead of hiding it, and an active layout returns after an update in any case.
- macOS: the Dock was hidden behind the picture, the resolution of the physical display could change
  while it was split, and the engine could not be compiled with Xcode 16.

## [1.1.0] – 2026-12-24 (not published)

### Added
- **macOS version (experimental)**: virtual displays instead of a
  driver, ScreenCaptureKit, pause and resume when the screen is locked, asleep or disconnected,
  emergency shortcut ⌃⌥⇧F12, self test. Build with `macos/build.sh`, see `docs/MACOS.md`.
- **Linux version for X11**: the X server splits the output itself (RandR 1.5), nothing is captured
  or copied. Works with Openbox, i3 and Metacity; KDE, XFCE, Cinnamon, GNOME and Wayland are
  detected and refused with an explanation, see `docs/LINUX.md`.
- New editor for macOS and Linux (Avalonia) with the same layout files as on Windows.

### Fixed
- Editor: drawing a new monitor directly next to the selected one resized the selected one.
- Windows: stutter and laggy mouse pointer while a layout is active. The frame pacing introduced
  in the last 1.0.0 build waited for the swap chain a second time without having presented, which
  blocked the output for up to ~50 ms after every quiet moment. Measured with a hidden-window
  benchmark: change-to-output time while typing 30 ms → 1 ms on average (max. 66 → 3 ms).
- Windows: the compositor no longer overrides the mouse confinement of games, no longer changes
  the window order every second, and never waits for hung windows.

## [1.0.0] – 2026-11-15

### Added
- **IddCx virtual display driver** (UMDF 2): up to 16 virtual monitors with freely chosen
  resolutions, created at runtime; unique EDID per monitor so Windows remembers per-monitor
  settings; starts with zero monitors; dead-man watchdog removes all monitors when the
  service stops sending heartbeats; diagnostics via `sstool status`.
- **Compositor** (C++/D3D11): DXGI Desktop Duplication capture of every virtual monitor,
  pixel-exact (1:1) composition onto the physical display, GPU shared textures with CPU
  fallback, mouse pointer rendering, keeps the mouse out of the physical display area,
  moves stray windows onto the primary virtual monitor, follows desktop switches
  (login screen, lock screen, UAC), emergency hotkey **Ctrl+Alt+Shift+F12**.
- **Layout editor** (WPF/.NET 8): pick the physical display, draw/move/resize monitors with
  grid and edge snapping, numbering, primary monitor, presets, exact pixel input,
  save/load JSON layouts, validation, live preview of the real screen, tray icon.
- **Windows service**: applies layouts with SetDisplayConfig via the compositor, automatic
  revert unless the change is confirmed within 15 s, restores the original display
  configuration on deactivation/failure, crash/hang supervision, autostart of the last
  layout at boot (before logon).
- **Installer** (Inno Setup): service, driver (certificate import, optional test signing),
  tray autostart, clean uninstall. Scripts for manual driver installation and test signing.
- `sstool.exe`: driver install/uninstall/status/test tool without devcon.
- Setup imports the driver certificate only into stores where it is missing; `/NOCERT` skips the import.
- Documentation: user guide (`docs/USAGE.md`), test procedure (`docs/TESTING.md`), screenshots.
- Driver tries a Direct3D 12 / D3D11On12 device on the GPU before falling back to software
  rendering; `sstool status` reports the rendering path and the driver host memory limit.
- Compositor copies only changed regions (DXGI dirty/move rects) and presents only when the
  desktop or the cursor changed – large CPU/GPU savings, especially at 4K.
- Automatic software-rendering fallback (WARP) when the GPU driver refuses to create a
  Direct3D device inside the UMDF host process; reported by `sstool status` and the service.
- Low latency presentation: the driver declares a hardware cursor (Windows no longer draws the
  pointer into the frames), the compositor draws the cursor at its live position, keeps at most
  one frame queued (waitable swap chain), runs with high priority (MMCSS "DisplayPostProcessing")
  and the highest GPU thread priority.

### Fixed
- Editor: drawn rectangles disappeared and moves/resizes were undone when the mouse button was
  released (mouse-capture release was treated as an aborted drag). Rectangles drawn smaller than
  the minimum size are now enlarged instead of being dropped.
