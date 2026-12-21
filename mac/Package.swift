// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "NotchBar",
    platforms: [.macOS(.v14)],
    targets: [
        // Plain logic with no user interface, so it can be tested.
        .target(name: "NotchBarCore"),
        .executableTarget(name: "NotchBar", dependencies: ["NotchBarCore"]),
        .testTarget(name: "NotchBarCoreTests", dependencies: ["NotchBarCore"])
    ]
)
