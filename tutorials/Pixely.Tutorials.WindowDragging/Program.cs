using System.Numerics;
using Pixely;
using Pixely.App;
using Pixely.Gpu;
using Pixely.Input;
using Pixely.RenderOrchestration;

namespace Pixely.Tutorials.WindowDragging;

static partial class Program
{
    static void Configure(PixelyAppBuilder builder)
    {
        builder
            .UseDefaultRendering(
                new WindowConfig(
                    Size: (400, 400),
                    Title: "Window Dragging",
                    Borderless: true));

        builder.AddSingleton<IRenderer<BasicRenderContext>>(static () => new ClearRenderer(LinearColors.SkyBlue));

        builder.OnBuilt((WindowRegistry windowRegistry, IMouseService mouseService, IKeyboardService keyboardService, UpdateSystem updateSystem, AppControl appControl) =>
        {
            Window window = windowRegistry.GetWindow();

            if (window.SupportsSetWindowPosition)
            {
                Console.WriteLine("Active window dragging path: programmatic positioning");
                Console.WriteLine("Hold the middle mouse button to drag the window.");

                bool wasMiddleButtonPressed = false;
                Vector2 initialCursorPosition = default;
                Vector2 initialWindowPosition = default;

                updateSystem.Add(() =>
                {
                    MouseState mouseState = mouseService.GetGlobalState();
                    bool middleButtonPressed = mouseState.IsPressed(MouseButton.Middle);

                    if (middleButtonPressed && !wasMiddleButtonPressed)
                    {
                        initialCursorPosition = mouseState.Position;
                        initialWindowPosition = window.Position;
                    }

                    if (middleButtonPressed)
                    {
                        Vector2 targetPosition = initialWindowPosition
                            + mouseState.Position
                            - initialCursorPosition;

                        window.SetPosition(new Vector2Int((int)MathF.Round(targetPosition.X), (int)MathF.Round(targetPosition.Y)));
                    }

                    wasMiddleButtonPressed = middleButtonPressed;
                });
            }
            else if (window.SetDraggable(false))
            {
                Console.WriteLine("Active window dragging path: native window-manager dragging");
                Console.WriteLine("Hold Ctrl and drag with the left mouse button.");

                keyboardService.KeyDown += eventArgs =>
                {
                    if (eventArgs.Scancode == Scancode.LeftCtrl || eventArgs.Scancode == Scancode.RightCtrl)
                    {
                        window.SetDraggable(eventArgs.Keyboard.Ctrl);
                    }
                };

                keyboardService.KeyUp += eventArgs =>
                {
                    if (eventArgs.Scancode == Scancode.LeftCtrl || eventArgs.Scancode == Scancode.RightCtrl)
                    {
                        window.SetDraggable(eventArgs.Keyboard.Ctrl);
                    }
                };
            }
            else
            {
                Console.WriteLine("The platform does not let the window be dragged, as in the browser.");
            }

            Console.WriteLine("Right mouse button or Escape: quit");

            mouseService.ButtonPress += eventArgs =>
            {
                if (eventArgs.Button == MouseButton.Right)
                {
                    appControl.Quit();
                }
            };

            keyboardService.KeyDown += eventArgs =>
            {
                if (eventArgs.Key == VirtualKey.Escape)
                {
                    appControl.Quit();
                }
            };
        });
    }
}

internal sealed class ClearRenderer : IRenderer<BasicRenderContext>
{
    private readonly ColorTargetSettings _clearSettings;

    public ClearRenderer(LinearColor color)
    {
        _clearSettings = new ColorTargetSettings { ClearColorValue = color, LoadOperation = LoadOperation.Clear };
    }

    public void Render(BasicRenderContext renderContext)
    {
        using RenderPass renderPass = new RenderPassBuilder(renderContext.CommandBuffer)
            .AddColorTarget(renderContext.SwapchainTexture)
            .SetSharedColorTargetSettings(_clearSettings)
            .Build();
    }
}
