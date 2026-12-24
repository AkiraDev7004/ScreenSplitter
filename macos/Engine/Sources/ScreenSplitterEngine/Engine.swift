// ScreenSplitter engine - activates one layout and keeps it running.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//   1. create one virtual display per monitor of the layout
//   2. arrange them in place of the physical display, which is parked next to them
//   3. cover the physical display with a black window
//   4. capture every virtual display and show its picture at the drawn position
//
// The engine never tries to repair a broken state: it exits, macOS removes the
// virtual displays and restores the arrangement, and the app starts it again.
import AppKit
import Carbon.HIToolbox
import CVirtualDisplay
import EngineCore
import ScreenCaptureKit

/// Keep in sync with src/ScreenSplitter.Desktop/Platform/MacBackend.cs
enum ExitCode: Int32 {
    case ok = 0, usage = 1, failed = 2, permission = 3, emergency = 4, capture = 6, displayGone = 10, locked = 11
}

/// While the screen is locked the picture of the virtual displays (with the
/// password field!) must not be needed: the engine gives the real display back
/// and the app starts it again after unlocking.
func isScreenLocked() -> Bool {
    let session = CGSessionCopyCurrentDictionary() as? [String: Any]
    return (session?["CGSSessionScreenIsLocked"] as? Bool) == true
}

func emit(_ event: String, code: String? = nil, message: String? = nil) {
    var object: [String: String] = ["event": event]
    object["code"] = code
    object["message"] = message
    if let data = try? JSONSerialization.data(withJSONObject: object, options: [.sortedKeys]), let line = String(data: data, encoding: .utf8) {
        print(line)
        fflush(stdout)
    }
}

/// The split display, set as soon as this process may ask CoreGraphics about it.
var splitDisplay = kCGNullDirectDisplay

func fail(_ reason: ExitCode, _ message: String) -> Never {
    // Locking the screen and display sleep also end captures and virtual displays.
    // That is no error: the app waits and starts the engine again afterwards.
    var code = reason
    if reason == .capture || reason == .failed {
        if isScreenLocked() { code = .locked }
        else if splitDisplay != kCGNullDirectDisplay && CGDisplayIsAsleep(splitDisplay) != 0 { code = .displayGone }
    }
    emit("error", code: "\(code)", message: message)
    exit(code.rawValue)
}

/// Black window over the whole physical display. AppKit must not move it.
private final class CoverWindow: NSWindow {
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    static func make(frame: NSRect) -> CoverWindow {
        let w = CoverWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
        w.isReleasedWhenClosed = false
        w.level = NSWindow.Level(rawValue: Int(CGShieldingWindowLevel()))
        w.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        w.backgroundColor = .black
        w.isOpaque = true
        w.hasShadow = false
        w.ignoresMouseEvents = true
        w.hidesOnDeactivate = false
        w.animationBehavior = .none
        let view = NSView(frame: NSRect(origin: .zero, size: frame.size))
        view.layer = CALayer()
        view.wantsLayer = true
        w.contentView = view
        w.setFrame(frame, display: true)
        return w
    }
}

@MainActor final class Engine: NSObject, NSApplicationDelegate {
    private let plan: Plan
    private let physical: DisplayInfo
    private let others: [DisplayInfo]
    private let selfTest: Bool

    private var virtual: [NSObject] = []
    private var ids: [CGDirectDisplayID] = []
    private var arrangement: Arrangement
    private var cover: NSWindow?
    private var layers: [CALayer] = []
    private var streams: [CaptureStream] = []
    private var pictures: [CVPixelBuffer?] = []
    private var markers: [NSWindow] = []
    private var timers: [Timer] = []
    private var lockObserver: NSObjectProtocol?
    private var lastCursor: CGPoint?
    private var checkPending = false

    private static let markerHeight = 40 // points

    init(plan: Plan, physical: DisplayInfo, others: [DisplayInfo], selfTest: Bool) {
        self.plan = plan
        self.physical = physical
        self.others = others
        self.selfTest = selfTest
        arrangement = Geometry.arrange(plan.monitors, physical: physical.bounds, others: others.map(\.bounds), scale: physical.scale)
    }

