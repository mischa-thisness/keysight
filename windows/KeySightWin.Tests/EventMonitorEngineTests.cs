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
    public void HookWatchdog_FlagsOnlyInputTheHooksNeverSaw()
    {
        // Input before or shortly after the last callback: hooks are alive.
        Assert.False(EventMonitorEngine.HooksLookSilent(lastInputTick: 1_000, lastHookTick: 2_000, graceMs: 3_000));
        Assert.False(EventMonitorEngine.HooksLookSilent(lastInputTick: 4_000, lastHookTick: 2_000, graceMs: 3_000));
        // Input well after the last callback: the hooks were removed.
        Assert.True(EventMonitorEngine.HooksLookSilent(lastInputTick: 9_000, lastHookTick: 2_000, graceMs: 3_000));
        // GetTickCount wraps after ~49.7 days; the comparison must survive the wrap.
        Assert.True(EventMonitorEngine.HooksLookSilent(lastInputTick: 5_000, lastHookTick: uint.MaxValue - 1_000, graceMs: 3_000));
        Assert.False(EventMonitorEngine.HooksLookSilent(lastInputTick: 500, lastHookTick: uint.MaxValue - 1_000, graceMs: 3_000));
    }

    [Fact]
    public void HoldPeekOrdering_InOrderShowsThenHides()
    {
        var o = new HoldPeekOrdering();
        Assert.Equal(HoldPeekAction.Show, o.OnStarted(1));
        Assert.True(o.OnEnded(1));
    }

    [Fact]
    public void HoldPeekOrdering_EndBeforeStartDropsTheStaleStart()
    {
        var o = new HoldPeekOrdering();
        Assert.False(o.OnEnded(1));
        Assert.Equal(HoldPeekAction.Ignore, o.OnStarted(1));
        // The next hold works normally.
        Assert.Equal(HoldPeekAction.Show, o.OnStarted(2));
        Assert.True(o.OnEnded(2));
    }

    [Fact]
    public void HoldPeekOrdering_PinBeforeStartOpensPinned()
    {
        var o = new HoldPeekOrdering();
        Assert.False(o.OnPinned(1));
        Assert.Equal(HoldPeekAction.ShowPinned, o.OnStarted(1));
    }

    [Fact]
    public void HoldPeekOrdering_LateEndOfAnOlderPeekLeavesTheNewOneOpen()
    {
        var o = new HoldPeekOrdering();
        Assert.Equal(HoldPeekAction.Show, o.OnStarted(1));
        Assert.Equal(HoldPeekAction.Show, o.OnStarted(2));
        Assert.False(o.OnEnded(1));
        Assert.True(o.OnPinned(2));
    }

    [Fact]
    public void IsRunning_IsFalseUntilHooksAreInstalled()
    {
        Assert.False(new EventMonitorEngine().IsRunning);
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
