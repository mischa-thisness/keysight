using KeySightWin.Engine;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>
/// A scripted VIA keyboard in memory: keymap, knob codes and macro buffer, answering the same requests the
/// Raw HID session sends. FailWhen lets a test drop chosen requests to simulate HID timeouts.
/// </summary>
internal sealed class FakeViaKeyboard : IKeychronTransport
{
    public const int Layers = 8;
    public static int Rows => QmkKeycodeCodec.MatrixRows;
    public static int Cols => QmkKeycodeCodec.MatrixCols;

    public readonly byte[] Keymap = new byte[Layers * QmkKeycodeCodec.MatrixRows * QmkKeycodeCodec.MatrixCols * 2];
    public readonly ushort[] Cw = new ushort[Layers];
    public readonly ushort[] Ccw = new ushort[Layers];
    public readonly byte[] MacroBuffer = new byte[512];
    public Func<byte[], bool> FailWhen = _ => false;
    public int Requests;

    public string ProductName => "Keychron Q12 HE";
    public int VendorId => 0x3434;
    public int ProductId => 0x0BC0;

    public FakeViaKeyboard()
    {
        for (int i = 0; i < Keymap.Length / 2; i++)
        {
            ushort kc = (ushort)(0x0004 + (i % 0x60)); // a KC_A.. pattern, never zero
            Keymap[i * 2] = (byte)(kc >> 8);
            Keymap[i * 2 + 1] = (byte)(kc & 0xFF);
        }
        for (int l = 0; l < Layers; l++) { Cw[l] = 0x00A9; Ccw[l] = 0x00AA; }
        "hello"u8.ToArray().CopyTo(MacroBuffer, 0);
    }

    public byte[]? Xfer(params byte[] p)
    {
        Requests++;
        if (FailWhen(p)) return null;
        var rep = new byte[32];
        Array.Copy(p, rep, Math.Min(p.Length, 32));
        int off = p.Length >= 3 ? (p[1] << 8) | p[2] : 0;
        int len = p.Length >= 4 ? p[3] : 0;
        switch (p[0])
        {
            case 0x01: rep[1] = 0; rep[2] = 12; break;
            case 0x11: rep[1] = Layers; break;
            case 0x0C: rep[1] = 16; break;
            case 0x0D: rep[1] = (byte)(MacroBuffer.Length >> 8); rep[2] = (byte)(MacroBuffer.Length & 0xFF); break;
            case 0x12: Array.Copy(Keymap, off, rep, 4, len); break;
            case 0x13: Array.Copy(p, 4, Keymap, off, len); break;
            case 0x0E: Array.Copy(MacroBuffer, off, rep, 4, len); break;
            case 0x0F: Array.Copy(p, 4, MacroBuffer, off, len); break;
            case 0x14:
            {
                ushort v = p[3] == 1 ? Cw[p[1]] : Ccw[p[1]];
                rep[4] = (byte)(v >> 8); rep[5] = (byte)(v & 0xFF);
                break;
            }
            case 0x15:
                if (p[3] == 1) Cw[p[1]] = (ushort)((p[4] << 8) | p[5]); else Ccw[p[1]] = (ushort)((p[4] << 8) | p[5]);
                break;
            default: return null;
        }
        return rep;
    }

    public void Dispose() { }
}

/// <summary>Snapshot reads must fail rather than zero-fill, and restores must be validated and rolled back on failure.</summary>
public class KeychronSnapshotTests
{
    [Fact]
    public void ReadSnapshot_ReadsEveryLayerKnobAndMacro()
    {
        var kb = new FakeViaKeyboard();
        var snap = KeychronHidEngine.ReadSnapshot(kb);
        Assert.NotNull(snap);
        Assert.Equal(FakeViaKeyboard.Layers, snap!.Layers.Count);
        Assert.All(snap.Layers, l => Assert.All(l, r => Assert.Equal(FakeViaKeyboard.Cols, r.Count)));
        Assert.DoesNotContain(snap.Layers.SelectMany(l => l).SelectMany(r => r), kc => kc == 0);
        Assert.Equal(0x00A9, snap.EncodersCw[7]);
        Assert.Equal("hello", snap.Macros[0]);
        Assert.Null(KeychronHidEngine.RestoreProblem(snap, snap));
    }

