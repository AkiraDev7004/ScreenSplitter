// ScreenSplitter engine - display information and arrangement.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
import AppKit
import ColorSync
import CVirtualDisplay
import EngineCore

/// One physical display as reported by `screensplitter-engine list`.
struct DisplayInfo: Codable, Equatable {
    var id: UInt32
    var uuid: String
    var name: String
    var x: Int, y: Int            // points
    var width: Int, height: Int   // pixels
    var scale: Int                // pixels per point
    var refreshHz: Int
    var primary: Bool
    var millimetersPerPixel: Double

    var bounds: IntRect { IntRect(x: x, y: y, width: width / scale, height: height / scale) }
}

extension NSScreen {
    var displayID: CGDirectDisplayID { (deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0 }
}

extension IntRect {
    init(_ r: CGRect) { self.init(x: Int(r.minX.rounded()), y: Int(r.minY.rounded()), width: Int(r.width.rounded()), height: Int(r.height.rounded())) }
}

enum Displays {
    static func active() -> [CGDirectDisplayID] {
        var ids = [CGDirectDisplayID](repeating: 0, count: 32)
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(32, &ids, &count) == .success else { return [] }
        return Array(ids.prefix(Int(count)))
    }

    static func isOurs(_ id: CGDirectDisplayID) -> Bool { CGDisplayVendorNumber(id) == SSVirtualDisplayVendor }

    /// Connected physical displays that are switched on (not in display sleep).
    @MainActor static func physical() -> [DisplayInfo] {
        let names = Dictionary(NSScreen.screens.map { ($0.displayID, $0.localizedName) }, uniquingKeysWith: { first, _ in first })
        return active().filter { !isOurs($0) && CGDisplayIsAsleep($0) == 0 }.compactMap { id in
            guard let mode = CGDisplayCopyDisplayMode(id), let uuid = CGDisplayCreateUUIDFromDisplayID(id)?.takeRetainedValue(),
                  let uuidText = CFUUIDCreateString(nil, uuid) as String? else { return nil }
            let bounds = CGDisplayBounds(id)
            let millimeters = CGDisplayScreenSize(id).width
            return DisplayInfo(
                id: id, uuid: uuidText,
                name: names[id] ?? "Bildschirm \(id)",
                x: Int(bounds.minX), y: Int(bounds.minY),
                width: mode.pixelWidth, height: mode.pixelHeight,
                scale: max(1, Int((Double(mode.pixelWidth) / Double(max(1, mode.width))).rounded())),
                refreshHz: refreshRate(mode),
                primary: CGDisplayIsMain(id) != 0,
                millimetersPerPixel: millimeters > 0 ? Double(millimeters) / Double(mode.pixelWidth) : 25.4 / 109)
        }
    }

    /// Places all displays. `.forAppOnly`: macOS restores the previous
    /// arrangement by itself as soon as this process ends, for whatever reason.
    static func apply(_ positions: [(id: CGDirectDisplayID, rect: IntRect)]) -> Bool {
        var config: CGDisplayConfigRef?
        guard CGBeginDisplayConfiguration(&config) == .success else { return false }
        for p in positions {
            // A new display may start as a mirror of the only physical one.
            if CGDisplayMirrorsDisplay(p.id) != kCGNullDirectDisplay { CGConfigureDisplayMirrorOfDisplay(config, p.id, kCGNullDirectDisplay) }
            CGConfigureDisplayOrigin(config, p.id, Int32(p.rect.x), Int32(p.rect.y))
        }
        return CGCompleteDisplayConfiguration(config, .forAppOnly) == .success
    }

    /// Selects the mode with the given size in points if macOS picked another one.
    static func ensureMode(_ id: CGDirectDisplayID, width: Int, height: Int, scale: Int, refreshHz: Int) {
        let options = [kCGDisplayShowDuplicateLowResolutionModes as String: true] as CFDictionary
        guard let modes = CGDisplayCopyAllDisplayModes(id, options) as? [CGDisplayMode] else { return }
        let sameSize = modes.filter { $0.width == width && $0.height == height && $0.pixelWidth == width * scale }
        guard let mode = sameSize.first(where: { refreshRate($0) == refreshHz }) ?? sameSize.first else { return }
        CGDisplaySetDisplayMode(id, mode, nil)
    }

    /// False if macOS changed the resolution of a physical display since `display` was read.
    /// It may do that when displays are added, because it keeps settings per set of displays.
    static func hasSize(_ display: DisplayInfo) -> Bool {
        guard let mode = CGDisplayCopyDisplayMode(display.id) else { return false }
        return mode.pixelWidth == display.width && mode.pixelHeight == display.height && mode.width == display.bounds.width
    }

    static func hasRefreshRate(_ display: DisplayInfo) -> Bool {
        guard let mode = CGDisplayCopyDisplayMode(display.id) else { return false }
        return refreshRate(mode) == display.refreshHz
    }

    static func refreshRate(_ mode: CGDisplayMode) -> Int { mode.refreshRate > 0 ? Int(mode.refreshRate.rounded()) : 60 }
}
