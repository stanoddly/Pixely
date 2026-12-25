using Pixely.App;
using Pixely.DependencyInjection;
using Pixely.Input;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Tests;

// Builds real apps with SDL's dummy video driver and pushes the key events SDL sends, because a test cannot press a key in SDL.
[NonParallelizable]
public class KeyReleaseTests
{
    private const uint KeyboardId = 5;

    private IPixelyApp? _app;

    [SetUp]
    public void SetUp()
    {
        SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_DEFAULT);
    }

    [TearDown]
    public void TearDown()
    {
        _app?.Dispose();
    }

    [TestCase(0u, TestName = "KeyDown_AfterFocusLossReleasedTheKey_IsNotARepeat")]
    [TestCase(6u, TestName = "KeyDown_AfterAnotherKeyboardReleasedTheKey_IsNotARepeat")]
    public void KeyDown_AfterReleaseFromAnotherKeyboardId_IsNotARepeat(uint releasingKeyboard)
    {
        PixelyAppBuilder builder = new();
        builder.AddWindow(new WindowConfig(Size: (200, 100)));
        ServiceProvider provider = Build(builder);
        uint windowId = GetWindowId(provider);
        List<bool> repeats = RecordRepeats(provider);

        PushKey(windowId, KeyboardId, true);
        PushKey(windowId, releasingKeyboard, false);
        PushKey(windowId, KeyboardId, true);
        provider.GetRequiredService<EventService>().Process();

        Assert.That(repeats, Is.EqualTo(new[] { false, false }));
    }

    [Test]
    public void KeyDown_AfterTheWindowWasDisposedWhileTheKeyWasHeld_IsNotARepeat()
    {
        ServiceProvider provider = Build(new PixelyAppBuilder());
        EventService eventService = provider.GetRequiredService<EventService>();
        StageManager stages = provider.GetRequiredService<StageManager>();
        List<bool> repeats = RecordRepeats(provider);
        stages.Load(stage => stage.AddWindow(new WindowConfig(Size: (200, 100))));
        stages.ApplyPendingTransition();
        uint disposedWindowId = GetWindowId(provider);
        PushKey(disposedWindowId, KeyboardId, true);
        eventService.Process();

        stages.Reload();
        stages.ApplyPendingTransition();
        PushKey(disposedWindowId, KeyboardId, false);
        PushKey(GetWindowId(provider), KeyboardId, true);
        eventService.Process();

        Assert.That(repeats, Is.EqualTo(new[] { false, false }));
    }

    private ServiceProvider Build(PixelyAppBuilder builder)
    {
        _app = builder.Build();
        return ((PixelyApp)_app).ServiceProvider;
    }

    private static uint GetWindowId(ServiceProvider provider) => ((NativeWindow)provider.GetRequiredService<WindowRegistry>().GetWindow()).SdlId;

    private static List<bool> RecordRepeats(ServiceProvider provider)
    {
        List<bool> repeats = new();
        provider.GetRequiredService<IKeyboardService>().KeyDown += eventArgs => repeats.Add(eventArgs.Repeat);
        return repeats;
    }

    private static void PushKey(uint windowId, uint keyboardId, bool isPressed)
    {
        SDL_Event evt = default;
        evt.type = (uint)(isPressed ? SDL_EventType.SDL_EVENT_KEY_DOWN : SDL_EventType.SDL_EVENT_KEY_UP);
        evt.key.windowID = (SDL_WindowID)windowId;
        evt.key.which = (SDL_KeyboardID)keyboardId;
        evt.key.scancode = SDL_Scancode.SDL_SCANCODE_W;
        evt.key.down = isPressed;
        unsafe
        {
            Assert.That(SDL_PushEvent(&evt), Is.True, () => SdlError.GetError() ?? string.Empty);
        }
    }
}
