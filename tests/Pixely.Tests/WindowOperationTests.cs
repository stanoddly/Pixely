using Pixely.App;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Tests;

// Builds real apps with SDL's dummy video driver, which has no borders, always-on-top or hit testing, as the browser's has none.
[NonParallelizable]
public class WindowOperationTests
{
    [SetUp]
    public void SetUp()
    {
        SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_DEFAULT);
    }

    [Test]
    public void OperationsThePlatformRefuses_ReturnFalse_AndChangeNothing()
    {
        PixelyAppBuilder builder = new();
        builder.AddWindow(new WindowConfig(Size: (200, 100), Borderless: true, AlwaysOnTop: true));
        using IPixelyApp app = builder.Build();
        Window window = ((PixelyApp)app).ServiceProvider.GetRequiredService<WindowRegistry>().GetWindow();

        Assert.Multiple(() =>
        {
            Assert.That(window.SetBorderless(false), Is.False, "SetBorderless");
            Assert.That(window.IsBorderless, Is.True, "IsBorderless");
            Assert.That(window.SetAlwaysOnTop(false), Is.False, "SetAlwaysOnTop");
            Assert.That(window.IsAlwaysOnTop, Is.True, "IsAlwaysOnTop");
            Assert.That(window.SetDraggable(true), Is.False, "SetDraggable");
            Assert.That(window.IsDraggable, Is.False, "IsDraggable");
            Assert.That(window.SetHitTest(static _ => HitTestResult.Draggable), Is.False, "SetHitTest");
        });
    }
}
