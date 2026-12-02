import Foundation
import XCTest
@testable import KeySight

/// A fresh temporary folder, removed by `cleanup()`.
final class TempFolder {
    let url: URL

    init(_ prefix: String) {
        url = FileManager.default.temporaryDirectory
            .appendingPathComponent("\(prefix)-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }

    func cleanup() {
        try? FileManager.default.removeItem(at: url)
    }

    @discardableResult
    func write(_ relative: String, _ text: String) -> URL {
        let file = url.appendingPathComponent(relative)
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? Data(text.utf8).write(to: file)
        return file
    }

    func read(_ relative: String) -> String? {
        try? String(contentsOf: url.appendingPathComponent(relative), encoding: .utf8)
    }
}

/// Points KEYSIGHT_CONFIG_DIR at a temp folder (and clears the token/port overrides) for one test,
/// so nothing reads or writes the real ~/.config/keysight.
class IsolatedConfigTestCase: XCTestCase {
    private static let isolatedVars = ["KEYSIGHT_CONFIG_DIR", "KEYSIGHT_MCP_TOKEN", "KEYSIGHT_MCP_PORT", "KEYSIGHT_MCP_URL"]
    private var saved: [String: String?] = [:]
    var configFolder: TempFolder!

    override func setUp() {
        super.setUp()
        let env = ProcessInfo.processInfo.environment
        for name in Self.isolatedVars {
            saved.updateValue(env[name], forKey: name)
            unsetenv(name)
        }
        configFolder = TempFolder("keysight-cfg")
        setenv("KEYSIGHT_CONFIG_DIR", configFolder.url.path, 1)
    }

    override func tearDown() {
        for (name, value) in saved {
            if let value = value { setenv(name, value, 1) } else { unsetenv(name) }
        }
        configFolder.cleanup()
        super.tearDown()
    }
}

enum RepoFiles {
    /// Finds a repository file by walking up from this source file.
    static func find(_ relative: String, file: StaticString = #filePath) -> URL? {
        var dir = URL(fileURLWithPath: "\(file)").deletingLastPathComponent()
        while dir.path != "/" {
            let candidate = dir.appendingPathComponent(relative)
            if FileManager.default.fileExists(atPath: candidate.path) { return candidate }
            dir = dir.deletingLastPathComponent()
        }
        return nil
    }
}

func parseJSONC(_ text: String?) -> Any? {
    guard let text = text else { return nil }
    return try? JSONSerialization.jsonObject(with: Data(JSONCText.strip(text).utf8))
}