    [Fact]
    public void ReadSnapshot_RetriesATransientChunkFailureOnce()
    {
        var kb = new FakeViaKeyboard();
        bool failedOnce = false;
        kb.FailWhen = p =>
        {
            if (p[0] == 0x12 && p[2] == 56 && !failedOnce) { failedOnce = true; return true; }
            return false;
        };
        var snap = KeychronHidEngine.ReadSnapshot(kb);
        Assert.True(failedOnce);
        Assert.NotNull(snap);
        Assert.Equal(KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!.ComputeChecksum(), snap!.ComputeChecksum());
    }

    [Theory]
    [InlineData(0x12)] // keymap chunk
    [InlineData(0x14)] // knob code
    [InlineData(0x0E)] // macro chunk
    public void ReadSnapshot_FailsInsteadOfZeroFillingAChunkThatKeepsFailing(int cmd)
    {
        var kb = new FakeViaKeyboard { FailWhen = p => p[0] == cmd && (cmd == 0x14 ? p[1] == 3 : p[2] == 28) };
        Assert.Null(KeychronHidEngine.ReadSnapshot(kb));
    }

    [Fact]
    public void RestoreProblem_RefusesJaggedForeignOrOversizedBackups()
    {
        var device = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;

        var jagged = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        jagged.Layers[2][4].RemoveAt(0);
        Assert.Contains("Layer 2, row 4", KeychronHidEngine.RestoreProblem(jagged, device));

        var shortLayer = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        shortLayer.Layers[0].RemoveAt(5);
        Assert.Contains("rows", KeychronHidEngine.RestoreProblem(shortLayer, device));

        var tooMany = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        tooMany.Layers.Add(tooMany.Layers[0]);
        Assert.Contains("9 layers", KeychronHidEngine.RestoreProblem(tooMany, device));

        var foreign = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        foreign.ProductId = 0x0A01;
        Assert.Contains("different keyboard", KeychronHidEngine.RestoreProblem(foreign, device));

        var bigMacros = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        bigMacros.Macros[1] = new string('x', 600);
        Assert.Contains("macro buffer", KeychronHidEngine.RestoreProblem(bigMacros, device));

        var knobs = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        knobs.EncodersCcw.RemoveAt(0);
        Assert.Contains("knob", KeychronHidEngine.RestoreProblem(knobs, device));

        var fewerLayers = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        fewerLayers.Layers.RemoveRange(4, 4);
        fewerLayers.EncodersCw.RemoveRange(4, 4);
        fewerLayers.EncodersCcw.RemoveRange(4, 4);
        Assert.Null(KeychronHidEngine.RestoreProblem(fewerLayers, device));
    }

    [Fact]
    public void RestoreWithRollback_WritesTheTarget()
    {
        var kb = new FakeViaKeyboard();
        var current = KeychronHidEngine.ReadSnapshot(kb)!;
        var target = KeychronHidEngine.ReadSnapshot(kb)!;
        target.Layers[1][2][3] = 0x0029;
        target.EncodersCw[0] = 0x00AE;

        var (outcome, step) = KeychronHidEngine.RestoreWithRollback(target, current, () => kb);
        Assert.Equal(KeychronHidEngine.RestoreOutcome.Restored, outcome);
        Assert.Null(step);
        Assert.Equal(target.ComputeChecksum(), KeychronHidEngine.ReadSnapshot(kb)!.ComputeChecksum());
    }

