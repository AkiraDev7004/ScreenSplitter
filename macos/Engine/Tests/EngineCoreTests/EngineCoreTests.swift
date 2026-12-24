import XCTest
@testable import EngineCore

final class EngineCoreTests: XCTestCase {
    private func m(_ x: Int, _ y: Int, _ w: Int, _ h: Int, _ primary: Bool = false) -> Plan.Monitor {
        .init(x: x, y: y, width: w, height: h, isPrimary: primary)
    }

    private var tv: [Plan.Monitor] { [m(0, 0, 2560, 2160, true), m(2560, 0, 1280, 1080), m(2560, 1080, 1280, 1080)] }

    // MARK: plan

    func testReadsLayoutFileWrittenByTheApp() throws {
        let json = """
        {"schemaVersion":1,"name":"TV","target":{"devicePath":"37D8832A","friendlyName":"TV","width":3840,"height":2160,"refreshHz":60},
         "monitors":[{"x":0,"y":0,"width":1920,"height":2160,"isPrimary":true},{"x":1920,"y":0,"width":1920,"height":2160,"isPrimary":false}]}
        """
        let plan = try Plan.load(Data(json.utf8))
        XCTAssertEqual(plan.target.devicePath, "37D8832A")
        XCTAssertEqual(plan.monitors, [m(0, 0, 1920, 2160, true), m(1920, 0, 1920, 2160)])
    }

    func testRejectsMonitorOutsideTheScreen() {
        let json = #"{"target":{"devicePath":"a","width":1920,"height":1080},"monitors":[{"x":1000,"y":0,"width":1000,"height":1080,"isPrimary":true}]}"#
        XCTAssertThrowsError(try Plan.load(Data(json.utf8)))
    }

    // MARK: arrangement

    func testRetinaTvAsOnlyDisplay() {
        let a = Geometry.arrange(tv, physical: IntRect(x: 0, y: 0, width: 1920, height: 1080), others: [], scale: 2)
        XCTAssertEqual(a.virtual, [IntRect(x: 0, y: 0, width: 1280, height: 1080), IntRect(x: 1280, y: 0, width: 640, height: 540), IntRect(x: 1280, y: 540, width: 640, height: 540)])
        XCTAssertEqual(a.physical, IntRect(x: 1920, y: -1080, width: 1920, height: 1080))
    }

    func testPhysicalDisplayIsNotBelowAMonitor() { // the Dock would be hidden there
        let blocked = [IntRect(x: 1920, y: -1080, width: 1920, height: 1080), IntRect(x: -1920, y: -1080, width: 1920, height: 1080), IntRect(x: 1920, y: 0, width: 1920, height: 1080)]
        for n in 0...blocked.count {
            let a = Geometry.arrange(tv, physical: IntRect(x: 0, y: 0, width: 1920, height: 1080), others: Array(blocked.prefix(n)), scale: 2)
            for v in a.virtual { XCTAssertFalse(a.physical.y >= v.maxY && a.physical.x < v.maxX && v.x < a.physical.maxX, "\(n): \(a.physical)") }
        }
    }

    func testNonRetinaKeepsPixelSizes() {
        let a = Geometry.arrange(tv, physical: IntRect(x: 0, y: 0, width: 3840, height: 2160), others: [], scale: 1)
        XCTAssertEqual(a.virtual.map(\.width), [2560, 1280, 1280])
    }

    func testMainDisplayIsAtOrigin() {
        let monitors = [m(0, 0, 1920, 2160), m(1920, 0, 1920, 2160, true)]
        let a = Geometry.arrange(monitors, physical: IntRect(x: 500, y: 300, width: 3840, height: 2160), others: [], scale: 1)
        XCTAssertEqual(a.virtual[1].x, 0)
        XCTAssertEqual(a.virtual[1].y, 0)
        XCTAssertEqual(a.virtual[0].x, -1920)
    }

    func testOtherDisplaysStayNeighboursAndNothingOverlaps() {
        // Second display to the right and a third one directly below the TV.
        let others = [IntRect(x: 1920, y: 0, width: 1440, height: 900), IntRect(x: 0, y: 1080, width: 1920, height: 1080)]
        let a = Geometry.arrange(tv, physical: IntRect(x: 0, y: 0, width: 1920, height: 1080), others: others, scale: 2)
        XCTAssertEqual(a.others, others)
        let all = a.virtual + a.others + [a.physical]
        for i in all.indices { for j in all.indices where j > i { XCTAssertFalse(all[i].intersects(all[j]), "\(all[i]) \(all[j])") } }
    }

    func testWindowIsMovedCompletelyOntoTheMonitor() {
        let source = IntRect(x: 0, y: 1080, width: 1920, height: 1080), area = IntRect(x: 0, y: 0, width: 1280, height: 1080)
        let r = Geometry.relocate(window: IntRect(x: 1000, y: 1900, width: 800, height: 600), from: source, to: area)
        XCTAssertEqual(r, IntRect(x: 480, y: 480, width: 800, height: 600))
        let big = Geometry.relocate(window: IntRect(x: 0, y: 1080, width: 1920, height: 1080), from: source, to: area)
        XCTAssertEqual(big, area)
    }

    // MARK: marker

    func testMarkerSurvivesColourChanges() {
        for i in 0..<16 {
            let cells = Marker.encode(i)
            XCTAssertEqual(cells.count, Marker.cells)
            for (black, white) in [(0, 255), (30, 180), (60, 235)] { XCTAssertEqual(Marker.decode(cells.map { $0 ? white : black }), i) }
        }
    }

    func testMarkerRejectsNormalContent() {
        XCTAssertNil(Marker.decode(Array(repeating: 0, count: 9)))
        XCTAssertNil(Marker.decode(Array(repeating: 255, count: 9)))
        XCTAssertNil(Marker.decode([0, 30, 60, 90, 120, 150, 180, 210, 240]))
    }

    func testEverySingleCellErrorIsDetected() {
        for i in 0..<16 { for c in 0..<Marker.cells {
            var cells = Marker.encode(i); cells[c].toggle()
            XCTAssertNil(Marker.decode(cells.map { $0 ? 255 : 0 }), "\(i)/\(c)")
        } }
    }

    func testStreamMatching() {
        XCTAssertEqual(Marker.match([0, 1, 2]), .assignment([0, 1, 2]))
        XCTAssertEqual(Marker.match([2, 0, 1]), .assignment([2, 0, 1]))
        XCTAssertEqual(Marker.match([nil, nil]), .assignment([0, 1]))
        XCTAssertEqual(Marker.match([1, nil]), .assignment([1, 0]))
        XCTAssertEqual(Marker.match([1, 1]), .confused)
        XCTAssertEqual(Marker.match([0, 7]), .confused)
    }
}