    // MARK: - 1 + 2: displays

    /// Must run before anything else asks CoreGraphics about displays.
    func createDisplays() {
        for (i, rect) in arrangement.virtual.enumerated() {
            guard let display = SSCreateVirtualDisplay("ScreenSplit \(i + 1)", UInt32(i + 1), UInt32(rect.width), UInt32(rect.height),
                                                       UInt32(physical.scale), Double(physical.refreshHz), physical.millimetersPerPixel, .main,
                                                       { fail(.capture, "macOS hat einen virtuellen Monitor entfernt.") })
            else { fail(.failed, "macOS konnte den virtuellen Monitor \(i + 1) nicht erstellen.") }
            virtual.append(display)
            ids.append(SSVirtualDisplayID(display))
        }

        splitDisplay = physical.id
        guard wait(10, until: { self.ids.allSatisfy { CGDisplayIsActive($0) != 0 || CGDisplayIsInMirrorSet($0) != 0 } })
        else { fail(.failed, "Die virtuellen Monitore wurden von macOS nicht aktiviert.") }

        for _ in 0..<4 {
            for (id, rect) in zip(ids, arrangement.virtual) where IntRect(CGDisplayBounds(id)).width != rect.width {
                Displays.ensureMode(id, width: rect.width, height: rect.height, scale: physical.scale, refreshHz: physical.refreshHz)
            }
            for display in [physical] + others where !Displays.hasSize(display) || !Displays.hasRefreshRate(display) {
                Displays.ensureMode(display.id, width: display.bounds.width, height: display.bounds.height, scale: display.scale, refreshHz: display.refreshHz)
            }
            let positions = Array(zip(ids, arrangement.virtual)) + [(physical.id, arrangement.physical)] + Array(zip(others.map(\.id), arrangement.others))
            _ = Displays.apply(positions.map { (id: $0.0, rect: $0.1) })
            if wait(2, until: { self.isArranged(exactly: true) }) { return }
        }
        // macOS closes gaps between monitors that do not touch. The picture does
        // not depend on the positions, so that is fine.
        if isArranged(exactly: false) { return }
        let actual = (ids + [physical.id]).map { "\(CGDisplayBounds($0))" }.joined(separator: " ")
        fail(.failed, "macOS hat die Anordnung nicht übernommen (\(actual)).")
    }

    private var mainDisplay: CGDirectDisplayID { ids[plan.monitors.firstIndex { $0.isPrimary } ?? 0] }

    private func isArranged(exactly: Bool) -> Bool {
        guard CGDisplayIsMain(mainDisplay) != 0, Displays.hasSize(physical) else { return false }
        let parked = IntRect(CGDisplayBounds(physical.id))
        for (id, wanted) in zip(ids, arrangement.virtual) {
            let actual = IntRect(CGDisplayBounds(id))
            if actual.intersects(parked) || actual.width != wanted.width || actual.height != wanted.height { return false }
            if exactly && actual != wanted { return false }
        }
        return true
    }

