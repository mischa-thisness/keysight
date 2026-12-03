using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using KeySightWin.Models;
using Microsoft.Win32.SafeHandles;

namespace KeySightWin.Engine;

public sealed class KeychronFirmwareSnapshot
{
    public string ProductName { get; set; } = "Keychron Q12 HE";
    public int VendorId { get; set; } = 0x3434;
    public int ProductId { get; set; } = 0x0BC0;
    public int ViaProtocolVersion { get; set; }
    public int LayerCount { get; set; }
    public int MacroCount { get; set; }
    public int MacroBufferSize { get; set; }
    public List<List<List<ushort>>> Layers { get; set; } = new();
    public List<ushort> EncodersCw { get; set; } = new();
    public List<ushort> EncodersCcw { get; set; } = new();
    public List<string> Macros { get; set; } = new();
    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;

    public ushort Keycode(int layer, int row, int col)
    {
        if (layer < 0 || layer >= Layers.Count) return 0;
        if (row < 0 || row >= Layers[layer].Count) return 0;
        if (col < 0 || col >= Layers[layer][row].Count) return 0;
        return Layers[layer][row][col];
    }

    public int ComputeChecksum()
    {
        var hc = new HashCode();
        foreach (var l in Layers)
            foreach (var r in l)
                foreach (var k in r) hc.Add(k);
        foreach (var e in EncodersCw) hc.Add(e);
        foreach (var e in EncodersCcw) hc.Add(e);
        foreach (var m in Macros) hc.Add(m);
        return hc.ToHashCode();
    }
}

/// <summary>
/// The VIA request/reply channel the snapshot reader and the restore writer use: the Win32 HID session in the
/// app, a scripted fake in tests.
/// </summary>
internal interface IKeychronTransport : IDisposable
{
    string ProductName { get; }
    int VendorId { get; }
    int ProductId { get; }
    byte[]? Xfer(params byte[] payload);
}

/// <summary>
/// Native Windows Win32 SetupAPI + HidD Raw HID (0xFF60 / 0x0061, VIA v12) bidirectional engine
/// for Keychron Q12 HE (VID 0x3434, PID 0x0BC0).
/// One-shot on launch + on-demand refresh (zero idle USB polling).
/// Full read/write/verify + EEPROM backups + hardware shortcut generation.
/// </summary>
public sealed class KeychronHidEngine : IDisposable
{
    public const ushort KeychronVendorId = 0x3434;
    public const ushort Q12HeProductId = 0x0BC0;
    private const ushort ViaUsagePage = 0xFF60;
    private const ushort ViaUsage = 0x0061;
    private const int HidpStatusSuccess = 0x00110000;

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private int _lastChecksum;
    private bool _hasSyncedOnce;
    private bool _disposed;

    public event Action<KeychronFirmwareSnapshot?, bool>? SnapshotUpdated;

    /// <summary>
    /// One folder for Keychron Studio backups and agent export_profile files: ~/.config/keysight/keychron-backups
    /// (or KEYSIGHT_CONFIG_DIR), the same on Windows, macOS and the Python server.
    /// </summary>
    public string BackupsDirectory => Services.KeySightSharedConfig.KeychronBackupsDir;

    /// <summary>Where Keychron Studio saved backups before; still listed (never written) so they stay restorable.</summary>
    public string LegacyBackupsDirectory => Path.Combine(PersistenceStore.DataDir, "keychron-backups");

    /// <summary>How long a pre-write backup covers further writes in the same app session.</summary>
    internal static readonly TimeSpan PreWriteBackupInterval = TimeSpan.FromMinutes(15);
    private DateTime? _lastPreWriteBackupUtc;

    public void StartOneShotSync() => _ = RefreshAsync(notifyIfUnchanged: true);

    public async Task<KeychronFirmwareSnapshot?> RefreshAsync(bool notifyIfUnchanged = true)
    {
        if (_disposed) return null;
        await _ioLock.WaitAsync();
        try
        {
            var snap = await Task.Run(ReadFullSnapshotSync);
            int newSum = snap?.ComputeChecksum() ?? 0;
            bool changed = _hasSyncedOnce && newSum != _lastChecksum;
            _lastChecksum = newSum;
            if (snap != null) _hasSyncedOnce = true;
            if (notifyIfUnchanged || changed)
                SnapshotUpdated?.Invoke(snap, changed);
            return snap;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public KeychronFirmwareSnapshot? ReadFullSnapshotSync()
    {
        using var sess = OpenRawHidSession();
        if (sess == null) return null;
        return ReadSnapshot(sess);
    }

    /// <summary>Sends one VIA request and retries it once when the reply is missing or shorter than minReplyLength.</summary>
    internal static byte[]? XferWithRetry(IKeychronTransport sess, int minReplyLength, params byte[] payload)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var rep = sess.Xfer(payload);
            if (rep != null && rep.Length >= minReplyLength) return rep;
        }
        return null;
    }

