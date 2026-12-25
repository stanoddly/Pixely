using System.Numerics;
using System.Runtime.InteropServices;
using Pixely.Input;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely;

public class EventService : IEventSource
{
    private readonly KeyboardService _keyboardService;
    private readonly GamepadService _gamepadService;
    private readonly MouseService _mouseService;
    private readonly TextInputService _textInputService;
    // Null when the app registered its own IPlatformSettings, which SDL's events then do not reach.
    private readonly PlatformSettings? _platformSettings;
    private readonly WindowRegistry _windowRegistry;
    private readonly AppControl _appControl;

    internal EventService(
        KeyboardService keyboardService,
        GamepadService gamepadService,
        MouseService mouseService,
        TextInputService textInputService,
        PlatformSettings? platformSettings,
        WindowRegistry windowRegistry,
        AppControl appControl)
    {
        _keyboardService = keyboardService;
        _gamepadService = gamepadService;
        _mouseService = mouseService;
        _textInputService = textInputService;
        _platformSettings = platformSettings;
        _windowRegistry = windowRegistry;
        _appControl = appControl;
    }

    public void Process()
    {
        unsafe
        {
            SDL_Event evt;
            while (SDL_PollEvent(&evt))
            {
                SDL_EventType eventType = (SDL_EventType)evt.type;
                if (eventType == SDL_EventType.SDL_EVENT_KEY_DOWN)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.key.windowID, out Window window))
                    {
                        _keyboardService.OnKeyEvent(window.ViewScope, evt.key.which, (Scancode)evt.key.scancode, (VirtualKey)evt.key.key, evt.key.down, evt.key.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_KEY_UP)
                {
                    // SDL keeps one state per key for all keyboards and reports its release once, with ID 0 when focus is lost. The
                    // window may already be disposed. So the key is released on every keyboard, even when no window gets the event.
                    _keyboardService.ReleaseKey((Scancode)evt.key.scancode);

                    if (_windowRegistry.TryGetWindow((uint)evt.key.windowID, out Window window))
                    {
                        _keyboardService.OnKeyEvent(window.ViewScope, evt.key.which, (Scancode)evt.key.scancode, (VirtualKey)evt.key.key, evt.key.down, evt.key.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_ADDED)
                {
                    _gamepadService.OnGamepadAdded(evt.gdevice.which);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED)
                {
                    _gamepadService.OnGamepadRemoved(evt.gdevice.which);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION)
                {
                    _gamepadService.OnGamepadStickMotion(in evt.gaxis);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN)
                {
                    _gamepadService.OnGamepadButtonPressed(evt.gbutton);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP)
                {
                    _gamepadService.OnGamepadButtonReleased(evt.gbutton);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.button.windowID, out Window window))
                    {
                        _mouseService.OnMouseButtonEvent(window.ViewScope, evt.button.which, (MouseButton)evt.button.button, new Vector2(evt.button.x, evt.button.y), evt.button.down, evt.button.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.button.windowID, out Window window))
                    {
                        _mouseService.OnMouseButtonEvent(window.ViewScope, evt.button.which, (MouseButton)evt.button.button, new Vector2(evt.button.x, evt.button.y), evt.button.down, evt.button.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.motion.windowID, out Window window))
                    {
                        _mouseService.OnMouseMotionEvent(window.ViewScope, evt.motion.which, new Vector2(evt.motion.x, evt.motion.y), new Vector2(evt.motion.xrel, evt.motion.yrel), evt.motion.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_MOUSE_WHEEL)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.wheel.windowID, out Window window))
                    {
                        _mouseService.OnMouseWheelEvent(window.ViewScope, evt.wheel.which, new Vector2(evt.wheel.x, evt.wheel.y), new Vector2(evt.wheel.mouse_x, evt.wheel.mouse_y), evt.wheel.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_WINDOW_MOUSE_ENTER)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.window.windowID, out Window window))
                    {
                        _mouseService.OnMouseWindowPresenceEvent(window.ViewScope, true, evt.window.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.window.windowID, out Window window))
                    {
                        _mouseService.OnMouseWindowPresenceEvent(window.ViewScope, false, evt.window.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_TEXT_INPUT)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.text.windowID, out Window window))
                    {
                        string text = Marshal.PtrToStringUTF8((IntPtr)evt.text.text) ?? string.Empty;
                        _textInputService.OnTextInputEvent(window.ViewScope, text, evt.text.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_TEXT_EDITING)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.edit.windowID, out Window window))
                    {
                        string text = Marshal.PtrToStringUTF8((IntPtr)evt.edit.text) ?? string.Empty;
                        _textInputService.OnTextEditingEvent(window.ViewScope, text, evt.edit.start, evt.edit.length, evt.edit.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.window.windowID, out Window pixelSizeWindow))
                    {
                        pixelSizeWindow.OnPixelSizeChanged(evt.window.timestamp);
                        pixelSizeWindow.OnScaleChanged(evt.window.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.window.windowID, out Window scaleWindow))
                    {
                        scaleWindow.OnScaleChanged(evt.window.timestamp);
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED)
                {
                    if (_windowRegistry.TryGetWindow((uint)evt.window.windowID, out Window closedWindow))
                    {
                        if (closedWindow.CloseBehavior == WindowCloseBehavior.QuitApplication)
                        {
                            _appControl.Quit();
                        }
                        else if (closedWindow.CloseBehavior == WindowCloseBehavior.HideWindow)
                        {
                            closedWindow.Hide();
                        }
                    }
                }
                else if (eventType == SDL_EventType.SDL_EVENT_SYSTEM_THEME_CHANGED)
                {
                    _platformSettings?.OnSystemThemeChanged(evt.common.timestamp);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_LOCALE_CHANGED)
                {
                    _platformSettings?.OnLocaleChanged(evt.common.timestamp);
                }
                else if (eventType == SDL_EventType.SDL_EVENT_QUIT)
                {
                    _appControl.Quit();
                }
            }
        }
    }
}