    private func wait(_ seconds: Double, until condition: () -> Bool) -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !condition() {
            if Date() > end { return false }
            RunLoop.main.run(until: Date().addingTimeInterval(0.05))
        }
        return true
    }

    // MARK: - 3: cover window

    func applicationDidFinishLaunching(_ notification: Notification) {
        if selfTest && !CGPreflightScreenCaptureAccess() {
            emit("selftest", message: "displays ok, capture skipped (no screen recording permission)")
            exit(ExitCode.ok.rawValue)
        }
        afterScreensAppear(attempts: 50) { [self] in
            makeCover()
            registerHotKey()
            registerDisplayCallback()
            startCapture(attempts: 40)
        }
    }

    private func screen(_ id: CGDirectDisplayID) -> NSScreen? { NSScreen.screens.first { $0.displayID == id } }

    private func afterScreensAppear(attempts: Int, _ next: @escaping () -> Void) {
        if (ids + [physical.id]).allSatisfy({ screen($0) != nil }) { next(); return }
        guard attempts > 0 else { fail(.failed, "Die virtuellen Monitore sind für Programme nicht sichtbar.") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [self] in afterScreensAppear(attempts: attempts - 1, next) }
    }

    private func makeCover() {
        let window = CoverWindow.make(frame: screen(physical.id)!.frame)
        let scale = CGFloat(physical.scale), height = CGFloat(physical.height) / scale
        for m in plan.monitors {
            let layer = CALayer()
            // Layers count from the bottom, the layout from the top.
            layer.frame = CGRect(x: CGFloat(m.x) / scale, y: height - CGFloat(m.y + m.height) / scale, width: CGFloat(m.width) / scale, height: CGFloat(m.height) / scale)
            layer.contentsGravity = .resize
            layer.isOpaque = true
            window.contentView!.layer!.addSublayer(layer)
            layers.append(layer)
        }
        pictures = Array(repeating: nil, count: layers.count)
        window.orderFrontRegardless()
        cover = window
    }

    // MARK: - 4: capture

    private func startCapture(attempts: Int) {
        SCShareableContent.getExcludingDesktopWindows(false, onScreenWindowsOnly: false) { content, error in
            DispatchQueue.main.async { [self] in
                let found = ids.compactMap { id in content?.displays.first { $0.displayID == id } }
                if found.count == ids.count { startStreams(found); return }
                if let error = error as? SCStreamError, error.code == .userDeclined { fail(.permission, "Die Freigabe „Bildschirmaufnahme“ fehlt.") }
                guard attempts > 0 else { fail(.capture, "Die virtuellen Monitore können nicht aufgenommen werden. \(error?.localizedDescription ?? "")") }
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [self] in startCapture(attempts: attempts - 1) }
            }
        }
    }

    private func startStreams(_ displays: [SCDisplay]) {
        showMarkers()
        var seen = [Int?](repeating: nil, count: displays.count)
        var finished = false
        let strip = Self.markerHeight * physical.scale

        func finish() {
            guard !finished else { return }
            finished = true
            guard case .assignment(let target) = Marker.match(seen) else { fail(.capture, "macOS hat die Bilder der virtuellen Monitore verwechselt.") }
            for (i, stream) in streams.enumerated() {
                let layer = target[i]
                stream.onFrame = { [weak self] in self?.show($0, on: layer) }
            }
            // Removing the markers changes every display, so every stream delivers a new picture.
            markers.forEach { $0.orderOut(nil) }
            markers.removeAll()
            startSupervision()
            if selfTest { finishSelfTest(seen) } else { emit("ready") }
        }

        for (i, display) in displays.enumerated() {
            let rect = arrangement.virtual[i]
            let stream = CaptureStream(display: display, pixelWidth: rect.width * physical.scale, pixelHeight: rect.height * physical.scale, refreshHz: physical.refreshHz)
            stream.onFrame = { [weak self] picture in
                self?.show(picture, on: i)
                guard seen[i] == nil, let number = Marker.decode(CaptureStream.markerLuminance(picture, stripHeight: strip)) else { return }
                seen[i] = number
                if !seen.contains(where: { $0 == nil }) { finish() }
            }
            stream.onStop = { error in
                if let e = error as? SCStreamError, e.code == .userDeclined { fail(.permission, "Die Freigabe „Bildschirmaufnahme“ fehlt.") }
                // SCStreamError.userStopped: "Stop sharing" in the menu bar of macOS.
                if (error as NSError).code == -3817 { fail(.emergency, "Die Bildschirmaufnahme wurde im macOS-Menü beendet.") }
                fail(.capture, "Die Bildübertragung wurde unterbrochen: \(error.localizedDescription)")
            }
            streams.append(stream)
            stream.start { error in
                if let error { fail(.capture, "Die Bildübertragung konnte nicht gestartet werden: \(error.localizedDescription)") }
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 6) { finish() }
    }

    private func show(_ picture: CVPixelBuffer, on index: Int) {
        guard let surface = CVPixelBufferGetIOSurface(picture)?.takeUnretainedValue() else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layers[index].contents = surface
        CATransaction.commit()
        pictures[index] = picture // keep the surface out of the reuse pool while it is visible
    }

    private func showMarkers() {
        for (i, id) in ids.enumerated() {
            let frame = screen(id)!.frame, height = CGFloat(Self.markerHeight)
            let window = CoverWindow.make(frame: NSRect(x: frame.minX, y: frame.maxY - height, width: frame.width, height: height))
            let cell = frame.width / CGFloat(Marker.cells)
            for (n, white) in Marker.encode(i).enumerated() {
                let layer = CALayer()
                layer.frame = CGRect(x: CGFloat(n) * cell, y: 0, width: cell, height: height)
                layer.backgroundColor = white ? CGColor.white : CGColor.black
                window.contentView!.layer!.addSublayer(layer)
            }
            window.orderFrontRegardless()
            markers.append(window)
        }
    }

    // MARK: - while running

    private func startSupervision() {
        // Keep the mouse out of the covered physical display.
        let cursor = Timer(timeInterval: 1.0 / 120, repeats: true) { [weak self] _ in MainActor.assumeIsolated { self?.guardCursor() } }
        RunLoop.main.add(cursor, forMode: .common)
        let rescue = Timer(timeInterval: 2, repeats: true) { [weak self] _ in MainActor.assumeIsolated { self?.rescueWindows() } }
        RunLoop.main.add(rescue, forMode: .common)
        timers = [cursor, rescue]
        rescueWindows()

        lockObserver = DistributedNotificationCenter.default().addObserver(forName: Notification.Name("com.apple.screenIsLocked"), object: nil, queue: .main) { _ in
            fail(.locked, "Der Bildschirm wurde gesperrt.")
        }
    }

    private func guardCursor() {
        guard let position = CGEvent(source: nil)?.location else { return }
        if CGDisplayBounds(physical.id).contains(position) {
            let main = CGDisplayBounds(mainDisplay)
            CGWarpMouseCursorPosition(lastCursor ?? CGPoint(x: main.midX, y: main.midY))
            CGAssociateMouseAndMouseCursorPosition(1) // otherwise the mouse is frozen for a moment
        } else {
            lastCursor = position
        }
    }

    private func rescueWindows() {
        WindowRescue.run(from: IntRect(CGDisplayBounds(physical.id)), to: IntRect(CGDisplayBounds(mainDisplay)))
    }

    /// Emergency shortcut Control+Option+Shift+F12 (needs no permission).
    private func registerHotKey() {
        var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, _ -> OSStatus in exit(ExitCode.emergency.rawValue) }, 1, &type, nil, nil)
        var reference: EventHotKeyRef?
        RegisterEventHotKey(UInt32(kVK_F12), UInt32(controlKey | optionKey | shiftKey), EventHotKeyID(signature: 0x5353_504C, id: 1), GetApplicationEventTarget(), 0, &reference)
    }

    private func registerDisplayCallback() {
        CGDisplayRegisterReconfigurationCallback({ _, flags, context in
            guard !flags.contains(.beginConfigurationFlag), let context else { return }
            let engine = Unmanaged<Engine>.fromOpaque(context).takeUnretainedValue()
            DispatchQueue.main.async { engine.displaysChanged() }
        }, Unmanaged.passUnretained(self).toOpaque())
    }

    private func displaysChanged() {
        guard !checkPending else { return }
        checkPending = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [self] in
            checkPending = false
            guard CGDisplayIsOnline(physical.id) != 0, let screen = screen(physical.id) else { fail(.displayGone, "Der Bildschirm wurde getrennt oder ausgeschaltet.") }
            guard Displays.hasSize(physical), ids.allSatisfy({ CGDisplayIsActive($0) != 0 }) else {
                fail(.capture, "Die Bildschirmeinstellungen wurden geändert.")
            }
            cover?.setFrame(screen.frame, display: true)
            cover?.orderFrontRegardless()
        }
    }

    // MARK: - self test

    private func finishSelfTest(_ seen: [Int?]) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [self] in
            let ok = pictures.allSatisfy { $0 != nil } && seen.allSatisfy { $0 != nil }
            emit("selftest", message: "displays ok, markers \(seen.map { $0.map(String.init) ?? "-" }), pictures \(pictures.filter { $0 != nil }.count)/\(pictures.count)")
            exit(ok ? ExitCode.ok.rawValue : ExitCode.capture.rawValue)
        }
    }
}
