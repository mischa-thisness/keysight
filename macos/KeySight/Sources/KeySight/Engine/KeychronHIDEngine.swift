import AppKit
import Foundation
import IOKit.hid

// MARK: - Live Keychron Firmware Snapshot

public struct KeychronFirmwareSnapshot: Codable, Equatable, Sendable {
    public var productName: String
    public var vendorID: Int
    public var productID: Int
    public var viaProtocolVersion: Int
    public var layerCount: Int
    public var macroCount: Int
    public var macroBufferSize: Int
    public var layers: [[[UInt16]]]              // [layer][row][col]
    public var encodersCW: [UInt16]              // [layer]
    public var encodersCCW: [UInt16]             // [layer]
    public var macros: [String]                  // 16 macro strings / encoded sequences
    public var syncedAt: Date

    public var checksum: Int {
        var h = Hasher()
        h.combine(layers)
        h.combine(encodersCW)
        h.combine(encodersCCW)
        h.combine(macros)
        return h.finalize()
    }

    public func keycode(layer: Int, row: Int, col: Int) -> UInt16 {
        guard layer >= 0, layer < layers.count,
              row >= 0, row < layers[layer].count,
              col >= 0, col < layers[layer][row].count else { return 0 }
        return layers[layer][row][col]
    }

    /// Decode either macOS camelCase or Windows PascalCase backup JSON seamlessly.
    public static func decodeCrossPlatform(from data: Data) -> KeychronFirmwareSnapshot? {
        let isoDec = JSONDecoder()
        isoDec.dateDecodingStrategy = .iso8601
        if let direct = try? isoDec.decode(KeychronFirmwareSnapshot.self, from: data) {
            return direct
        }
        // Fallback: accept Windows KeySightWin PascalCase backup format
        guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        func val(_ keys: String...) -> Any? {
            for k in keys {
                if let v = obj[k] { return v }
            }
            return nil
        }
        guard let rawLayers = val("layers", "Layers") as? [[[NSNumber]]], !rawLayers.isEmpty else { return nil }
        let layers: [[[UInt16]]] = rawLayers.map { l in l.map { r in r.map { $0.uint16Value } } }
        let encCW = (val("encodersCW", "EncodersCw", "EncodersCW") as? [NSNumber])?.map { $0.uint16Value } ?? []
        let encCCW = (val("encodersCCW", "EncodersCcw", "EncodersCCW") as? [NSNumber])?.map { $0.uint16Value } ?? []
        let macros = (val("macros", "Macros") as? [String]) ?? []
        let productName = (val("productName", "ProductName") as? String) ?? "Keychron Q12 HE"
        let vendorID = (val("vendorID", "VendorId") as? NSNumber)?.intValue ?? 0x3434
        let productID = (val("productID", "ProductId") as? NSNumber)?.intValue ?? 0x0BC0
        let viaVer = (val("viaProtocolVersion", "ViaProtocolVersion") as? NSNumber)?.intValue ?? 12
        let layerCount = (val("layerCount", "LayerCount") as? NSNumber)?.intValue ?? layers.count
        let macroCount = (val("macroCount", "MacroCount") as? NSNumber)?.intValue ?? max(16, macros.count)
        let macroBufSize = (val("macroBufferSize", "MacroBufferSize") as? NSNumber)?.intValue ?? 512
        let dateStr = (val("syncedAt", "SyncedAtUtc") as? String) ?? ""
        let parsedDate = ISO8601DateFormatter().date(from: dateStr) ?? Date()

        return KeychronFirmwareSnapshot(
            productName: productName,
            vendorID: vendorID,
            productID: productID,
            viaProtocolVersion: viaVer,
            layerCount: layerCount,
            macroCount: macroCount,
            macroBufferSize: macroBufSize,
            layers: layers,
            encodersCW: encCW,
            encodersCCW: encCCW,
            macros: macros,
            syncedAt: parsedDate
        )
    }
}

/// The VIA request/reply channel the snapshot reader and the restore writer use: the IOKit session in the
/// app, a scripted fake in tests.
protocol KeychronHIDTransport: AnyObject {
    var productName: String { get }
    var vendorID: Int { get }
    var productID: Int { get }
    func xfer(_ bytes: [UInt8]) -> [UInt8]?
    func close()
}

/// Native macOS IOKit Raw HID (`0xFF60/0x0061`, VIA v12) bidirectional engine for Keychron Q12 HE
/// (and any VIA-compatible Keychron keyboard). Reads live layers/encoders/macros directly from
/// firmware EEPROM, auto-detects edits made in Keychron Launcher, and flashes remaps directly!
public final class KeychronHIDEngine: @unchecked Sendable {
    public static let keychronVendorID: Int = 0x3434
    public static let q12HEProductID: Int   = 0x0BC0

    private let hidQueue = DispatchQueue(label: "us.thisness.keysight.keychron.hid", qos: .userInitiated)
    private var lastChecksum: Int = 0
    private var hasSyncedOnce: Bool = false

    public var onSnapshotUpdated: ((KeychronFirmwareSnapshot?, Bool /* changedFromPrevious */) -> Void)?

    public init() {}

    public func startLiveSync() {
        // Perform a single one-shot EEPROM sync on launch; avoid background USB HID polling
        // which causes USB controller stalls. Keychron Studio refreshes whenever opened or requested.
        refreshAsync(notifyIfUnchanged: true)
    }

    public func stop() {}

