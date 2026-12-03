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

/// <summary>The daily streak advances on recorded activity, once per local day, and rolls over at midnight.</summary>
public class DailyStreakTests
{
    [Fact]
    public void ConsecutiveDaysExtendTheStreak()
    {
        var st = new PersistedState { DailyStreakDays = 4, LastActiveDay = "2026-03-09" };
        Assert.True(st.RecordActivityDay(new DateTime(2026, 3, 10, 0, 5, 0)));
        Assert.Equal(5, st.DailyStreakDays);
        Assert.Equal("2026-03-10", st.LastActiveDay);
        Assert.False(st.RecordActivityDay(new DateTime(2026, 3, 10, 23, 59, 0)));
        Assert.Equal(5, st.DailyStreakDays);
    }

    [Fact]
    public void LongRunningInstanceRollsOverAtMidnight()
    {
        var st = new PersistedState();
        st.RecordActivityDay(new DateTime(2026, 3, 10, 22, 0, 0));
        st.RecordActivityDay(new DateTime(2026, 3, 11, 0, 1, 0));
        st.RecordActivityDay(new DateTime(2026, 3, 12, 9, 0, 0));
        Assert.Equal(3, st.DailyStreakDays);
    }

    [Fact]
    public void AMissedDayResetsToOne()
    {
        var st = new PersistedState { DailyStreakDays = 9, LastActiveDay = "2026-03-01" };
        st.RecordActivityDay(new DateTime(2026, 3, 10, 12, 0, 0));
        Assert.Equal(1, st.DailyStreakDays);
    }
}
