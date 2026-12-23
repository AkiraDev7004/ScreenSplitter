// swift-tools-version:5.9
import PackageDescription

// EngineCore has no Apple dependencies and is also tested on Linux.
var targets: [Target] = [
    .target(name: "EngineCore"),
    .testTarget(name: "EngineCoreTests", dependencies: ["EngineCore"]),
]
var products: [Product] = []

#if os(macOS)
targets += [
    .target(name: "CVirtualDisplay", linkerSettings: [.linkedFramework("CoreGraphics"), .linkedFramework("Foundation")]),
    .executableTarget(name: "ScreenSplitterEngine", dependencies: ["EngineCore", "CVirtualDisplay"]),
]
products.append(.executable(name: "screensplitter-engine", targets: ["ScreenSplitterEngine"]))
#endif

let package = Package(name: "ScreenSplitterEngine", platforms: [.macOS(.v13)], products: products, targets: targets)