    public func refreshAsync(notifyIfUnchanged: Bool = true, completion: ((KeychronFirmwareSnapshot?) -> Void)? = nil) {
        hidQueue.async { [weak self] in
            guard let self else { return }
            let snap = self.readFullSnapshotSync()
            let newSum = snap?.checksum ?? 0
            let changed = (self.hasSyncedOnce && newSum != self.lastChecksum)
            self.lastChecksum = newSum
            if snap != nil { self.hasSyncedOnce = true }
            if notifyIfUnchanged || changed {
                let cb = self.onSnapshotUpdated
                DispatchQueue.main.async {
                    cb?(snap, changed)
                    completion?(snap)
                }
            } else if let completion {
                DispatchQueue.main.async { completion(snap) }
            }
        }
    }

    // MARK: - Synchronous Full Read (runs on hidQueue)

    public func readFullSnapshotSync() -> KeychronFirmwareSnapshot? {
        guard let session = openRawHIDSession() else { return nil }
        defer { session.close() }
        return Self.readSnapshot(from: session)
    }

    /// Sends one VIA request and retries it once when the reply is missing or shorter than `minReplyLength`.
    static func xferWithRetry(_ transport: KeychronHIDTransport, _ bytes: [UInt8], minReplyLength: Int) -> [UInt8]? {
        for _ in 0..<2 {
            if let rep = transport.xfer(bytes), rep.count >= minReplyLength { return rep }
        }
        return nil
    }

    /// Reads layers, encoders and macros over `transport`. Returns nil when any keymap, encoder or macro
    /// chunk still fails after one retry: a snapshot with zero-filled gaps would look complete and, saved
    /// as a backup and restored later, write KC_NO over real keys.
    static func readSnapshot(from session: KeychronHIDTransport) -> KeychronFirmwareSnapshot? {
        guard let protoReply = session.xfer([0x01]), protoReply.count >= 3 else { return nil }
        let viaVer = Int((UInt16(protoReply[1]) << 8) | UInt16(protoReply[2]))

        let layerRep = session.xfer([0x11])
        let layerCount = (layerRep?.count ?? 0) >= 2 ? Int(layerRep![1]) : 4
        let macroRep = session.xfer([0x0C])
        let macroCount = (macroRep?.count ?? 0) >= 2 ? Int(macroRep![1]) : 16
        let macroBufReply = session.xfer([0x0D])
        let macroBufSize = (macroBufReply?.count ?? 0) >= 3
            ? Int((UInt16(macroBufReply![1]) << 8) | UInt16(macroBufReply![2]))
            : 512

        let rows = QMKKeycodeCodec.matrixRows
        let cols = QMKKeycodeCodec.matrixCols
        let bytesPerLayer = rows * cols * 2
        let clampedLayers = min(8, max(1, layerCount))
        let totalMatrixBytes = clampedLayers * bytesPerLayer

        // Bulk read ALL layers in 28-byte chunks via VIA 0x12 (id_dynamic_keymap_get_buffer)
        var rawMatrix: [UInt8] = []
        rawMatrix.reserveCapacity(totalMatrixBytes)
        var off = 0
        while off < totalMatrixBytes {
            let chunk = min(28, totalMatrixBytes - off)
            guard let rep = xferWithRetry(session, [0x12, UInt8((off >> 8) & 0xFF), UInt8(off & 0xFF), UInt8(chunk)],
                                          minReplyLength: 4 + chunk) else {
                return nil
            }
            rawMatrix.append(contentsOf: rep[4..<(4 + chunk)])
            off += chunk
        }

        var layers: [[[UInt16]]] = []
        for l in 0..<clampedLayers {
            var layerGrid: [[UInt16]] = []
            for r in 0..<rows {
                var rowArr: [UInt16] = []
                for c in 0..<cols {
                    let byteIdx = (l * bytesPerLayer) + ((r * cols + c) * 2)
                    if byteIdx + 1 < rawMatrix.count {
                        let kc = (UInt16(rawMatrix[byteIdx]) << 8) | UInt16(rawMatrix[byteIdx + 1])
                        rowArr.append(kc)
                    } else {
                        rowArr.append(0)
                    }
                }
                layerGrid.append(rowArr)
            }
            layers.append(layerGrid)
        }

        // Read Rotary Encoder 0 CW & CCW for every layer
        var encCW: [UInt16] = []
        var encCCW: [UInt16] = []
        for l in 0..<clampedLayers {
            guard let cwRep = xferWithRetry(session, [0x14, UInt8(l), 0, 1], minReplyLength: 6),
                  let ccwRep = xferWithRetry(session, [0x14, UInt8(l), 0, 0], minReplyLength: 6) else {
                return nil
            }
            encCW.append((UInt16(cwRep[4]) << 8) | UInt16(cwRep[5]))
            encCCW.append((UInt16(ccwRep[4]) << 8) | UInt16(ccwRep[5]))
        }

        // Read full Macro EEPROM buffer (capped at 4096B safety bound)
        let readMacroBytes = min(max(0, macroBufSize), 4096)
        var rawMacros: [UInt8] = []
        rawMacros.reserveCapacity(readMacroBytes)
        var mOff = 0
        while mOff < readMacroBytes {
            let chunk = min(28, readMacroBytes - mOff)
            guard let rep = xferWithRetry(session, [0x0E, UInt8((mOff >> 8) & 0xFF), UInt8(mOff & 0xFF), UInt8(chunk)],
                                          minReplyLength: 4 + chunk) else {
                return nil
            }
            rawMacros.append(contentsOf: rep[4..<(4 + chunk)])
            mOff += chunk
        }

        let macroStrings = decodeMacroBuffer(rawMacros, count: min(16, max(1, macroCount)))

        return KeychronFirmwareSnapshot(
            productName: session.productName,
            vendorID: session.vendorID,
            productID: session.productID,
            viaProtocolVersion: viaVer,
            layerCount: clampedLayers,
            macroCount: min(16, max(1, macroCount)),
            macroBufferSize: macroBufSize,
            layers: layers,
            encodersCW: encCW,
            encodersCCW: encCCW,
            macros: macroStrings,
            syncedAt: Date()
        )
    }

