using KeySightWin.Engine;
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
}
