using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>Pure-logic checks of the input monitor. Nothing here installs a hook.</summary>
public class EventMonitorEngineTests
{
    [Fact]
    public void TrainerCapture_IsNeverForegroundWithoutAWindowHandle()
    {
        var engine = new EventMonitorEngine();
        Assert.Equal(IntPtr.Zero, engine.CaptureWindowHandle);
        Assert.False(engine.IsCaptureWindowForeground());
    }

    [Fact]
    public void TrainerCapture_IsNotForegroundForAWindowThatIsNotForeground()
    {
        // A handle value that is not a real window can never be the foreground window.
        var engine = new EventMonitorEngine { CaptureWindowHandle = new IntPtr(0x7FFF_FFF0) };
        Assert.False(engine.IsCaptureWindowForeground());
    }

    [Fact]
    public void AltGr_PreCheckNeedsRightAltWithCtrlAndAltAndNoWin()
    {
        var ctrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
        Assert.True(KeyboardLayoutMap.IsPossibleAltGrChord(ctrlAlt, rightAltDown: true));
        Assert.True(KeyboardLayoutMap.IsPossibleAltGrChord(ctrlAlt | KeyModifiers.Shift, rightAltDown: true));
        Assert.False(KeyboardLayoutMap.IsPossibleAltGrChord(ctrlAlt, rightAltDown: false));
        Assert.False(KeyboardLayoutMap.IsPossibleAltGrChord(ctrlAlt | KeyModifiers.Win, rightAltDown: true));
        Assert.False(KeyboardLayoutMap.IsPossibleAltGrChord(KeyModifiers.Alt, rightAltDown: true));
        Assert.False(KeyboardLayoutMap.IsPossibleAltGrChord(KeyModifiers.Control, rightAltDown: true));
    }

    [Fact]
    public void AltGr_NoLayoutMeansNoCharacter()
    {
        Assert.False(KeyboardLayoutMap.ProducesAltGrCharacter(0x51, 0x10, shift: false, hkl: IntPtr.Zero));
    }

    [Fact]
    public void LayoutResolve_LeavesLettersDigitsAndNamedKeysToTheirVirtualKey()
    {
        var anyLayout = new IntPtr(0x0409_0409);
        Assert.False(KeyboardLayoutMap.TryResolveCharacter("A", anyLayout, out _, out _));
        Assert.False(KeyboardLayoutMap.TryResolveCharacter("1", anyLayout, out _, out _));
        Assert.False(KeyboardLayoutMap.TryResolveCharacter("F5", anyLayout, out _, out _));
        Assert.False(KeyboardLayoutMap.TryResolveCharacter(" ", anyLayout, out _, out _));
        Assert.False(KeyboardLayoutMap.TryResolveCharacter("?", IntPtr.Zero, out _, out _));
    }
}