    [Fact]
    public void RestoreWithRollback_PutsTheOldFirmwareBackWhenAWriteFailsMidStream()
    {
        var kb = new FakeViaKeyboard();
        var current = KeychronHidEngine.ReadSnapshot(kb)!;
        var target = KeychronHidEngine.ReadSnapshot(kb)!;
        foreach (var layer in target.Layers)
            foreach (var row in layer)
                for (int c = 0; c < row.Count; c++) row[c] = 0x0001;

        int matrixWrites = 0;
        kb.FailWhen = p => p[0] == 0x13 && ++matrixWrites == 10; // the 10th keymap chunk times out once
        var (outcome, step) = KeychronHidEngine.RestoreWithRollback(target, current, () => kb);

        Assert.Equal(KeychronHidEngine.RestoreOutcome.FailedRolledBack, outcome);
        Assert.Contains("keymap", step);
        kb.FailWhen = _ => false;
        Assert.Equal(current.ComputeChecksum(), KeychronHidEngine.ReadSnapshot(kb)!.ComputeChecksum());
    }

    [Fact]
    public void Backups_AreSavedInTheSharedFolderAndListedNewestFirst()
    {
        using var cfg = new TempConfigDir();
        string legacy = TempDir.Create("keysight-legacy-backups");
        try
        {
            string shared = Path.Combine(cfg.Path, "keychron-backups");
            Directory.CreateDirectory(shared);
            File.WriteAllText(Path.Combine(shared, "q12he_2020-03-01_10-00-00_manual.json"), "{}");
            File.WriteAllText(Path.Combine(shared, "keychron_profile_2020-04-01_09-00-00.json"), "{}");
            File.WriteAllText(Path.Combine(shared, "notes.json"), "{}"); // not a backup
            File.WriteAllText(Path.Combine(legacy, "q12he_pre_restore_2019-12-31_23-59-59.json"), "{}"); // old naming
            File.WriteAllText(Path.Combine(legacy, "q12he_auto_initial_2020-03-02_08-00-00.json"), "{}");

            var engine = new KeychronHidEngine();
            Assert.Equal(shared, engine.BackupsDirectory);
            string? saved = engine.SaveBackup(KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!, "pre_write");
            Assert.NotNull(saved);
            Assert.Equal(shared, Path.GetDirectoryName(saved));
            Assert.Matches(@"^q12he_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}_pre_write\.json$", Path.GetFileName(saved));

            var names = KeychronHidEngine.SortedBackups(shared, legacy, shared).Select(Path.GetFileName).ToList();
            Assert.Equal(new[]
            {
                Path.GetFileName(saved)!,
                "keychron_profile_2020-04-01_09-00-00.json",
                "q12he_auto_initial_2020-03-02_08-00-00.json",
                "q12he_2020-03-01_10-00-00_manual.json",
                "q12he_pre_restore_2019-12-31_23-59-59.json",
            }, names);
        }
        finally
        {
            TempDir.Delete(legacy);
        }
    }

    [Fact]
    public void BackupSortKey_FallsBackToTheModificationTime()
    {
        Assert.Equal("2026-01-02_03-04-05", KeychronHidEngine.BackupSortKey("q12he_manual_2026-01-02_03-04-05.json", DateTime.MinValue));
        Assert.Equal("2026-05-06_07-08-09", KeychronHidEngine.BackupSortKey("q12he_copy.json", new DateTime(2026, 5, 6, 7, 8, 9)));
    }

    [Fact]
    public void RestoreWithRollback_SaysSoWhenTheRollbackFailsToo()
    {
        var kb = new FakeViaKeyboard { FailWhen = p => p[0] == 0x15 };
        var current = KeychronHidEngine.ReadSnapshot(new FakeViaKeyboard())!;
        var (outcome, step) = KeychronHidEngine.RestoreWithRollback(current, current, () => kb);
        Assert.Equal(KeychronHidEngine.RestoreOutcome.FailedRollbackFailed, outcome);
        Assert.Contains("knob", step);

        Assert.Equal(KeychronHidEngine.RestoreOutcome.NotConnected,
            KeychronHidEngine.RestoreWithRollback(current, current, () => null).Outcome);
    }
}
