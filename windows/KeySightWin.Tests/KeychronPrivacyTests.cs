using System.Text.Json.Nodes;
using KeySightWin.Engine;
using KeySightWin.Services;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>Keyboard macro text (often typed secrets) must never reach the catalog, the agent API or exports.</summary>
public class KeychronPrivacyTests
{
    private const string SecretMacro = "example-macro-text-1234";

    private static KeychronFirmwareSnapshot SnapshotWithMacro() => new()
    {
        LayerCount = 8,
        MacroCount = 16,
        Macros = new() { "", SecretMacro }
    };

    [Fact]
    public void FirmwareCatalog_DescribesMacrosWithoutTheirText()
    {
        var items = KeychronHidEngine.BuildFirmwareShortcuts(SnapshotWithMacro());
        var macro = Assert.Single(items, i => i.Id == "kc.live.macro.m1");
        Assert.Contains("23 characters", macro.Description);
        foreach (var it in items)
        {
            Assert.DoesNotContain(SecretMacro, it.Description, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(it.Keywords, k => k.Contains(SecretMacro, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void ExportCopy_DropsMacrosFromSnapshotsAndSavedProfiles()
    {
        var fromSnap = KeySightAgentServer.WithoutMacroText(SnapshotWithMacro());
        Assert.DoesNotContain(SecretMacro, fromSnap.ToJsonString());
        Assert.Equal(16, fromSnap["MacroCount"]!.GetValue<int>());

        var saved = new JsonObject { ["product_name"] = "Keychron Q12 HE", ["macros"] = new JsonArray(SecretMacro) };
        var fromProfile = KeySightAgentServer.WithoutMacroText(saved);
        Assert.False(fromProfile.ContainsKey("macros"));
        Assert.True(saved.ContainsKey("macros")); // the source is not modified
    }

    [Fact]
    public void Backup_LeavesMacrosOutOnlyWhenTheUserSaysSo()
    {
        using var cfg = new TempConfigDir();
        Assert.True(KeychronHidEngine.BackupIncludesMacros());
        Assert.Contains(SecretMacro, KeychronHidEngine.SerializeBackup(SnapshotWithMacro(), includeMacros: true));

        File.WriteAllText(KeySightSharedConfig.ConfigPath, "{\"keychron_backup_macros\": false}");
        Assert.False(KeychronHidEngine.BackupIncludesMacros());
        string json = KeychronHidEngine.SerializeBackup(SnapshotWithMacro(), includeMacros: false);
        Assert.DoesNotContain(SecretMacro, json);
        var restored = KeychronHidEngine.DeserializeBackup(json.Replace("\"Layers\": []", "\"Layers\": [[[1]]]"));
        Assert.NotNull(restored);
        Assert.Empty(restored!.Macros);
    }
}
