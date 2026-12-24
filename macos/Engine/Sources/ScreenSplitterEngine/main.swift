// ScreenSplitter engine for macOS - command line entry point.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//   screensplitter-engine list                  physical displays as JSON
//   screensplitter-engine permission [--request] exit code 0 if screen recording is allowed, else 3
//   screensplitter-engine locked                exit code 11 while the screen is locked, else 0
//   screensplitter-engine run <layout.json>      activate a layout until stdin is closed
//   screensplitter-engine selftest               split the main display for a moment and report
import AppKit
import CVirtualDisplay
import EngineCore

/// Asks a second process: CoreGraphics caches the display list of a process,
/// so this one must not look at displays before the virtual ones exist.
func displaysFromChild() -> [DisplayInfo] {
    let child = Process(), pipe = Pipe()
    // Not Bundle.main: inside an app bundle that can be the program of the app.
    child.executableURL = URL(fileURLWithPath: CommandLine.arguments[0])
    child.arguments = ["list"]
    child.standardOutput = pipe
    do { try child.run() } catch { return [] }
    let data = pipe.fileHandleForReading.readDataToEndOfFile()
    child.waitUntilExit()
    return (try? JSONDecoder().decode([DisplayInfo].self, from: data)) ?? []
}

/// Right after another layout ended macOS is still restoring the arrangement. Waits until
/// two readings are equal and the main display is back at the origin.
func settledDisplays() -> [DisplayInfo] {
    var previous = displaysFromChild()
    for _ in 0..<12 {
        Thread.sleep(forTimeInterval: 0.4)
        let current = displaysFromChild()
        let main = current.first { $0.primary }
        if current == previous, let main, main.x == 0, main.y == 0 { break }
        previous = current
    }
    return previous
}

@MainActor func start(_ plan: Plan, _ displays: [DisplayInfo], selfTest: Bool) -> Never {
    guard let physical = displays.first(where: { $0.uuid == plan.target.devicePath }) else { fail(.displayGone, "Der Bildschirm des Layouts ist nicht angeschlossen.") }
    guard physical.width == plan.target.width, physical.height == plan.target.height else {
        fail(.failed, "Der Bildschirm hat jetzt \(physical.width) × \(physical.height) Pixel, das Layout ist für \(plan.target.width) × \(plan.target.height). Bitte im Editor neu auswählen.")
    }
    guard SSVirtualDisplayAvailable() else { fail(.failed, "Diese macOS-Version bietet keine virtuellen Monitore.") }

    let engine = Engine(plan: plan, physical: physical, others: displays.filter { $0.id != physical.id }, selfTest: selfTest)
    engine.createDisplays()

    let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiatedAllowingIdleSystemSleep, .latencyCritical], reason: "ScreenSplitter")
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    app.delegate = engine
    withExtendedLifetime((engine, activity)) { app.run() }
    exit(ExitCode.ok.rawValue)
}

let arguments = Array(CommandLine.arguments.dropFirst())
switch arguments.first {
case "list":
    let data = try JSONEncoder().encode(MainActor.assumeIsolated { Displays.physical() })
    print(String(data: data, encoding: .utf8)!)

case "permission":
    if arguments.contains("--request") {
        CGRequestScreenCaptureAccess()
        // Optional: lets the engine move open windows onto the new monitors.
        _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
    }
    exit(CGPreflightScreenCaptureAccess() ? ExitCode.ok.rawValue : ExitCode.permission.rawValue)

case "locked":
    exit(isScreenLocked() ? ExitCode.locked.rawValue : ExitCode.ok.rawValue)

case "run" where arguments.count == 2:
    let plan: Plan
    do { plan = try Plan.load(Data(contentsOf: URL(fileURLWithPath: arguments[1]))) } catch { fail(.failed, "Das Layout ist nicht lesbar: \(error)") }
    // The app closes our stdin when the layout is switched off, when it quits and when it crashes.
    Thread.detachNewThread {
        while readLine() != nil {}
        exit(ExitCode.ok.rawValue)
    }
    let displays = settledDisplays()
    MainActor.assumeIsolated { start(plan, displays, selfTest: false) }

case "selftest":
    let displays = settledDisplays()
    guard let main = displays.first(where: { $0.primary }) ?? displays.first else { fail(.displayGone, "no display") }
    let half = main.width / 4 * 2
    let plan = Plan(target: .init(devicePath: main.uuid, width: main.width, height: main.height), monitors: [
        .init(x: 0, y: 0, width: half, height: main.height, isPrimary: true),
        .init(x: half, y: 0, width: main.width - half, height: main.height, isPrimary: false),
    ])
    MainActor.assumeIsolated { start(plan, displays, selfTest: true) }

default:
    FileHandle.standardError.write(Data("usage: screensplitter-engine list | permission [--request] | locked | run <layout.json> | selftest\n".utf8))
    exit(ExitCode.usage.rawValue)
}
