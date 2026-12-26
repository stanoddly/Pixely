using Pixely.Gpu;
using Pixely.Utilities;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely;

/// <summary>
/// A window whose frames are presented through the swapchain of the GPU device it is claimed for. Without a GPU device, when
/// the app registers no rendering, it has no swapchain, and <see cref="ColorTargetFormat"/> and
/// <see cref="TryWaitAndAcquireSwapchainTexture"/> throw.
/// </summary>
public sealed partial class SwapchainWindow : NativeWindow
{
    internal Pointer<SDL_GPUDevice> SdlGpuDevice { get; }

    internal SwapchainWindow(
        ViewScope viewScope,
        Pointer<SDL_Window> sdlWindow,
        Pointer<SDL_GPUDevice> sdlGpuDevice,
        uint sdlId,
        PixelyFrameClock frameClock,
        PlatformInfo platformInfo,
        WindowCloseBehavior closeBehavior)
        : base(viewScope, sdlWindow, sdlId, frameClock, platformInfo, closeBehavior, ReadDisplayScale(sdlWindow))
    {
        SdlGpuDevice = sdlGpuDevice;
    }

    internal override double RefreshRate
    {
        get
        {
            if (SdlGpuDevice.IsNull)
            {
                return 0;
            }

            unsafe
            {
                SDL_DisplayID displayId = SDL_GetDisplayForWindow(SdlWindow);
                SDL_DisplayMode* mode = displayId == 0 ? null : SDL_GetCurrentDisplayMode(displayId);
                // The fraction is exact, while SDL rounds refresh_rate to two decimals. SDL leaves it 0 when the rate is unknown.
                return mode == null || mode->refresh_rate_denominator == 0 ? 0 : (double)mode->refresh_rate_numerator / mode->refresh_rate_denominator;
            }
        }
    }

    public override TextureFormat ColorTargetFormat
    {
        get
        {
            ThrowIfNoGpuDevice();
            unsafe
            {
                return (TextureFormat)SDL_GetGPUSwapchainTextureFormat(SdlGpuDevice, SdlWindow);
            }
        }
    }

    public override bool TryWaitAndAcquireSwapchainTexture(CommandBuffer commandBuffer, out SwapchainTexture swapchainTexture)
    {
        ThrowIfNoGpuDevice();
        swapchainTexture = default!;
        uint width, height;

        unsafe
        {
            SDL_GPUTexture* swapchainTexturePointer;
            // A swapchain window is claimed only for the SDL device, so its command buffers are SDL ones.
            if (!AcquireSwapchainTexture(((SdlCommandBuffer)commandBuffer).Pointer, &swapchainTexturePointer, &width, &height))
            {
                throw new PixelyInitializationException($"{AcquireSwapchainTextureCall} failed: {SdlError.GetError()}");
            }

            if (swapchainTexturePointer == null)
            {
                return false;
            }

            TextureFormat textureFormat = (TextureFormat)SDL_GetGPUSwapchainTextureFormat(SdlGpuDevice, SdlWindow);

            swapchainTexture = new SwapchainTexture(swapchainTexturePointer, new ShortSize((ushort)width, (ushort)height), textureFormat);
        }

        return true;
    }

    public override void Dispose()
    {
        unsafe
        {
            if (!SdlGpuDevice.IsNull)
            {
                SDL_ReleaseWindowFromGPUDevice(SdlGpuDevice, SdlWindow);
            }
        }

        base.Dispose();
    }

    private void ThrowIfNoGpuDevice()
    {
        if (SdlGpuDevice.IsNull)
        {
            throw new InvalidOperationException("The window has no GPU device. Register rendering with UseDefaultRendering or call UseGpu().");
        }
    }
}
