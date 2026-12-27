using System.Diagnostics.CodeAnalysis;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Headless;

namespace Pixely.Tests;

// A window without a platform. It starts at the size, density and scale it is created with, and a test sets what its getters
// return afterwards. Members no test needs throw.
internal sealed class FixedWindow : Window
{
    internal FixedWindow(ViewScope viewScope, ShortSize renderSize = default, float pixelDensity = 1, float displayScale = 1)
        : base(viewScope, new FixedStepFrameClock(), new PlatformInfo((string?)null), WindowCloseBehavior.QuitApplication, renderSize, pixelDensity, displayScale)
    {
        RenderSize = renderSize;
        Density = pixelDensity;
        Scale = displayScale;
    }

    public override ShortSize RenderSizeInPixels => RenderSize;

    public override float PixelDensity => Density;

    public override float DisplayScale => Scale;

    internal ShortSize RenderSize { get; set; }

    internal float Density { get; set; }

    internal float Scale { get; set; }

    // On no display, as while the only monitor is disconnected.
    public override bool TryGetDisplay([NotNullWhen(true)] out Display? display)
    {
        display = null;
        return false;
    }

    public override Size<uint> Size
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override TextureFormat ColorTargetFormat => throw new NotSupportedException();

    public override bool IsMouseGrabbed => false;

    public override bool IsRelativeMouseMode => false;

    public override bool IsAlwaysOnTop => false;

    public override bool IsBorderless => false;

    public override bool IsVisible => true;

    public override bool IsRenderable => Renderable;

    internal bool Renderable { get; set; } = true;

    internal override double RefreshRate => DisplayRefreshRate;

    internal double DisplayRefreshRate { get; set; }

    public override bool IsDraggable => false;

    public override Vector2Int Position => default;

    internal override bool IsTextInputActive => false;

    public override bool Sync() => true;

    public override bool Show() => true;

    public override bool Hide() => true;

    public override bool Raise() => true;

    public override bool Minimize() => false;

    public override bool SetMouseGrab(bool grabbed) => throw new NotSupportedException();

    public override bool SetRelativeMouseMode(bool enabled) => throw new NotSupportedException();

    public override bool SetAlwaysOnTop(bool alwaysOnTop) => throw new NotSupportedException();

    public override bool SetBorderless(bool borderless) => throw new NotSupportedException();

    public override bool SetDraggable(bool draggable) => throw new NotSupportedException();

    public override bool SetHitTest(Func<Vector2Int, HitTestResult>? callback) => throw new NotSupportedException();

    public override bool SetPosition(Vector2Int position) => throw new NotSupportedException();

    internal override void SetShapeCore(BitMask? shape)
    {
    }

    public override bool TryWaitAndAcquireSwapchainTexture(CommandBuffer commandBuffer, out SwapchainTexture swapchainTexture) => throw new NotSupportedException();

    public override bool SetFullscreenBorderless(bool fullscreen) => throw new NotSupportedException();

    public override bool SetIcon(Image icon) => true;

    internal override void ShowModalMessageBoxCore(MessageBoxSeverity severity, string title, string message) => throw new NotSupportedException();

    internal override FileDialogResult ShowModalOpenFileDialogCore(IReadOnlyList<FileDialogFilter> filters, string? defaultLocation, bool allowMany) => throw new NotSupportedException();

    internal override FileDialogResult ShowModalSaveFileDialogCore(IReadOnlyList<FileDialogFilter> filters, string? defaultLocation) => throw new NotSupportedException();

    internal override void StartTextInput() => throw new NotSupportedException();

    internal override void StopTextInput() => throw new NotSupportedException();

    public override void Dispose()
    {
    }
}
