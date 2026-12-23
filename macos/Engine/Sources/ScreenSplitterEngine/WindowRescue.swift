// ScreenSplitter engine - moves windows off the covered physical display.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
// macOS moves windows together with "their" display. Windows that were open on
// the split display would stay hidden below the picture of the virtual ones.
// Moving windows of other apps needs the accessibility permission (optional).
import AppKit
import ApplicationServices
import EngineCore

enum WindowRescue {
    static func run(from source: IntRect, to area: IntRect) {
        guard AXIsProcessTrusted() else { return }
        let sourceRect = CGRect(x: source.x, y: source.y, width: source.width, height: source.height)
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        guard let windows = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else { return }

        var owners = Set<pid_t>()
        for w in windows where (w[kCGWindowLayer as String] as? Int) == 0 {
            guard let pid = w[kCGWindowOwnerPID as String] as? Int, pid != Int(getpid()),
                  let dictionary = w[kCGWindowBounds as String] as? [String: Any],
                  let bounds = CGRect(dictionaryRepresentation: dictionary as CFDictionary) else { continue }
            if sourceRect.contains(CGPoint(x: bounds.midX, y: bounds.midY)) { owners.insert(pid_t(pid)) }
        }

        for pid in owners {
            let app = AXUIElementCreateApplication(pid)
            AXUIElementSetMessagingTimeout(app, 0.5) // never hang on an unresponsive app
            var value: CFTypeRef?
            guard AXUIElementCopyAttributeValue(app, kAXWindowsAttribute as CFString, &value) == .success, let list = value as? [AXUIElement] else { continue }
            for window in list {
                guard var position = point(window), var size = size(window),
                      sourceRect.contains(CGPoint(x: position.x + size.width / 2, y: position.y + size.height / 2)) else { continue }
                let target = Geometry.relocate(window: IntRect(CGRect(origin: position, size: size)), from: source, to: area)
                position = CGPoint(x: target.x, y: target.y)
                size = CGSize(width: target.width, height: target.height)
                if let v = AXValueCreate(.cgPoint, &position) { AXUIElementSetAttributeValue(window, kAXPositionAttribute as CFString, v) }
                if let v = AXValueCreate(.cgSize, &size) { AXUIElementSetAttributeValue(window, kAXSizeAttribute as CFString, v) }
            }
        }
    }

    private static func attribute(_ window: AXUIElement, _ name: String) -> AXValue? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(window, name as CFString, &value) == .success, let value, CFGetTypeID(value) == AXValueGetTypeID() else { return nil }
        return (value as! AXValue)
    }

    private static func point(_ window: AXUIElement) -> CGPoint? {
        var p = CGPoint.zero
        guard let v = attribute(window, kAXPositionAttribute as String), AXValueGetValue(v, .cgPoint, &p) else { return nil }
        return p
    }

    private static func size(_ window: AXUIElement) -> CGSize? {
        var s = CGSize.zero
        guard let v = attribute(window, kAXSizeAttribute as String), AXValueGetValue(v, .cgSize, &s) else { return nil }
        return s
    }
}