    // MARK: - Direct Firmware EEPROM Writes (Safe + Read-Back Verified!)

    public func writeKeycode(
        layer: Int, row: Int, col: Int, keycode: UInt16,
        completion: @escaping (Result<KeychronFirmwareSnapshot, Error>) -> Void
    ) {
        hidQueue.async { [weak self] in
            guard let self else { return }

            // Safety backup before writing (first write of the session, then at most every 15 minutes)
            guard self.ensurePreWriteBackup() else {
                DispatchQueue.main.async { completion(.failure(HIDError.backupFailed)) }
                return
            }

            guard let session = self.openRawHIDSession() else {
                DispatchQueue.main.async { completion(.failure(HIDError.deviceNotConnected)) }
                return
            }

            let hi = UInt8((keycode >> 8) & 0xFF)
            let lo = UInt8(keycode & 0xFF)
            guard session.xfer([0x05, UInt8(layer), UInt8(row), UInt8(col), hi, lo]) != nil else {
                session.close()
                DispatchQueue.main.async { completion(.failure(HIDError.writeFailed)) }
                return
            }

            // Read back single keycode to verify EEPROM write succeeded
            let verify = session.xfer([0x04, UInt8(layer), UInt8(row), UInt8(col)])
            session.close()
            let verifiedKC = (verify?.count ?? 0) >= 6 ? ((UInt16(verify![4]) << 8) | UInt16(verify![5])) : 0xFFFF
            guard verifiedKC == keycode else {
                DispatchQueue.main.async { completion(.failure(HIDError.verificationMismatch(expected: keycode, actual: verifiedKC))) }
                return
            }

            if let updated = self.readFullSnapshotSync() {
                self.lastChecksum = updated.checksum
                self.hasSyncedOnce = true
                let cb = self.onSnapshotUpdated
                DispatchQueue.main.async {
                    cb?(updated, true)
                    completion(.success(updated))
                }
            } else {
                DispatchQueue.main.async { completion(.failure(HIDError.readBackFailed)) }
            }
        }
    }

    public func writeEncoder(
        layer: Int, clockwise: Bool, keycode: UInt16,
        completion: @escaping (Result<KeychronFirmwareSnapshot, Error>) -> Void
    ) {
        hidQueue.async { [weak self] in
            guard let self else { return }

            // Safety backup before writing (first write of the session, then at most every 15 minutes)
            guard self.ensurePreWriteBackup() else {
                DispatchQueue.main.async { completion(.failure(HIDError.backupFailed)) }
                return
            }

            guard let session = self.openRawHIDSession() else {
                DispatchQueue.main.async { completion(.failure(HIDError.deviceNotConnected)) }
                return
            }
            let hi = UInt8((keycode >> 8) & 0xFF)
            let lo = UInt8(keycode & 0xFF)
            let dir: UInt8 = clockwise ? 1 : 0
            guard session.xfer([0x15, UInt8(layer), 0, dir, hi, lo]) != nil else {
                session.close()
                DispatchQueue.main.async { completion(.failure(HIDError.writeFailed)) }
                return
            }
            // Verify encoder write via VIA 0x14 readback
            let verify = session.xfer([0x14, UInt8(layer), 0, dir])
            session.close()
            if let v = verify, v.count >= 6 {
                let actual = (UInt16(v[4]) << 8) | UInt16(v[5])
                if actual != keycode {
                    DispatchQueue.main.async { completion(.failure(HIDError.verificationMismatch(expected: keycode, actual: actual))) }
                    return
                }
            }

            if let updated = self.readFullSnapshotSync() {
                self.lastChecksum = updated.checksum
                self.hasSyncedOnce = true
                let cb = self.onSnapshotUpdated
                DispatchQueue.main.async {
                    cb?(updated, true)
                    completion(.success(updated))
                }
            } else {
                DispatchQueue.main.async { completion(.failure(HIDError.readBackFailed)) }
            }
        }
    }

    public func writeMacros(
        _ macros: [String],
        completion: @escaping (Result<KeychronFirmwareSnapshot, Error>) -> Void
    ) {
        hidQueue.async { [weak self] in
            guard let self else { return }

            // Safety backup before writing (first write of the session, then at most every 15 minutes)
            guard self.ensurePreWriteBackup() else {
                DispatchQueue.main.async { completion(.failure(HIDError.backupFailed)) }
                return
            }

            guard let session = self.openRawHIDSession() else {
                DispatchQueue.main.async { completion(.failure(HIDError.deviceNotConnected)) }
                return
            }
            guard Self.writeMacros(macros, to: session) else {
                session.close()
                DispatchQueue.main.async { completion(.failure(HIDError.macroBufferOverflow)) }
                return
            }
            session.close()

            if let updated = self.readFullSnapshotSync() {
                self.lastChecksum = updated.checksum
                self.hasSyncedOnce = true
                let cb = self.onSnapshotUpdated
                DispatchQueue.main.async {
                    cb?(updated, true)
                    completion(.success(updated))
                }
            } else {
                DispatchQueue.main.async { completion(.failure(HIDError.readBackFailed)) }
            }
        }
    }

