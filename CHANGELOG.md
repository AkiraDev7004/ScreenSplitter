# Changelog

All notable changes to this project are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the
project uses [Semantic Versioning](https://semver.org/).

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
- Automatic software-rendering fallback (WARP) when the GPU driver refuses to create a
  Direct3D device inside the UMDF host process; reported by `sstool status` and the service.
