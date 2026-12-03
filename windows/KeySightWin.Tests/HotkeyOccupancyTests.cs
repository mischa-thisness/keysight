using KeySightWin.Engine;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>The Win32 occupancy audit labels KeySight's own chords from the tray's real registration result.</summary>
public class HotkeyOccupancyTests
{
    [Fact]
    public void OwnChord_RegisteredByKeySight_IsReportedAsRegistered()
    {
        var (status, _, conflict) = LiveConfigParser.DescribeOccupancy(isKeySight: true, free: false, ownRegistered: true);
        Assert.Equal("REGISTERED (KeySightWin)", status);
        Assert.False(conflict);
    }

    [Fact]
    public void OwnChord_HeldByAnotherApp_IsAConflict()
    {
        var (status, _, conflict) = LiveConfigParser.DescribeOccupancy(isKeySight: true, free: false, ownRegistered: false);
        Assert.StartsWith("CONFLICT", status);
        Assert.True(conflict);
    }

    [Fact]
    public void OwnChord_WithoutATrayResult_IsNeverClaimedAsKeySights()
    {
        var (status, _, conflict) = LiveConfigParser.DescribeOccupancy(isKeySight: true, free: false, ownRegistered: null);
        Assert.Equal("CLAIMED (Active)", status);
        Assert.False(conflict);
    }

    [Fact]
    public void OtherChords_KeepFreeAndClaimed()
    {
        Assert.Equal("FREE", LiveConfigParser.DescribeOccupancy(false, free: true, ownRegistered: null).Status);
        Assert.Equal("CLAIMED (Active)", LiveConfigParser.DescribeOccupancy(false, free: false, ownRegistered: null).Status);
    }

    [Fact]
    public void Registry_MatchesLabelsIgnoringSpaces()
    {
        try
        {
            OwnHotkeyRegistrations.Record("Ctrl+Alt+Win+/", false);
            Assert.True(OwnHotkeyRegistrations.TryGet("Ctrl + Alt + Win + /", out bool ok));
            Assert.False(ok);
            Assert.False(OwnHotkeyRegistrations.TryGet("Ctrl + Alt + Win + Q", out _));
        }
        finally
        {
            OwnHotkeyRegistrations.Clear();
        }
    }
}
