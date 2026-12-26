using Pixely.App;

namespace Pixely.Tests;

public class FramePacerTests
{
    private const ulong Millisecond = 1_000_000;

    private ulong _now;

    // The time between two frames that take 1 ms of work each. 0 means the pacer does not sleep, so vsync alone paces them.
    [TestCase(30, 60, 33_333_333ul, TestName = "WaitForNextFrame_30On60Hz_DrawsEverySecondRefresh")]
    [TestCase(30, 75, 26_666_666ul, TestName = "WaitForNextFrame_30On75Hz_RoundsAHalfDownToTwoRefreshes")]
    [TestCase(30, 144, 34_722_222ul, TestName = "WaitForNextFrame_30On144Hz_RoundsUpToFiveRefreshes")]
    [TestCase(30, 0, 33_333_333ul, TestName = "WaitForNextFrame_UnknownRefreshRate_KeepsTheTarget")]
    [TestCase(50, 60, 0ul, TestName = "WaitForNextFrame_TargetNearTheRefreshRate_LeavesThePaceToVsync")]
    [TestCase(100, 60, 0ul, TestName = "WaitForNextFrame_TargetAboveTheRefreshRate_LeavesThePaceToVsync")]
    public void WaitForNextFrame_SpacesFrames(float target, double refreshRate, ulong expectedNanoseconds)
    {
        ulong work = 1 * Millisecond;
        FramePacer pacer = CreatePacer();

        pacer.WaitForNextFrame(target, refreshRate);
        ulong firstFrame = _now;
        _now += work;
        pacer.WaitForNextFrame(target, refreshRate);

        Assert.That(_now - firstFrame, Is.EqualTo(expectedNanoseconds == 0 ? work : expectedNanoseconds));
    }

    [Test]
    public void WaitForNextFrame_LateWakeUp_DoesNotDelayTheFramesAfterIt()
    {
        FramePacer pacer = CreatePacer(oversleep: 2 * Millisecond);

        pacer.WaitForNextFrame(50, 0);
        ulong firstFrame = _now;
        pacer.WaitForNextFrame(50, 0);
        pacer.WaitForNextFrame(50, 0);

        Assert.That(_now - firstFrame, Is.EqualTo(42 * Millisecond));
    }

    [Test]
    public void WaitForNextFrame_AfterASlowFrame_DoesNotCatchUp()
    {
        FramePacer pacer = CreatePacer();
        pacer.WaitForNextFrame(50, 0);
        _now += 70 * Millisecond;
        pacer.WaitForNextFrame(50, 0);
        ulong slowFrameEnd = _now;

        pacer.WaitForNextFrame(50, 0);

        Assert.That(_now - slowFrameEnd, Is.EqualTo(20 * Millisecond));
    }

    private FramePacer CreatePacer(ulong oversleep = 0)
    {
        _now = 1000 * Millisecond;
        return new FramePacer(() => _now, nanoseconds => _now += nanoseconds + oversleep);
    }
}