    static func writeMacros(_ macros: [String], to session: KeychronHIDTransport) -> Bool {
        let bufSizeRep = session.xfer([0x0D])
        let maxBytes = (bufSizeRep?.count ?? 0) >= 3
            ? Int((UInt16(bufSizeRep![1]) << 8) | UInt16(bufSizeRep![2]))
            : 512

        var payload: [UInt8] = []
        for m in macros.prefix(16) {
            payload.append(contentsOf: Array(m.utf8))
            payload.append(0x00)
        }
        guard payload.count <= maxBytes else { return false }

        // Pad up to 28 trailing zero bytes cleanly (hoisted target avoids mutating loop bound!)
        let padTarget = min(maxBytes, payload.count + 28)
        while payload.count < padTarget {
            payload.append(0x00)
        }

        var off = 0
        while off < payload.count {
            let chunk = min(28, payload.count - off)
            var pkt: [UInt8] = [0x0F, UInt8((off >> 8) & 0xFF), UInt8(off & 0xFF), UInt8(chunk)]
            pkt.append(contentsOf: payload[off..<(off + chunk)])
            guard session.xfer(pkt) != nil else { return false }
            off += chunk
        }
        return true
    }

    // MARK: - Backup & Restore Full Firmware Snapshot

    /// One folder for Keychron Studio backups and agent `export_profile` files: `~/.config/keysight/keychron-backups`
    /// (or `KEYSIGHT_CONFIG_DIR`), the same on macOS, Windows and the Python server.
    public var backupsDirectory: URL { KeySightSharedConfig.keychronBackupsDir }

