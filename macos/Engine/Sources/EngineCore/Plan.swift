// ScreenSplitter engine - layout file (same JSON as on Windows and Linux).
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
import Foundation

public struct Plan: Decodable, Equatable {
    public struct Target: Decodable, Equatable {
        public var devicePath: String   // display UUID
        public var width: Int
        public var height: Int

        public init(devicePath: String, width: Int, height: Int) { self.devicePath = devicePath; self.width = width; self.height = height }
    }

    public struct Monitor: Decodable, Equatable {
        public var x: Int
        public var y: Int
        public var width: Int
        public var height: Int
        public var isPrimary: Bool

        public init(x: Int, y: Int, width: Int, height: Int, isPrimary: Bool) {
            self.x = x; self.y = y; self.width = width; self.height = height; self.isPrimary = isPrimary
        }
    }

    public var target: Target
    public var monitors: [Monitor]

    public init(target: Target, monitors: [Monitor]) { self.target = target; self.monitors = monitors }

    public static func load(_ data: Data) throws -> Plan {
        let plan = try JSONDecoder().decode(Plan.self, from: data)
        guard (1...16).contains(plan.monitors.count) else { throw PlanError.invalid("1 bis 16 Monitore erwartet") }
        for (i, m) in plan.monitors.enumerated() {
            guard m.width >= 320, m.height >= 320, m.x >= 0, m.y >= 0,
                  m.x + m.width <= plan.target.width, m.y + m.height <= plan.target.height
            else { throw PlanError.invalid("Monitor \(i + 1) liegt außerhalb des Bildschirms") }
        }
        return plan
    }
}

public enum PlanError: Error, Equatable {
    case invalid(String)
}