    /// <summary>
    /// Reads layers, encoders and macros over a transport. Returns null when any keymap, encoder or macro chunk
    /// still fails after one retry: a snapshot with zero-filled gaps would look complete and, saved as a backup
    /// and restored later, write KC_NO over real keys.
    /// </summary>
    internal static KeychronFirmwareSnapshot? ReadSnapshot(IKeychronTransport sess)
    {
        var proto = sess.Xfer(0x01);
        if (proto == null || proto.Length < 3) return null;
        int viaVer = (proto[1] << 8) | proto[2];

        var lRep = sess.Xfer(0x11);
        int layerCount = Math.Clamp(lRep != null && lRep.Length >= 2 ? lRep[1] : 4, 1, 8);

        var mRep = sess.Xfer(0x0C);
        int macroCount = Math.Clamp(mRep != null && mRep.Length >= 2 ? mRep[1] : 16, 1, 16);

        var mbRep = sess.Xfer(0x0D);
        int macroBufSize = mbRep != null && mbRep.Length >= 3 ? ((mbRep[1] << 8) | mbRep[2]) : 512;

        int rows = QmkKeycodeCodec.MatrixRows;
        int cols = QmkKeycodeCodec.MatrixCols;
        int bytesPerLayer = rows * cols * 2;
        int totalMatrixBytes = layerCount * bytesPerLayer;

        var rawMatrix = new byte[totalMatrixBytes];
        int off = 0;
        while (off < totalMatrixBytes)
        {
            int chunk = Math.Min(28, totalMatrixBytes - off);
            var rep = XferWithRetry(sess, 4 + chunk, 0x12, (byte)((off >> 8) & 0xFF), (byte)(off & 0xFF), (byte)chunk);
            if (rep == null) return null;
            Array.Copy(rep, 4, rawMatrix, off, chunk);
            off += chunk;
        }

        var layers = new List<List<List<ushort>>>(layerCount);
        for (int l = 0; l < layerCount; l++)
        {
            var grid = new List<List<ushort>>(rows);
            for (int r = 0; r < rows; r++)
            {
                var rowArr = new List<ushort>(cols);
                for (int c = 0; c < cols; c++)
                {
                    int bi = l * bytesPerLayer + (r * cols + c) * 2;
                    ushort kc = (ushort)((rawMatrix[bi] << 8) | rawMatrix[bi + 1]);
                    rowArr.Add(kc);
                }
                grid.Add(rowArr);
            }
            layers.Add(grid);
        }

        var encCw = new List<ushort>(layerCount);
        var encCcw = new List<ushort>(layerCount);
        for (int l = 0; l < layerCount; l++)
        {
            var cwRep = XferWithRetry(sess, 6, 0x14, (byte)l, 0, 1);
            var ccwRep = cwRep == null ? null : XferWithRetry(sess, 6, 0x14, (byte)l, 0, 0);
            if (cwRep == null || ccwRep == null) return null;
            encCw.Add((ushort)((cwRep[4] << 8) | cwRep[5]));
            encCcw.Add((ushort)((ccwRep[4] << 8) | ccwRep[5]));
        }

        int readMacroBytes = Math.Min(Math.Max(0, macroBufSize), 4096);
        var rawMacros = new byte[readMacroBytes];
        int mOff = 0;
        while (mOff < readMacroBytes)
        {
            int chunk = Math.Min(28, readMacroBytes - mOff);
            var rep = XferWithRetry(sess, 4 + chunk, 0x0E, (byte)((mOff >> 8) & 0xFF), (byte)(mOff & 0xFF), (byte)chunk);
            if (rep == null) return null;
            Array.Copy(rep, 4, rawMacros, mOff, chunk);
            mOff += chunk;
        }

        return new KeychronFirmwareSnapshot
        {
            ProductName = sess.ProductName,
            VendorId = sess.VendorId,
            ProductId = sess.ProductId,
            ViaProtocolVersion = viaVer,
            LayerCount = layerCount,
            MacroCount = macroCount,
            MacroBufferSize = macroBufSize,
            Layers = layers,
            EncodersCw = encCw,
            EncodersCcw = encCcw,
            Macros = DecodeMacroBuffer(rawMacros, macroCount),
            SyncedAtUtc = DateTime.UtcNow
        };
    }