    /// Where Keychron Studio saved backups before they moved to `backupsDirectory`. Still listed (never written)
    /// so older backups stay restorable.
    public var legacyBackupsDirectory: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/KeySight/keychron-backups")
    }

    /// Writes a firmware backup readable only by the user (folder 0700, file 0600), because macros often hold
    /// typed secrets. With `keychron_backup_macros: false` in config.json the macro text is left out; restoring
    /// such a backup then keeps the macros already on the keyboard. Named `q12he_<timestamp>_<label>.json`.
    @discardableResult
    public func saveBackup(_ snapshot: KeychronFirmwareSnapshot, label: String = "manual") -> URL? {
        let fm = FileManager.default
        KeySightSharedConfig.ensurePrivateDirectory(backupsDirectory)
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.dateFormat = "yyyy-MM-dd_HH-mm-ss"
        let url = backupsDirectory.appendingPathComponent("q12he_\(fmt.string(from: Date()))_\(label).json")
        var toSave = snapshot
        if !Self.backupIncludesMacros() { toSave.macros = [] }
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        enc.dateEncodingStrategy = .iso8601
        guard let data = try? enc.encode(toSave) else { return nil }
        do {
            try data.write(to: url, options: .atomic)
        } catch {
            return nil
        }
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        return url
    }

    /// `keychron_backup_macros` from config.json (default true). Any value but a literal true leaves macros out.
    public static func backupIncludesMacros() -> Bool {
        KeySightSharedConfig.strictBool(KeySightSharedConfig.loadConfig()["keychron_backup_macros"]) == true
    }

    public func restoreBackup(from url: URL, completion: @escaping (Result<KeychronFirmwareSnapshot, Error>) -> Void) {
        hidQueue.async { [weak self] in
            guard let self else { return }
            guard let data = try? Data(contentsOf: url),
                  let snap = KeychronFirmwareSnapshot.decodeCrossPlatform(from: data) else {
                DispatchQueue.main.async { completion(.failure(HIDError.invalidBackupFile)) }
                return
            }

            // Safety: read the current firmware completely and save it before overwriting anything. Without a
            // complete read there is neither a safety backup nor a device to check the file against, so stop.
            guard let current = self.readFullSnapshotSync() else {
                DispatchQueue.main.async { completion(.failure(HIDError.restoreRefused(
                    "The keyboard's current firmware could not be read completely, so no pre-restore backup was taken. Nothing was written."))) }
                return
            }
            if let problem = Self.restoreProblem(snap, device: current) {
                DispatchQueue.main.async { completion(.failure(HIDError.restoreRefused(problem + " Nothing was written."))) }
                return
            }
            guard let preRestoreURL = self.saveBackup(current, label: "pre_restore") else {
                DispatchQueue.main.async { completion(.failure(HIDError.restoreRefused(
                    "The pre-restore backup could not be saved. Nothing was written."))) }
                return
            }

            switch Self.restoreWithRollback(target: snap, current: current, open: { self.openRawHIDSession() }) {
            case .restored:
                break
            case .notConnected:
                DispatchQueue.main.async { completion(.failure(HIDError.deviceNotConnected)) }
                return
            case .failedRolledBack(let step):
                DispatchQueue.main.async { completion(.failure(HIDError.restoreFailed(
                    "\(step) The keyboard was rolled back to its firmware from before the restore."))) }
                return
            case .failedRollbackFailed(let step):
                DispatchQueue.main.async { completion(.failure(HIDError.restoreFailed(
                    "\(step) Rolling back also failed, so the keyboard may be partly written: restore \(preRestoreURL.lastPathComponent) in Keychron Studio."))) }
                return
            }

            if let updated = self.readFullSnapshotSync() {
                self.lastChecksum = updated.checksum
                self.hasSyncedOnce = true
                let cb = self.onSnapshotUpdated
                DispatchQueue.main.async {
                    cb?(updated, true)
                    completion(.success(updated))
                }
            } else {
                DispatchQueue.main.async { completion(.failure(HIDError.readBackFailed)) }
            }
        }
    }

    /// Why `snap` must not be written to the keyboard described by `device` (a complete read of the connected
    /// keyboard), or nil when it fits: the same keyboard model, no more layers than the keyboard has, every
    /// layer exactly matrixRows x matrixCols, one CW and one CCW knob code per layer at most, and macros that
    /// fit the keyboard's macro buffer. A jagged layer would shift every following key in the 0x13 stream.
    static func restoreProblem(_ snap: KeychronFirmwareSnapshot, device: KeychronFirmwareSnapshot) -> String? {
        let rows = QMKKeycodeCodec.matrixRows
        let cols = QMKKeycodeCodec.matrixCols
        func hex(_ v: Int) -> String { "0x" + String(v, radix: 16, uppercase: true) }
        if snap.vendorID != device.vendorID || snap.productID != device.productID {
            return "The backup is for a different keyboard (VID \(hex(snap.vendorID)) / PID \(hex(snap.productID)); connected: VID \(hex(device.vendorID)) / PID \(hex(device.productID)))."
        }
        if snap.layers.isEmpty { return "The backup has no layers." }
        if snap.layers.count > device.layerCount {
            return "The backup has \(snap.layers.count) layers but the keyboard has \(device.layerCount)."
        }
        for (l, layer) in snap.layers.enumerated() {
            guard layer.count == rows else { return "Layer \(l) of the backup has \(layer.count) rows; the keyboard has \(rows)." }
            for (r, row) in layer.enumerated() where row.count != cols {
                return "Layer \(l), row \(r) of the backup has \(row.count) keys; the keyboard has \(cols)."
            }
        }
        if snap.encodersCW.count != snap.encodersCCW.count || snap.encodersCW.count > snap.layers.count {
            return "The backup's knob codes (\(snap.encodersCW.count) CW, \(snap.encodersCCW.count) CCW) do not match its \(snap.layers.count) layers."
        }
        if snap.macros.count > 16 { return "The backup has \(snap.macros.count) macros; the keyboard has 16 slots." }
        let macroBytes = snap.macros.reduce(0) { $0 + $1.utf8.count + 1 }
        if !snap.macros.isEmpty && macroBytes > device.macroBufferSize {
            return "The backup's macros need \(macroBytes) bytes; the keyboard's macro buffer holds \(device.macroBufferSize)."
        }
        return nil
    }

    /// Streams a snapshot's keymap (VIA 0x13 from offset 0), knob codes (0x15) and, when it has any, macros
    /// (0x0F). Returns nil on success, otherwise the step that failed.
    static func writeSnapshot(_ snap: KeychronFirmwareSnapshot, to session: KeychronHIDTransport) -> String? {
        var bytes: [UInt8] = []
        for layer in snap.layers {
            for row in layer {
                for kc in row {
                    bytes.append(UInt8((kc >> 8) & 0xFF))
                    bytes.append(UInt8(kc & 0xFF))
                }
            }
        }
        var off = 0
        while off < bytes.count {
            let chunk = min(28, bytes.count - off)
            var pkt: [UInt8] = [0x13, UInt8((off >> 8) & 0xFF), UInt8(off & 0xFF), UInt8(chunk)]
            pkt.append(contentsOf: bytes[off..<(off + chunk)])
            guard session.xfer(pkt) != nil else { return "The keymap write failed at byte \(off)." }
            off += chunk
        }
        for l in 0..<min(snap.encodersCW.count, snap.encodersCCW.count) {
            let cw = snap.encodersCW[l]
            let ccw = snap.encodersCCW[l]
            guard session.xfer([0x15, UInt8(l), 0, 1, UInt8((cw >> 8) & 0xFF), UInt8(cw & 0xFF)]) != nil,
                  session.xfer([0x15, UInt8(l), 0, 0, UInt8((ccw >> 8) & 0xFF), UInt8(ccw & 0xFF)]) != nil else {
                return "The knob write failed on layer \(l)."
            }
        }
        if !snap.macros.isEmpty && !writeMacros(snap.macros, to: session) {
            return "The macro write failed."
        }
        return nil
    }

    enum RestoreOutcome: Equatable {
        case restored
        case notConnected
        case failedRolledBack(String)
        case failedRollbackFailed(String)
    }

    /// Writes `target`; if any step fails, writes `current` (the complete pre-restore read) back in a fresh
    /// session so a failed restore does not leave the keyboard half old, half new.
    static func restoreWithRollback(target: KeychronFirmwareSnapshot, current: KeychronFirmwareSnapshot,
                                    open: () -> KeychronHIDTransport?) -> RestoreOutcome {
        guard let session = open() else { return .notConnected }
        let failure = writeSnapshot(target, to: session)
        session.close()
        guard let step = failure else { return .restored }
        guard let again = open() else { return .failedRollbackFailed(step) }
        let rollbackFailure = writeSnapshot(current, to: again)
        again.close()
        return rollbackFailure == nil ? .failedRolledBack(step) : .failedRollbackFailed(step)
    }

    /// Firmware backups (`q12he_*.json`) and agent exports (`keychron_profile_*.json`) from `backupsDirectory`
    /// and the legacy folder, newest first.
    public func listBackups() -> [URL] {
        Self.sortedBackups(in: [backupsDirectory, legacyBackupsDirectory])
    }

    static func sortedBackups(in folders: [URL]) -> [URL] {
        let fm = FileManager.default
        var seen = Set<String>()
        var found: [(url: URL, key: String)] = []
        for folder in folders {
            guard let urls = try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.contentModificationDateKey]) else { continue }
            for url in urls where url.pathExtension.lowercased() == "json" {
                let name = url.lastPathComponent
                guard name.hasPrefix("q12he_") || name.hasPrefix("keychron_profile_") else { continue }
                guard seen.insert(url.standardizedFileURL.path).inserted else { continue }
                let modified = (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast
                found.append((url: url, key: backupSortKey(fileName: name, modified: modified)))
            }
        }
        return found.sorted { $0.key != $1.key ? $0.key > $1.key : $0.url.lastPathComponent > $1.url.lastPathComponent }.map { $0.url }
    }

    /// The `yyyy-MM-dd_HH-mm-ss` stamp in a backup's name wherever it sits (`q12he_<stamp>_<label>`, the older
    /// `q12he_<label>_<stamp>`, `keychron_profile_<stamp>`), else the file's modification time in that format,
    /// so backups sort by when they were taken rather than by label.
    static func backupSortKey(fileName: String, modified: Date) -> String {
        if let r = fileName.range(of: #"\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}"#, options: .regularExpression) {
            return String(fileName[r])
        }
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.dateFormat = "yyyy-MM-dd_HH-mm-ss"
        return fmt.string(from: modified)
    }

    /// How long a pre-write backup covers further writes in the same app session.
    static let preWriteBackupInterval: TimeInterval = 15 * 60
    private var lastPreWriteBackupAt: Date?

    /// Saves a `pre_write` backup before the first write of each app session and again once the last one is
    /// older than `preWriteBackupInterval`. Returns false (and the write must not happen) when the keyboard
    /// could not be read completely or the backup could not be saved. Runs on hidQueue.
    private func ensurePreWriteBackup() -> Bool {
        if let last = lastPreWriteBackupAt, Date().timeIntervalSince(last) < Self.preWriteBackupInterval { return true }
        guard let snap = readFullSnapshotSync(), saveBackup(snap, label: "pre_write") != nil else { return false }
        lastPreWriteBackupAt = Date()
        return true
    }

    // MARK: - Generate Live KeySight ShortcutItems from Hardware Firmware

    public static func buildFirmwareShortcuts(from snap: KeychronFirmwareSnapshot) -> [ShortcutItem] {
        var out: [ShortcutItem] = []

        // 1. Rotary Encoder bindings (Mac Base L0 & Mac Fn L1)
        if !snap.encodersCW.isEmpty && !snap.encodersCCW.isEmpty {
            let cw0 = QMKKeycodeCodec.decode(snap.encodersCW[0])
            let ccw0 = QMKKeycodeCodec.decode(snap.encodersCCW[0])
            let click0 = QMKKeycodeCodec.decode(snap.keycode(layer: 0, row: 0, col: 0))
            out.append(ShortcutItem(
                id: "kc.live.encoder.l0",
                appID: "layer.keychron",
                appName: snap.productName,
                category: "Rotary Knob (Live EEPROM)",
                title: "Rotary Knob: \(ccw0.shortLabel) / \(cw0.shortLabel) / Click: \(click0.shortLabel)",
                description: "Live from \(snap.productName) Layer 0: Turn CCW = \(ccw0.fullName), Turn CW = \(cw0.fullName), Press = \(click0.fullName).",
                tokens: ["Knob", ccw0.shortLabel, "/", cw0.shortLabel],
                source: .keychron,
                essential: true,
                isGlobal: true,
                keywords: ["keychron", "knob", "encoder", "rotary", "volume", "mute", "firmware"]
            ))
        }
        if snap.encodersCW.count > 1 && snap.encodersCCW.count > 1 {
            let cw1 = QMKKeycodeCodec.decode(snap.encodersCW[1])
            let ccw1 = QMKKeycodeCodec.decode(snap.encodersCCW[1])
            let click1 = QMKKeycodeCodec.decode(snap.keycode(layer: 1, row: 0, col: 0))
            out.append(ShortcutItem(
                id: "kc.live.encoder.l1",
                appID: "layer.keychron",
                appName: snap.productName,
                category: "Rotary Knob (Live EEPROM)",
                title: "Fn + Rotary Knob: \(ccw1.shortLabel) / \(cw1.shortLabel) / Click: \(click1.shortLabel)",
                description: "Live from \(snap.productName) Layer 1 (Mac Fn): CCW = \(ccw1.fullName), CW = \(cw1.fullName), Press = \(click1.fullName).",
                tokens: ["Fn", "Knob", ccw1.shortLabel, "/", cw1.shortLabel],
                source: .keychron,
                isGlobal: true,
                keywords: ["keychron", "knob", "fn", "rgb", "brightness"]
            ))
        }

        // 2. Scan ALL keys on Mac Base (L0), Mac Fn (L1), and Custom Layers (L4..L7)
        for phys in QMKKeycodeCodec.q12HELayout {
            let code0 = snap.keycode(layer: 0, row: phys.row, col: phys.col)
            let dec0 = QMKKeycodeCodec.decode(code0)

            // Report ANY key remapped from factory default, ANY macro/chord key, AND the dedicated F13-F15 macro keys!
            let isMacroRow = (phys.row == 0 && (1...3).contains(phys.col))
            let isRemappedFromFactory = (phys.factoryMacCode != 0 && code0 != phys.factoryMacCode)

            if isRemappedFromFactory || dec0.isCustomShortcutChord || isMacroRow {
                let title = isRemappedFromFactory
                    ? "Physical [\(phys.physicalLegend)] → \(dec0.fullName) (Remapped)"
                    : "Physical [\(phys.physicalLegend)] → \(dec0.fullName)"
                let desc = isRemappedFromFactory
                    ? "Remapped in \(snap.productName) Layer 0 firmware (factory was \(QMKKeycodeCodec.decode(phys.factoryMacCode).shortLabel)). \(dec0.description)"
                    : "Live \(snap.productName) Layer 0 firmware binding on top-left key [\(phys.physicalLegend)]. \(dec0.description)"

                out.append(ShortcutItem(
                    id: "kc.live.l0.r\(phys.row)c\(phys.col)",
                    appID: "layer.keychron",
                    appName: snap.productName,
                    category: isRemappedFromFactory ? "Custom Remapped Hardware Keys" : "Dedicated Macro & Top Keys",
                    title: title,
                    description: desc,
                    tokens: dec0.tokens.isEmpty ? [dec0.shortLabel] : dec0.tokens,
                    source: .keychron,
                    essential: isRemappedFromFactory || dec0.isCustomShortcutChord,
                    isGlobal: true,
                    keywords: ["keychron", "q12", "firmware", phys.physicalLegend.lowercased(), dec0.fullName.lowercased()]
                ))
            }

            // Layer 1 (Mac Fn) interesting bindings (wireless, RGB, battery, custom shortcuts)
            if snap.layers.count > 1 {
                let code1 = snap.keycode(layer: 1, row: phys.row, col: phys.col)
                if code1 != 0x0000 && code1 != 0x0001 {
                    let dec1 = QMKKeycodeCodec.decode(code1)
                    if dec1.category == "Keychron" || dec1.category == "Shortcut Chord" || dec1.category == "Macro" || (phys.row == 0 && phys.col == 18) {
                        out.append(ShortcutItem(
                            id: "kc.live.l1.r\(phys.row)c\(phys.col)",
                            appID: "layer.keychron",
                            appName: snap.productName,
                            category: "Mac Fn Layer (Layer 1)",
                            title: "Fn + \(phys.physicalLegend) → \(dec1.fullName)",
                            description: dec1.description,
                            tokens: ["Fn", phys.physicalLegend],
                            source: .keychron,
                            isGlobal: true,
                            keywords: ["keychron", "fn", phys.physicalLegend.lowercased(), dec1.fullName.lowercased()]
                        ))
                    }
                }
            }

            // Custom Layers (L4..L7): surface any assigned non-transparent custom chords/macros
            if snap.layers.count > 4 {
                for l in 4..<snap.layers.count {
                    let codeL = snap.keycode(layer: l, row: phys.row, col: phys.col)
                    guard codeL != 0x0000 && codeL != 0x0001 else { continue }
                    let decL = QMKKeycodeCodec.decode(codeL)
                    if decL.isCustomShortcutChord || decL.category == "Macro" || decL.category == "Keychron" {
                        out.append(ShortcutItem(
                            id: "kc.live.l\(l).r\(phys.row)c\(phys.col)",
                            appID: "layer.keychron",
                            appName: snap.productName,
                            category: "Custom Layer \(l)",
                            title: "L\(l) [\(phys.physicalLegend)] → \(decL.fullName)",
                            description: "Live \(snap.productName) Custom Layer \(l) binding on [\(phys.physicalLegend)]. \(decL.description)",
                            tokens: decL.tokens.isEmpty ? [decL.shortLabel] : decL.tokens,
                            source: .keychron,
                            isGlobal: true,
                            keywords: ["keychron", "layer \(l)", phys.physicalLegend.lowercased(), decL.fullName.lowercased()]
                        ))
                    }
                }
            }
        }

        // 3. Active Macros (M0..M15). Macro text often holds typed secrets (passwords, PINs), so the catalog (and
        // every API that serves or searches it) only says that a macro exists and how long it is.
        for (idx, text) in snap.macros.enumerated() where !text.isEmpty {
            out.append(ShortcutItem(
                id: "kc.live.macro.m\(idx)",
                appID: "layer.keychron",
                appName: snap.productName,
                category: "Hardware Macros (EEPROM)",
                title: "Firmware Macro M\(idx)",
                description: Self.macroSummary(productName: snap.productName, index: idx, macro: text),
                tokens: ["M\(idx)"],
                source: .keychron,
                isGlobal: true,
                keywords: ["keychron", "macro", "m\(idx)"]
            ))
        }

        return out
    }

    // MARK: - Low-Level IOKit Raw HID Session (Pinned Buffer + Safe Unregister)

    private final class RawHIDSession: KeychronHIDTransport {
        let mgr: IOHIDManager
        let dev: IOHIDDevice
        let productName: String
        let vendorID: Int
        let productID: Int
        private let inBufPtr: UnsafeMutablePointer<UInt8>
        private var reply: [UInt8]? = nil
        private var isClosed: Bool = false

        init?(mgr: IOHIDManager, dev: IOHIDDevice) {
            guard IOHIDDeviceOpen(dev, IOOptionBits(kIOHIDOptionsTypeNone)) == kIOReturnSuccess else {
                return nil
            }
            self.mgr = mgr
            self.dev = dev
            self.productName = (IOHIDDeviceGetProperty(dev, kIOHIDProductKey as CFString) as? String) ?? "Keychron Q12 HE"
            self.vendorID = (IOHIDDeviceGetProperty(dev, kIOHIDVendorIDKey as CFString) as? Int) ?? 0x3434
            self.productID = (IOHIDDeviceGetProperty(dev, kIOHIDProductIDKey as CFString) as? Int) ?? 0x0BC0
            self.inBufPtr = UnsafeMutablePointer<UInt8>.allocate(capacity: 32)
            self.inBufPtr.initialize(repeating: 0, count: 32)

            IOHIDDeviceScheduleWithRunLoop(dev, CFRunLoopGetCurrent(), CFRunLoopMode.defaultMode.rawValue)
            let ptr = Unmanaged.passUnretained(self).toOpaque()
            IOHIDDeviceRegisterInputReportCallback(dev, inBufPtr, 32, { ctx, _, _, _, _, report, len in
                guard let ctx else { return }
                let s = Unmanaged<RawHIDSession>.fromOpaque(ctx).takeUnretainedValue()
                s.reply = Array(UnsafeBufferPointer(start: report, count: min(len, 32)))
                CFRunLoopStop(CFRunLoopGetCurrent())
            }, ptr)
        }

        deinit {
            closeDeviceOnly()
            inBufPtr.deinitialize(count: 32)
            inBufPtr.deallocate()
        }

        func xfer(_ bytes: [UInt8]) -> [UInt8]? {
            guard !isClosed, let cmd = bytes.first else { return nil }
            var pkt = [UInt8](repeating: 0, count: 32)
            for (i, b) in bytes.prefix(32).enumerated() { pkt[i] = b }
            reply = nil
            let rc = IOHIDDeviceSetReport(dev, kIOHIDReportTypeOutput, 0, pkt, 32)
            guard rc == kIOReturnSuccess else { return nil }

            // Wait up to 2 short windows in case one stale report precedes our command's reply
            for _ in 0..<2 {
                reply = nil
                CFRunLoopRunInMode(.defaultMode, 0.22, false)
                guard let rep = reply, !rep.isEmpty else { return nil }
                if rep[0] == 0xFF { return nil } // VIA id_unhandled
                if rep[0] == cmd { return rep }
            }
            return nil
        }

        func closeDeviceOnly() {
            guard !isClosed else { return }
            isClosed = true
            IOHIDDeviceRegisterInputReportCallback(dev, inBufPtr, 32, nil, nil)
            IOHIDDeviceUnscheduleFromRunLoop(dev, CFRunLoopGetCurrent(), CFRunLoopMode.defaultMode.rawValue)
            IOHIDDeviceClose(dev, IOOptionBits(kIOHIDOptionsTypeNone))
        }

        func close() {
            closeDeviceOnly()
            IOHIDManagerClose(mgr, IOOptionBits(kIOHIDOptionsTypeNone))
        }
    }

    private func openRawHIDSession() -> RawHIDSession? {
        let mgr = IOHIDManagerCreate(kCFAllocatorDefault, IOOptionBits(kIOHIDOptionsTypeNone))
        let match: [String: Any] = [
            kIOHIDVendorIDKey as String: Self.keychronVendorID,
            kIOHIDProductIDKey as String: Self.q12HEProductID,
            kIOHIDPrimaryUsagePageKey as String: 0xFF60,
            kIOHIDPrimaryUsageKey as String: 0x0061
        ]
        IOHIDManagerSetDeviceMatching(mgr, match as CFDictionary)
        guard IOHIDManagerOpen(mgr, IOOptionBits(kIOHIDOptionsTypeNone)) == kIOReturnSuccess,
              let set = IOHIDManagerCopyDevices(mgr) as? Set<IOHIDDevice>,
              !set.isEmpty else {
            IOHIDManagerClose(mgr, IOOptionBits(kIOHIDOptionsTypeNone))
            return nil
        }

        // Strict weak ordering: prefer Q12 HE (0x0BC0) over other Keychron devices/receivers
        let sorted = set.sorted { a, b in
            let pa = (IOHIDDeviceGetProperty(a, kIOHIDProductIDKey as CFString) as? Int) ?? 0
            let pb = (IOHIDDeviceGetProperty(b, kIOHIDProductIDKey as CFString) as? Int) ?? 0
            let aIsQ12 = (pa == Self.q12HEProductID)
            let bIsQ12 = (pb == Self.q12HEProductID)
            if aIsQ12 != bIsQ12 { return aIsQ12 }
            return pa < pb
        }

        for dev in sorted {
            if let sess = RawHIDSession(mgr: mgr, dev: dev) {
                // Verify VIA protocol responds
                if sess.xfer([0x01]) != nil {
                    return sess
                }
                // Close only this device so mgr stays open for remaining candidates
                sess.closeDeviceOnly()
            }
        }
        IOHIDManagerClose(mgr, IOOptionBits(kIOHIDOptionsTypeNone))
        return nil
    }

    /// Catalog text for a firmware macro: its slot and length, never its contents.
    public static func macroSummary(productName: String, index: Int, macro: String) -> String {
        "Macro M\(index) stored in \(productName) EEPROM (\(macro.count) characters; contents hidden)."
    }

    private static func decodeMacroBuffer(_ raw: [UInt8], count: Int) -> [String] {
        var out: [String] = []
        var current: [UInt8] = []
        for b in raw {
            if b == 0x00 {
                let s = String(bytes: current, encoding: .utf8) ?? current.map { String(format: "\\x%02X", $0) }.joined()
                out.append(s)
                current.removeAll()
                if out.count >= count { break }
            } else {
                current.append(b)
            }
        }
        while out.count < count { out.append("") }
        return out
    }

    public enum HIDError: LocalizedError {
        case deviceNotConnected
        case writeFailed
        case verificationMismatch(expected: UInt16, actual: UInt16)
        case readBackFailed
        case macroBufferOverflow
        case invalidBackupFile
        case restoreRefused(String)
        case restoreFailed(String)
        case backupFailed

        public var errorDescription: String? {
            switch self {
            case .deviceNotConnected:
                return "Keychron Q12 HE not connected over USB Raw HID."
            case .writeFailed:
                return "Failed to send HID report to Keychron firmware."
            case .verificationMismatch(let exp, let act):
                return String(format: "Firmware readback mismatch (wrote 0x%04X, read 0x%04X).", exp, act)
            case .readBackFailed:
                return "Write succeeded, but refreshing full firmware map failed."
            case .macroBufferOverflow:
                return "Macros exceed keyboard EEPROM buffer capacity."
            case .invalidBackupFile:
                return "Backup JSON could not be parsed."
            case .restoreRefused(let reason), .restoreFailed(let reason):
                return reason
            case .backupFailed:
                return "Could not read the keyboard completely or save the pre-write firmware backup, so nothing was written."
            }
        }
    }
}
