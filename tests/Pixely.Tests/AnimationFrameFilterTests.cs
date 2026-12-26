using Pixely.App;

namespace Pixely.Tests;

public class AnimationFrameFilterTests
{
    // The callbacks arrive half a millisecond early or late, as a browser's coarsened clock reports them.
    [TestCase(30, 60, 2)]
    [TestCase(30, 75, 2)]
    [TestCase(30, 144, 5)]
    [TestCase(100, 60, 1)]
    public void ShouldDraw_WithATarget_DrawsEvenlyDespiteJitter(float target, double refreshRate, int expectedRefreshesPerFrame)
    {
        AnimationFrameFilter filter = new();
        Random random = new(1);
        List<int> drawn = new();

        for (int refresh = 0; refresh < 300; refresh++)
        {
            double milliseconds = 1000 + refresh * 1000 / refreshRate + (random.Next(2) - 0.5);
            if (filter.ShouldDraw(target, (ulong)(milliseconds * 1_000_000)))
            {
                drawn.Add(refresh);
            }
        }

        Assert.That(drawn.Zip(drawn.Skip(1), (previous, next) => next - previous), Is.All.EqualTo(expectedRefreshesPerFrame));
    }

    // At 60 Hz, drawing takes longer than a refresh, so the page misses one after each drawn frame.
    [Test]
    public void ShouldDraw_SlowDrawing_KeepsTheTarget()
    {
        AnimationFrameFilter filter = new();
        List<int> drawn = new();

        for (int refresh = 0; refresh < 30; refresh++)
        {
            if (filter.ShouldDraw(20, (ulong)(1_000_000_000 + refresh * 1_000_000_000.0 / 60)))
            {
                drawn.Add(refresh);
                refresh++;
            }
        }

        Assert.That(drawn.Zip(drawn.Skip(1), (previous, next) => next - previous), Is.All.EqualTo(3));
    }

    [Test]
    public void ShouldDraw_WithoutATarget_DrawsEveryCallback()
    {
        AnimationFrameFilter filter = new();

        Assert.That(new[] { filter.ShouldDraw(null, 0), filter.ShouldDraw(null, 1), filter.ShouldDraw(null, 2) }, Is.All.True);
    }
}
