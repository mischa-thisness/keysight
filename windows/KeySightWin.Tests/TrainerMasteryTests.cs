using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>Auto-mastery rules, matching macOS: live use follows auto_master_after_uses, drills a 3x streak.</summary>
public class TrainerMasteryTests
{
    [Fact]
    public void LiveUse_MastersOnlyAtTheConfiguredCount()
    {
        var card = new SM2CardState();
        for (int i = 0; i < 4; i++)
        {
            card.RecordRealWorldUse();
            Assert.False(KeySightController.ShouldAutoMaster(card, autoMasterAfterUses: 5, fromLiveUse: true));
        }
        card.RecordRealWorldUse();
        Assert.True(KeySightController.ShouldAutoMaster(card, autoMasterAfterUses: 5, fromLiveUse: true));
    }

    [Fact]
    public void LiveUse_HonoursAHighSetting()
    {
        var card = new SM2CardState();
        for (int i = 0; i < 19; i++) card.RecordRealWorldUse();
        Assert.False(KeySightController.ShouldAutoMaster(card, autoMasterAfterUses: 20, fromLiveUse: true));
    }

    [Fact]
    public void Drill_MastersAfterThreeCleanRecalls()
    {
        var card = new SM2CardState();
        card.RecordDrill(5);
        card.RecordDrill(5);
        Assert.False(KeySightController.ShouldAutoMaster(card, autoMasterAfterUses: 5, fromLiveUse: false));
        card.RecordDrill(5);
        Assert.True(KeySightController.ShouldAutoMaster(card, autoMasterAfterUses: 5, fromLiveUse: false));
    }
}
