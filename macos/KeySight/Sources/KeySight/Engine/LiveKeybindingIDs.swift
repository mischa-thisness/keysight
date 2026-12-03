import Foundation

/// Ids of live VS Code / Antigravity keybindings.json entries. The rule is shared with the Windows app and the
/// Python server and pinned by spec/live_keybinding_ids.json: the id names the entry's content (command and when
/// clause, plus the key only when that pair occurs more than once), so editing other lines of the file never
/// moves overrides, pins or trainer cards to a different command.
public enum LiveKeybindingIDs {
    /// One entry that binds a key to a command; `index` is its position in the array.
    public struct Binding: Equatable, Sendable {
        public let index: Int
        public let key: String
        public let command: String
        public let when: String
    }

    /// "vscode" for VS Code, "antigravity" for Antigravity.
    public static func appSlug(appName: String) -> String {
        appName == "VS Code" ? "vscode" : appName.lowercased().replacingOccurrences(of: " ", with: "")
    }

    /// Positional ids written before state schema version 2 (`ide.live.vscode.3`).
    public static func isLegacyID(_ id: String) -> Bool {
        let parts = id.lowercased().split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4, parts[0] == "ide", parts[1] == "live",
              ["antigravity", "code", "vscode"].contains(String(parts[2])) else { return false }
        let n = parts[3]
        return (1...6).contains(n.count) && n.allSatisfy { $0.isASCII && $0.isNumber }
    }

    /// 64-bit FNV-1a of the UTF-8 bytes, as 16 lower-case hex digits.
    public static func fnv1a64Hex(_ text: String) -> String {
        var h: UInt64 = 0xcbf2_9ce4_8422_2325
        for b in text.utf8 {
            h ^= UInt64(b)
            h = h &* 0x0000_0100_0000_01b3
        }
        let hex = String(h, radix: 16)
        return String(repeating: "0", count: max(0, 16 - hex.count)) + hex
    }

    /// Entries of a keybindings.json array that bind a key to a command, in file order. Removals ("-command")
    /// and entries without a string key and command are left out.
    public static func bindings(from array: [Any]) -> [Binding] {
        var out: [Binding] = []
        for (idx, raw) in array.enumerated() {
            guard let entry = raw as? [String: Any],
                  let rawKey = entry["key"] as? String,
                  let rawCmd = entry["command"] as? String else { continue }
            let key = rawKey.trimmingCharacters(in: .whitespacesAndNewlines)
            let cmd = rawCmd.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !key.isEmpty, !cmd.isEmpty, !cmd.hasPrefix("-") else { continue }
            out.append(Binding(index: idx, key: key, command: cmd, when: entry["when"] as? String ?? ""))
        }
        return out
    }

    /// One stable id per binding, in the same order.
    public static func ids(appSlug: String, bindings: [Binding]) -> [String] {
        let bases = bindings.map { $0.command + "\n" + collapseWhitespace($0.when) }
        var counts: [String: Int] = [:]
        for b in bases { counts[b, default: 0] += 1 }
        var seen: [String: Int] = [:]
        var ids: [String] = []
        ids.reserveCapacity(bindings.count)
        for (i, binding) in bindings.enumerated() {
            var material = counts[bases[i]] == 1
                ? bases[i]
                : bases[i] + "\n" + collapseWhitespace(binding.key.lowercased())
            let n = (seen[material] ?? 0) + 1
            seen[material] = n
            if n > 1 { material += "\n\(n)" }
            ids.append("ide.live.\(appSlug).\(fnv1a64Hex(material))")
        }
        return ids
    }

    private static func collapseWhitespace(_ s: String) -> String {
        s.split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
    }

    /// Moves overrides, cards, pins and mastered ids stored under positional ids (state schema version 1) to the
    /// stable ids. `legacyToNew` maps the lower-cased positional ids of the keybindings.json files read now;
    /// positional ids it does not know are left as they are. An entry already stored under the new id is kept.
    /// Returns how many entries moved.
    @discardableResult
    public static func remapLegacyIDs(_ state: inout PersistedState, legacyToNew: [String: String]) -> Int {
        var moved = 0
        func newID(_ id: String) -> String? {
            isLegacyID(id) ? legacyToNew[id.lowercased()] : nil
        }
        for old in Array(state.overrides.keys) {
            guard let nw = newID(old), let v = state.overrides.removeValue(forKey: old) else { continue }
            if state.overrides[nw] == nil { state.overrides[nw] = v }
            moved += 1
        }
        for old in Array(state.cards.keys) {
            guard let nw = newID(old), let v = state.cards.removeValue(forKey: old) else { continue }
            if state.cards[nw] == nil { state.cards[nw] = v }
            moved += 1
        }
        func remapList(_ ids: [String]) -> [String] {
            var out: [String] = []
            for id in ids {
                var mapped = id
                if let nw = newID(id) { mapped = nw; moved += 1 }
                if !out.contains(where: { $0.caseInsensitiveCompare(mapped) == .orderedSame }) { out.append(mapped) }
            }
            return out
        }
        state.pinnedIDs = remapList(state.pinnedIDs)
        state.masteredIDs = remapList(state.masteredIDs)
        return moved
    }
}