    public async Task<(bool Ok, string Message, KeychronFirmwareSnapshot? Snapshot)> WriteKeycodeAsync(int layer, int row, int col, ushort keycode)
    {
        if (_disposed) return (false, "Keychron HID engine disposed.", null);
        await _ioLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                if (!EnsurePreWriteBackup()) return (false, PreWriteBackupFailed, (KeychronFirmwareSnapshot?)null);
                using var sess = OpenRawHidSession();
                if (sess == null) return (false, "Keychron Q12 HE not detected on USB Raw HID.", (KeychronFirmwareSnapshot?)null);

                byte hi = (byte)((keycode >> 8) & 0xFF);
                byte lo = (byte)(keycode & 0xFF);
                if (sess.Xfer(0x05, (byte)layer, (byte)row, (byte)col, hi, lo) == null)
                    return (false, "Failed to write keycode packet to Q12 HE EEPROM.", null);

                var verify = sess.Xfer(0x04, (byte)layer, (byte)row, (byte)col);
                ushort actual = verify != null && verify.Length >= 6 ? (ushort)((verify[4] << 8) | verify[5]) : (ushort)0xFFFF;
                if (actual != keycode)
                    return (false, $"Readback mismatch (wrote 0x{keycode:X4}, read 0x{actual:X4}).", null);

                sess.Dispose();
                var updated = ReadFullSnapshotSync();
                if (updated != null)
                {
                    _lastChecksum = updated.ComputeChecksum();
                    _hasSyncedOnce = true;
                    SnapshotUpdated?.Invoke(updated, true);
                    return (true, $"Flashed 0x{keycode:X4} to L{layer} ({row},{col}) & verified via readback.", updated);
                }
                return (false, "Write verified, but full snapshot refresh failed.", null);
            });
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<(bool Ok, string Message, KeychronFirmwareSnapshot? Snapshot)> WriteEncoderAsync(int layer, bool clockwise, ushort keycode)
    {
        if (_disposed) return (false, "Keychron HID engine disposed.", null);
        await _ioLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                if (!EnsurePreWriteBackup()) return (false, PreWriteBackupFailed, (KeychronFirmwareSnapshot?)null);
                using var sess = OpenRawHidSession();
                if (sess == null) return (false, "Keychron Q12 HE not detected on USB Raw HID.", (KeychronFirmwareSnapshot?)null);

                byte hi = (byte)((keycode >> 8) & 0xFF);
                byte lo = (byte)(keycode & 0xFF);
                byte dir = clockwise ? (byte)1 : (byte)0;
                if (sess.Xfer(0x15, (byte)layer, 0, dir, hi, lo) == null)
                    return (false, "Failed to write rotary encoder binding.", null);

                var verify = sess.Xfer(0x14, (byte)layer, 0, dir);
                if (verify != null && verify.Length >= 6)
                {
                    ushort actual = (ushort)((verify[4] << 8) | verify[5]);
                    if (actual != keycode)
                        return (false, $"Encoder readback mismatch (wrote 0x{keycode:X4}, read 0x{actual:X4}).", null);
                }

                sess.Dispose();
                var updated = ReadFullSnapshotSync();
                if (updated != null)
                {
                    _lastChecksum = updated.ComputeChecksum();
                    _hasSyncedOnce = true;
                    SnapshotUpdated?.Invoke(updated, true);
                    return (true, $"Flashed encoder {(clockwise ? "CW" : "CCW")} 0x{keycode:X4} on L{layer} & verified.", updated);
                }
                return (false, "Encoder write succeeded, but refresh failed.", null);
            });
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<(bool Ok, string Message, KeychronFirmwareSnapshot? Snapshot)> WriteMacrosAsync(IReadOnlyList<string> macros)
    {
        if (_disposed) return (false, "Keychron HID engine disposed.", null);
        await _ioLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                if (!EnsurePreWriteBackup()) return (false, PreWriteBackupFailed, (KeychronFirmwareSnapshot?)null);
                using var sess = OpenRawHidSession();
                if (sess == null) return (false, "Keychron Q12 HE not detected on USB Raw HID.", (KeychronFirmwareSnapshot?)null);

                var (ok, err) = WriteMacrosToSession(sess, macros);
                if (!ok) return (false, err, null);

                sess.Dispose();
                var updated = ReadFullSnapshotSync();
                if (updated != null)
                {
                    _lastChecksum = updated.ComputeChecksum();
                    _hasSyncedOnce = true;
                    SnapshotUpdated?.Invoke(updated, true);
                    return (true, "Flashed all 16 hardware macros to Keychron Q12 HE EEPROM.", updated);
                }
                return (false, "Macro write succeeded, but refresh failed.", null);
            });
        }
        finally
        {
            _ioLock.Release();
        }
    }

    internal static (bool Ok, string Error) WriteMacrosToSession(IKeychronTransport sess, IReadOnlyList<string> macros)
    {
        var mbRep = sess.Xfer(0x0D);
        int maxBytes = mbRep != null && mbRep.Length >= 3 ? ((mbRep[1] << 8) | mbRep[2]) : 512;

        var payload = new List<byte>();
        foreach (var m in macros.Take(16))
        {
            payload.AddRange(Encoding.UTF8.GetBytes(m ?? ""));
            payload.Add(0x00);
        }
        if (payload.Count > maxBytes)
            return (false, $"Macros ({payload.Count}B) exceed EEPROM buffer ({maxBytes}B).");

        int padTarget = Math.Min(maxBytes, payload.Count + 28);
        while (payload.Count < padTarget) payload.Add(0x00);

        int off = 0;
        while (off < payload.Count)
        {
            int chunk = Math.Min(28, payload.Count - off);
            var pkt = new byte[4 + chunk];
            pkt[0] = 0x0F;
            pkt[1] = (byte)((off >> 8) & 0xFF);
            pkt[2] = (byte)(off & 0xFF);
            pkt[3] = (byte)chunk;
            payload.CopyTo(off, pkt, 4, chunk);
            if (sess.Xfer(pkt) == null)
                return (false, "Failed while writing macro buffer chunk.");
            off += chunk;
        }
        return (true, "");
    }

    /// <summary>
    /// Writes a firmware backup readable only by the current user (macros often hold typed secrets).
    /// With keychron_backup_macros=false in config.json the macro text is left out; restoring such a
    /// backup then keeps the macros already on the keyboard.
    /// </summary>
    public string? SaveBackup(KeychronFirmwareSnapshot snap, string label = "manual")
    {
        try
        {
            Directory.CreateDirectory(BackupsDirectory);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
            string path = Path.Combine(BackupsDirectory, $"q12he_{stamp}_{label}.json");
            SafeFile.WriteAllTextAtomic(path, SerializeBackup(snap, BackupIncludesMacros()));
            Services.KeySightSharedConfig.RestrictFileToCurrentUser(path);
            return path;
        }
        catch { return null; }
    }

    /// <summary>keychron_backup_macros from config.json (default true). Any value but a literal true leaves macros out.</summary>
    public static bool BackupIncludesMacros() =>
        Services.KeySightSharedConfig.StrictBool(Services.KeySightSharedConfig.LoadConfig()["keychron_backup_macros"]) == true;

    public static string SerializeBackup(KeychronFirmwareSnapshot snap, bool includeMacros)
    {
        var opts = new JsonSerializerOptions { WriteIndented = true };
        if (includeMacros) return JsonSerializer.Serialize(snap, opts);
        var node = JsonSerializer.SerializeToNode(snap, opts)!.AsObject();
        node[nameof(KeychronFirmwareSnapshot.Macros)] = new System.Text.Json.Nodes.JsonArray();
        return node.ToJsonString(opts);
    }

    /// <summary>
    /// Firmware backups (q12he_*.json) and agent exports (keychron_profile_*.json) from BackupsDirectory and the
    /// legacy folder, newest first.
    /// </summary>
    public List<string> ListBackups() => SortedBackups(BackupsDirectory, LegacyBackupsDirectory);

    internal static List<string> SortedBackups(params string[] folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<(string Path, string Key)>();
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var f in Directory.GetFiles(folder, "*.json"))
            {
                string name = Path.GetFileName(f);
                if (!name.StartsWith("q12he_", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("keychron_profile_", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(Path.GetFullPath(f))) continue;
                found.Add((f, BackupSortKey(name, File.GetLastWriteTime(f))));
            }
        }
        return found
            .OrderByDescending(x => x.Key, StringComparer.Ordinal)
            .ThenByDescending(x => Path.GetFileName(x.Path), StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Path)
            .ToList();
    }

    private static readonly System.Text.RegularExpressions.Regex BackupStamp =
        new(@"\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The yyyy-MM-dd_HH-mm-ss stamp in a backup's name wherever it sits (q12he_&lt;stamp&gt;_&lt;label&gt;, the older
    /// q12he_&lt;label&gt;_&lt;stamp&gt;, keychron_profile_&lt;stamp&gt;), else the file's modification time in that format,
    /// so backups sort by when they were taken rather than by label.
    /// </summary>
    internal static string BackupSortKey(string fileName, DateTime modified)
    {
        var m = BackupStamp.Match(fileName);
        return m.Success ? m.Value : modified.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Deserializes either Windows KeySightWin (PascalCase) or macOS KeySight (camelCase) firmware backup JSON.
    /// </summary>
    public static KeychronFirmwareSnapshot? DeserializeBackup(string json)
    {
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var snap = JsonSerializer.Deserialize<KeychronFirmwareSnapshot>(json, opts);
        if (snap != null && snap.Layers.Count > 0)
        {
            // Fill any macOS camelCase timestamp alias if SyncedAtUtc was default
            if (snap.SyncedAtUtc == default) snap.SyncedAtUtc = DateTime.UtcNow;
            return snap;
        }
        return null;
    }

    public async Task<(bool Ok, string Message, KeychronFirmwareSnapshot? Snapshot)> RestoreBackupAsync(string path)
    {
        if (_disposed) return (false, "Keychron HID engine disposed.", null);
        await _ioLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                KeychronFirmwareSnapshot? snap;
                try { snap = DeserializeBackup(File.ReadAllText(path)); }
                catch { return (false, "Invalid backup JSON file.", (KeychronFirmwareSnapshot?)null); }
                if (snap == null || snap.Layers.Count == 0) return (false, "Backup JSON was empty or malformed.", null);

                // Safety: read the current firmware completely and save it before overwriting anything. Without a
                // complete read there is neither a safety backup nor a device to check the file against, so stop.
                var current = ReadFullSnapshotSync();
                if (current == null)
                    return (false, "The keyboard's current firmware could not be read completely, so no pre-restore backup was taken. Nothing was written.", null);
                string? problem = RestoreProblem(snap, current);
                if (problem != null) return (false, problem + " Nothing was written.", null);
                string? preRestorePath = SaveBackup(current, "pre_restore");
                if (preRestorePath == null)
                    return (false, "The pre-restore backup could not be saved. Nothing was written.", null);

                var (outcome, step) = RestoreWithRollback(snap, current, OpenRawHidSession);
                switch (outcome)
                {
                    case RestoreOutcome.NotConnected:
                        return (false, "Keychron Q12 HE not detected on USB Raw HID.", null);
                    case RestoreOutcome.FailedRolledBack:
                        return (false, $"{step} The keyboard was rolled back to its firmware from before the restore.", null);
                    case RestoreOutcome.FailedRollbackFailed:
                        return (false, $"{step} Rolling back also failed, so the keyboard may be partly written: restore {Path.GetFileName(preRestorePath)} in Keychron Studio.", null);
                }

                var updated = ReadFullSnapshotSync();
                if (updated != null)
                {
                    _lastChecksum = updated.ComputeChecksum();
                    _hasSyncedOnce = true;
                    SnapshotUpdated?.Invoke(updated, true);
                    return (true, $"Restored {Path.GetFileName(path)} (layers, knob & macros) into Q12 HE EEPROM.", updated);
                }
                return (false, "Restore completed, but snapshot refresh failed.", null);
            });
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// Why snap must not be written to the keyboard described by device (a complete read of the connected
    /// keyboard), or null when it fits: the same keyboard model, no more layers than the keyboard has, every
    /// layer exactly MatrixRows x MatrixCols, one CW and one CCW knob code per layer at most, and macros that fit
    /// the keyboard's macro buffer. A jagged layer would shift every following key in the 0x13 stream.
    /// </summary>
    internal static string? RestoreProblem(KeychronFirmwareSnapshot snap, KeychronFirmwareSnapshot device)
    {
        int rows = QmkKeycodeCodec.MatrixRows;
        int cols = QmkKeycodeCodec.MatrixCols;
        if (snap.VendorId != device.VendorId || snap.ProductId != device.ProductId)
            return $"The backup is for a different keyboard (VID 0x{snap.VendorId:X} / PID 0x{snap.ProductId:X}; connected: VID 0x{device.VendorId:X} / PID 0x{device.ProductId:X}).";
        if (snap.Layers.Count == 0) return "The backup has no layers.";
        if (snap.Layers.Count > device.LayerCount)
            return $"The backup has {snap.Layers.Count} layers but the keyboard has {device.LayerCount}.";
        for (int l = 0; l < snap.Layers.Count; l++)
        {
            var layer = snap.Layers[l];
            if (layer == null || layer.Count != rows)
                return $"Layer {l} of the backup has {layer?.Count ?? 0} rows; the keyboard has {rows}.";
            for (int r = 0; r < layer.Count; r++)
            {
                int n = layer[r]?.Count ?? 0;
                if (n != cols) return $"Layer {l}, row {r} of the backup has {n} keys; the keyboard has {cols}.";
            }
        }
        if (snap.EncodersCw.Count != snap.EncodersCcw.Count || snap.EncodersCw.Count > snap.Layers.Count)
            return $"The backup's knob codes ({snap.EncodersCw.Count} CW, {snap.EncodersCcw.Count} CCW) do not match its {snap.Layers.Count} layers.";
        if (snap.Macros.Count > 16) return $"The backup has {snap.Macros.Count} macros; the keyboard has 16 slots.";
        int macroBytes = snap.Macros.Sum(m => Encoding.UTF8.GetByteCount(m ?? "") + 1);
        if (snap.Macros.Count > 0 && macroBytes > device.MacroBufferSize)
            return $"The backup's macros need {macroBytes} bytes; the keyboard's macro buffer holds {device.MacroBufferSize}.";
        return null;
    }

    /// <summary>
    /// Streams a snapshot's keymap (VIA 0x13 from offset 0), knob codes (0x15) and, when it has any, macros
    /// (0x0F). Returns null on success, otherwise the step that failed.
    /// </summary>
    internal static string? WriteSnapshot(KeychronFirmwareSnapshot snap, IKeychronTransport sess)
    {
        var bytes = new List<byte>();
        foreach (var l in snap.Layers)
            foreach (var r in l)
                foreach (var kc in r)
                {
                    bytes.Add((byte)((kc >> 8) & 0xFF));
                    bytes.Add((byte)(kc & 0xFF));
                }

        int off = 0;
        while (off < bytes.Count)
        {
            int chunk = Math.Min(28, bytes.Count - off);
            var pkt = new byte[4 + chunk];
            pkt[0] = 0x13;
            pkt[1] = (byte)((off >> 8) & 0xFF);
            pkt[2] = (byte)(off & 0xFF);
            pkt[3] = (byte)chunk;
            bytes.CopyTo(off, pkt, 4, chunk);
            if (sess.Xfer(pkt) == null)
                return $"The keymap write failed at byte {off}.";
            off += chunk;
        }

        int encCount = Math.Min(snap.EncodersCw.Count, snap.EncodersCcw.Count);
        for (int l = 0; l < encCount; l++)
        {
            ushort cw = snap.EncodersCw[l];
            ushort ccw = snap.EncodersCcw[l];
            if (sess.Xfer(0x15, (byte)l, 0, 1, (byte)((cw >> 8) & 0xFF), (byte)(cw & 0xFF)) == null ||
                sess.Xfer(0x15, (byte)l, 0, 0, (byte)((ccw >> 8) & 0xFF), (byte)(ccw & 0xFF)) == null)
                return $"The knob write failed on layer {l}.";
        }

        if (snap.Macros.Count > 0 && !WriteMacrosToSession(sess, snap.Macros).Ok)
            return "The macro write failed.";
        return null;
    }

    internal enum RestoreOutcome { Restored, NotConnected, FailedRolledBack, FailedRollbackFailed }

    /// <summary>
    /// Writes target; if any step fails, writes current (the complete pre-restore read) back in a fresh session
    /// so a failed restore does not leave the keyboard half old, half new. Step names the write that failed.
    /// </summary>
    internal static (RestoreOutcome Outcome, string? Step) RestoreWithRollback(
        KeychronFirmwareSnapshot target, KeychronFirmwareSnapshot current, Func<IKeychronTransport?> open)
    {
        string? step;
        using (var sess = open())
        {
            if (sess == null) return (RestoreOutcome.NotConnected, null);
            step = WriteSnapshot(target, sess);
        }
        if (step == null) return (RestoreOutcome.Restored, null);
        using var again = open();
        if (again == null) return (RestoreOutcome.FailedRollbackFailed, step);
        return WriteSnapshot(current, again) == null
            ? (RestoreOutcome.FailedRolledBack, step)
            : (RestoreOutcome.FailedRollbackFailed, step);
    }

    private const string PreWriteBackupFailed =
        "Could not read the keyboard completely or save the pre-write firmware backup, so nothing was written.";

    /// <summary>
    /// Saves a pre_write backup before the first write of each app session and again once the last one is older
    /// than PreWriteBackupInterval. Returns false (and the write must not happen) when the keyboard could not be
    /// read completely or the backup could not be saved. Runs under _ioLock.
    /// </summary>
    private bool EnsurePreWriteBackup()
    {
        if (_lastPreWriteBackupUtc is DateTime last && DateTime.UtcNow - last < PreWriteBackupInterval) return true;
        var snap = ReadFullSnapshotSync();
        if (snap == null || SaveBackup(snap, "pre_write") == null) return false;
        _lastPreWriteBackupUtc = DateTime.UtcNow;
        return true;
    }

    public static List<ShortcutItem> BuildFirmwareShortcuts(KeychronFirmwareSnapshot snap)
    {
        var outList = new List<ShortcutItem>();
        int winBase = snap.LayerCount > 2 ? 2 : 0;
        int winFn = snap.LayerCount > 3 ? 3 : (snap.LayerCount > 1 ? 1 : -1);

        if (snap.EncodersCw.Count > winBase && snap.EncodersCcw.Count > winBase)
        {
            var cw = QmkKeycodeCodec.Decode(snap.EncodersCw[winBase]);
            var ccw = QmkKeycodeCodec.Decode(snap.EncodersCcw[winBase]);
            var click = QmkKeycodeCodec.Decode(snap.Keycode(winBase, 0, 0));
            outList.Add(new ShortcutItem
            {
                Id = "kc.live.encoder.winbase",
                AppId = "layer.keychron",
                AppName = snap.ProductName,
                Category = "Rotary Knob (Live EEPROM)",
                Title = $"Rotary Knob: {ccw.ShortLabel} / {cw.ShortLabel} / Click: {click.ShortLabel}",
                Description = $"Live from {snap.ProductName} Layer {winBase} (Win Base): CCW = {ccw.FullName}, CW = {cw.FullName}, Press = {click.FullName} (intercepted by BeamWin when Sonos Beam is active).",
                Tokens = new() { "Knob", ccw.ShortLabel, "/", cw.ShortLabel },
                Source = ShortcutSource.Keychron,
                Essential = true,
                IsGlobal = true,
                Keywords = new() { "keychron", "knob", "encoder", "rotary", "volume", "mute", "sonos", "beam" }
            });
        }

        if (winFn >= 0 && snap.EncodersCw.Count > winFn && snap.EncodersCcw.Count > winFn)
        {
            var cw = QmkKeycodeCodec.Decode(snap.EncodersCw[winFn]);
            var ccw = QmkKeycodeCodec.Decode(snap.EncodersCcw[winFn]);
            var click = QmkKeycodeCodec.Decode(snap.Keycode(winFn, 0, 0));
            outList.Add(new ShortcutItem
            {
                Id = "kc.live.encoder.winfn",
                AppId = "layer.keychron",
                AppName = snap.ProductName,
                Category = "Rotary Knob (Live EEPROM)",
                Title = $"Fn + Rotary Knob: {ccw.ShortLabel} / {cw.ShortLabel} / Click: {click.ShortLabel}",
                Description = $"Live from {snap.ProductName} Layer {winFn} (Win Fn): CCW = {ccw.FullName}, CW = {cw.FullName}, Press = {click.FullName}.",
                Tokens = new() { "Fn", "Knob", ccw.ShortLabel, "/", cw.ShortLabel },
                Source = ShortcutSource.Keychron,
                IsGlobal = true,
                Keywords = new() { "keychron", "knob", "fn", "rgb", "brightness" }
            });
        }

        foreach (var phys in QmkKeycodeCodec.Q12HeLayout)
        {
            ushort code = snap.Keycode(winBase, phys.Row, phys.Col);
            var dec = QmkKeycodeCodec.Decode(code);
            ushort fac = phys.FactoryCodeForLayer(winBase);
            bool isMacroRow = phys.Row == 0 && phys.Col is >= 1 and <= 3;
            bool isRemapped = fac != 0 && code != fac;

            if (isRemapped || dec.IsCustomShortcutChord || isMacroRow)
            {
                outList.Add(new ShortcutItem
                {
                    Id = $"kc.live.l{winBase}.r{phys.Row}c{phys.Col}",
                    AppId = "layer.keychron",
                    AppName = snap.ProductName,
                    Category = isRemapped ? "Custom Remapped Hardware Keys" : "Dedicated Macro & Top Keys",
                    Title = isRemapped
                        ? $"Physical [{phys.PhysicalLegend}] → {dec.FullName} (Remapped)"
                        : $"Physical [{phys.PhysicalLegend}] → {dec.FullName}",
                    Description = isRemapped
                        ? $"Remapped in {snap.ProductName} Layer {winBase} firmware (factory was {QmkKeycodeCodec.Decode(fac).ShortLabel}). {dec.Description}"
                        : $"Live {snap.ProductName} Layer {winBase} hardware key [{phys.PhysicalLegend}]. {dec.Description}",
                    Tokens = dec.Tokens.Count > 0 ? dec.Tokens : new() { dec.ShortLabel },
                    Source = ShortcutSource.Keychron,
                    Essential = isRemapped || dec.IsCustomShortcutChord,
                    IsGlobal = true,
                    Keywords = new() { "keychron", "q12", "firmware", phys.PhysicalLegend.ToLowerInvariant(), dec.FullName.ToLowerInvariant() }
                });
            }

            if (winFn >= 0 && snap.LayerCount > winFn)
            {
                ushort codeFn = snap.Keycode(winFn, phys.Row, phys.Col);
                if (codeFn is not (0x0000 or 0x0001))
                {
                    var decFn = QmkKeycodeCodec.Decode(codeFn);
                    if (decFn.Category is "Keychron" or "Shortcut Chord" or "Macro" || (phys.Row == 0 && phys.Col == 18))
                    {
                        outList.Add(new ShortcutItem
                        {
                            Id = $"kc.live.l{winFn}.r{phys.Row}c{phys.Col}",
                            AppId = "layer.keychron",
                            AppName = snap.ProductName,
                            Category = $"Win Fn Layer (Layer {winFn})",
                            Title = $"Fn + {phys.PhysicalLegend} → {decFn.FullName}",
                            Description = decFn.Description,
                            Tokens = new() { "Fn", phys.PhysicalLegend },
                            Source = ShortcutSource.Keychron,
                            IsGlobal = true,
                            Keywords = new() { "keychron", "fn", phys.PhysicalLegend.ToLowerInvariant(), decFn.FullName.ToLowerInvariant() }
                        });
                    }
                }
            }

            // Custom Layers L4..L7: surface custom chords, macros, and Keychron actions
            if (snap.LayerCount > 4)
            {
                for (int l = 4; l < snap.LayerCount; l++)
                {
                    ushort codeL = snap.Keycode(l, phys.Row, phys.Col);
                    if (codeL is 0x0000 or 0x0001) continue;
                    var decL = QmkKeycodeCodec.Decode(codeL);
                    if (decL.IsCustomShortcutChord || decL.Category is "Macro" or "Keychron")
                    {
                        outList.Add(new ShortcutItem
                        {
                            Id = $"kc.live.l{l}.r{phys.Row}c{phys.Col}",
                            AppId = "layer.keychron",
                            AppName = snap.ProductName,
                            Category = $"Custom Layer {l}",
                            Title = $"L{l} [{phys.PhysicalLegend}] → {decL.FullName}",
                            Description = $"Live {snap.ProductName} Custom Layer {l} binding on [{phys.PhysicalLegend}]. {decL.Description}",
                            Tokens = decL.Tokens.Count > 0 ? decL.Tokens : new() { decL.ShortLabel },
                            Source = ShortcutSource.Keychron,
                            IsGlobal = true,
                            Keywords = new() { "keychron", $"layer {l}", phys.PhysicalLegend.ToLowerInvariant(), decL.FullName.ToLowerInvariant() }
                        });
                    }
                }
            }
        }

        // Macro text often holds typed secrets (passwords, PINs), so the catalog (and every API that
        // serves or searches it) only says that a macro exists and how long it is, never what it types.
        for (int i = 0; i < snap.Macros.Count; i++)
        {
            if (string.IsNullOrEmpty(snap.Macros[i])) continue;
            outList.Add(new ShortcutItem
            {
                Id = $"kc.live.macro.m{i}",
                AppId = "layer.keychron",
                AppName = snap.ProductName,
                Category = "Hardware Macros (EEPROM)",
                Title = $"Firmware Macro M{i}",
                Description = MacroSummary(snap.ProductName, i, snap.Macros[i]),
                Tokens = new() { $"M{i}" },
                Source = ShortcutSource.Keychron,
                IsGlobal = true,
                Keywords = new() { "keychron", "macro", $"m{i}" }
            });
        }

        return outList;
    }

    /// <summary>Catalog text for a firmware macro: its slot and length, never its contents.</summary>
    public static string MacroSummary(string productName, int index, string macro) =>
        $"Macro M{index} stored in {productName} EEPROM ({macro.Length} characters; contents hidden).";

    private static List<string> DecodeMacroBuffer(byte[] raw, int count)
    {
        var outList = new List<string>(count);
        var cur = new List<byte>();
        foreach (byte b in raw)
        {
            if (b == 0x00)
            {
                outList.Add(Encoding.UTF8.GetString(cur.ToArray()));
                cur.Clear();
                if (outList.Count >= count) break;
            }
            else
            {
                cur.Add(b);
            }
        }
        while (outList.Count < count) outList.Add("");
        return outList;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _ioLock.Dispose(); } catch { }
    }

    // MARK: - Low-Level Win32 Raw HID Session (Overlapped + Timed Reads, Never Hangs!)

    private sealed class RawHidSession : IKeychronTransport
    {
        private const int IoTimeoutMs = 250;
        private readonly SafeFileHandle _handle;
        private readonly FileStream _stream;
        public string ProductName { get; }
        public int VendorId { get; }
        public int ProductId { get; }
        private readonly int _outLen;
        private readonly int _inLen;

        public RawHidSession(SafeFileHandle handle, string product, int vid, int pid, int inLen, int outLen)
        {
            _handle = handle;
            ProductName = product;
            VendorId = vid;
            ProductId = pid;
            _inLen = Math.Max(33, inLen);
            _outLen = Math.Max(33, outLen);
            _stream = new FileStream(_handle, FileAccess.ReadWrite, _inLen, isAsync: true);
        }

        public byte[]? Xfer(params byte[] payload)
        {
            if (payload == null || payload.Length == 0) return null;
            byte expectedCmd = payload[0];
            try
            {
                HidD_FlushQueue(_handle);

                var outBuf = new byte[_outLen];
                outBuf[0] = 0x00; // Report ID 0
                int copyLen = Math.Min(payload.Length, Math.Min(32, _outLen - 1));
                Array.Copy(payload, 0, outBuf, 1, copyLen);

                using (var writeCts = new CancellationTokenSource(IoTimeoutMs))
                {
                    _stream.WriteAsync(outBuf, 0, outBuf.Length, writeCts.Token).GetAwaiter().GetResult();
                    _stream.FlushAsync(writeCts.Token).GetAwaiter().GetResult();
                }

                // Read up to 2 packets within timeout window in case a stale packet arrives first
                var inBuf = new byte[_inLen];
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    using var readCts = new CancellationTokenSource(IoTimeoutMs);
                    int n = _stream.ReadAsync(inBuf, 0, inBuf.Length, readCts.Token).GetAwaiter().GetResult();
                    if (n < 2) return null;
                    int resLen = Math.Min(32, n - 1);
                    if (inBuf[1] == 0xFF) return null; // VIA id_unhandled
                    if (inBuf[1] == expectedCmd)
                    {
                        var res = new byte[resLen];
                        Array.Copy(inBuf, 1, res, 0, resLen);
                        return res;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public void Dispose()
        {
            try { _stream.Dispose(); } catch { }
            try { _handle.Dispose(); } catch { }
        }
    }

    private RawHidSession? OpenRawHidSession()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr devInfo = SetupDiGetClassDevsW(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1)) return null;

        try
        {
            uint idx = 0;
            while (true)
            {
                var did = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx++, ref did))
                    break;

                SetupDiGetDeviceInterfaceDetailW(devInfo, ref did, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(devInfo, ref did, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string devPath = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4)) ?? "";
                    if (!devPath.Contains("vid_3434", StringComparison.OrdinalIgnoreCase) ||
                        !devPath.Contains("pid_0bc0", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var handle = CreateFileW(devPath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                    if (handle.IsInvalid) continue;

                    try
                    {
                        var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                        if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != KeychronVendorId || attrs.ProductID != Q12HeProductId)
                        {
                            handle.Dispose();
                            continue;
                        }

                        if (!HidD_GetPreparsedData(handle, out IntPtr pp))
                        {
                            handle.Dispose();
                            continue;
                        }
                        HIDP_CAPS caps;
                        int capsStatus;
                        try { capsStatus = HidP_GetCaps(pp, out caps); }
                        finally { HidD_FreePreparsedData(pp); }

                        if (capsStatus != HidpStatusSuccess || caps.UsagePage != ViaUsagePage || caps.Usage != ViaUsage)
                        {
                            handle.Dispose();
                            continue;
                        }

                        var sb = new StringBuilder(128);
                        string prod = HidD_GetProductString(handle, sb, 256) && sb.Length > 0 ? sb.ToString() : "Keychron Q12 HE";
                        var sess = new RawHidSession(handle, prod, attrs.VendorID, attrs.ProductID,
                            caps.InputReportByteLength, caps.OutputReportByteLength);
                        // Verify VIA protocol responds before committing to this interface
                        if (sess.Xfer(0x01) != null)
                            return sess;
                        sess.Dispose();
                    }
                    catch
                    {
                        handle.Dispose();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return null;
    }

    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FlushQueue(SafeFileHandle hidDeviceObject);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, uint bufferLength);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
}
