using System.Diagnostics;
using Pixely.App;
using Pixely.Testing;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Tests;

// Builds a real app, which initializes SDL video with the dummy driver.
[NonParallelizable]
public class TargetFrameRateTests
{
    [TestCase(0f)]
    [TestCase(-30f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void TargetFrameRate_NotAPositiveNumber_Throws(float targetFrameRate)
    {
        AppControl appControl = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => appControl.TargetFrameRate = targetFrameRate);
    }

    // The app has no window, so only the target holds it back. A sleep never ends early, so the lower bound does not depend on the machine.
    [Test]
    public void RunFrame_WithATarget_WaitsForTheNextFrame()
    {
        SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_DEFAULT);
        using IPixelyApp app = new PixelyAppBuilder().Build();
        app.GetRequiredService<AppControl>().TargetFrameRate = 10;
        app.RunFrame();
        long firstFrameEnd = Stopwatch.GetTimestamp();

        app.RunFrame();
        app.RunFrame();

        Assert.That(Stopwatch.GetElapsedTime(firstFrameEnd).TotalMilliseconds, Is.GreaterThan(150));
    }

    // A frame every 100 seconds, so a wait cannot be mistaken for a slow machine.
    [Test]
    public void RunFrame_InATestApp_IgnoresTheTarget()
    {
        using IPixelyApp app = TestApp.CreateBuilder().Build();
        app.GetRequiredService<AppControl>().TargetFrameRate = 0.01f;
        long start = Stopwatch.GetTimestamp();

        app.RunFrame();
        app.RunFrame();

        Assert.That(Stopwatch.GetElapsedTime(start).TotalSeconds, Is.LessThan(20));
    }
}
