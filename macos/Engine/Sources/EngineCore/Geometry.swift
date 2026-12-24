// ScreenSplitter engine - display arrangement.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
// macOS arranges displays in points with the origin at the top left corner of
// the main display. A virtual display has exactly the pixel size of its
// rectangle; at scale 2 (Retina) it is half as large in points.

public struct IntRect: Equatable {
    public var x: Int, y: Int, width: Int, height: Int
    public init(x: Int, y: Int, width: Int, height: Int) { self.x = x; self.y = y; self.width = width; self.height = height }
    public var maxX: Int { x + width }
    public var maxY: Int { y + height }
    public func intersects(_ o: IntRect) -> Bool { x < o.maxX && o.x < maxX && y < o.maxY && o.y < maxY }
    public func offset(_ dx: Int, _ dy: Int) -> IntRect { IntRect(x: x + dx, y: y + dy, width: width, height: height) }
}

public struct Arrangement: Equatable {
    /// Positions in points, same order as the monitors of the plan.
    public var virtual: [IntRect]
    /// The physical display, moved out of the way next to the virtual ones.
    public var physical: IntRect
    /// Other physical displays, same order as passed in.
    public var others: [IntRect]
}

public enum Geometry {
    /// Size of a monitor in points. Retina displays need even pixel sizes, so odd ones lose one pixel.
    public static func pointSize(_ m: Plan.Monitor, scale: Int) -> (width: Int, height: Int) { (m.width / scale, m.height / scale) }

    /// - Parameters:
    ///   - physical: current bounds of the display that is split (points)
    ///   - others: current bounds of all other physical displays (points)
    ///   - scale: pixels per point of the physical display (1 or 2)
    public static func arrange(_ monitors: [Plan.Monitor], physical: IntRect, others: [IntRect], scale: Int) -> Arrangement {
        // The virtual monitors take the place of the physical display, so the
        // neighbours of that display stay neighbours.
        var virtual = monitors.map { m -> IntRect in
            let size = pointSize(m, scale: scale)
            return IntRect(x: physical.x + m.x / scale, y: physical.y + m.y / scale, width: size.width, height: size.height)
        }
        let left = virtual.map(\.x).min() ?? physical.x, right = virtual.map(\.maxX).max() ?? physical.maxX
        let top = virtual.map(\.y).min() ?? physical.y, bottom = virtual.map(\.maxY).max() ?? physical.maxY

        // Best place: touching only at a corner. The mouse cannot slip over an edge there.
        // Below the virtual monitors is the last choice, because macOS shows the Dock on
        // the lowest display, where the cover would hide it.
        let w = physical.width, h = physical.height
        let corners = [(right, top - h), (left - w, top - h), (right, bottom), (left - w, bottom)]
        let sides = [(right, top), (left - w, top), (left, top - h), (left, bottom)]
        let candidates = (corners + sides).map { IntRect(x: $0.0, y: $0.1, width: w, height: h) }
        var parked = candidates.first { c in !others.contains { $0.intersects(c) } }
            ?? IntRect(x: left, y: max(bottom, others.map(\.maxY).max() ?? bottom), width: w, height: h)

        // The main display is the one at (0, 0).
        let main = virtual[monitors.firstIndex { $0.isPrimary } ?? 0]
        virtual = virtual.map { $0.offset(-main.x, -main.y) }
        parked = parked.offset(-main.x, -main.y)
        return Arrangement(virtual: virtual, physical: parked, others: others.map { $0.offset(-main.x, -main.y) })
    }

    /// Nearest position inside `area` for a window that was at `window` relative to `source`.
    public static func relocate(window: IntRect, from source: IntRect, to area: IntRect) -> IntRect {
        let width = min(window.width, area.width), height = min(window.height, area.height)
        let x = min(max(area.x + window.x - source.x, area.x), area.maxX - width)
        let y = min(max(area.y + window.y - source.y, area.y), area.maxY - height)
        return IntRect(x: x, y: y, width: width, height: height)
    }
}
