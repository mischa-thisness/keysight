// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "KeySight",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .executable(name: "KeySight", targets: ["KeySight"]),
        .executable(name: "KeySightCLI", targets: ["KeySightCLI"])
    ],
    targets: [
        .executableTarget(
            name: "KeySight",
            path: "Sources/KeySight",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("ApplicationServices"),
                .linkedFramework("Carbon"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("IOKit"),
                .linkedFramework("ServiceManagement")
            ]
        ),
        .executableTarget(
            name: "KeySightCLI",
            path: "Sources/KeySightCLI",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("Foundation")
            ]
        ),
        // Unit tests (XCTest, no third-party packages): `swift test` in macos/KeySight.
        .testTarget(
            name: "KeySightTests",
            dependencies: ["KeySight"],
            path: "Tests/KeySightTests"
        )
    ]
)
