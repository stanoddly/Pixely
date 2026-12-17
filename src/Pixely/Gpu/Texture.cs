using System.Numerics;
using Pixely.Utilities;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Gpu;

public abstract class Texture: IDisposable, IGpuMemorySized
{
    internal Pointer<SDL_GPUTexture> SdlGpuTexture { get; set; }
    internal bool IsDisposed => SdlGpuTexture.IsNull;
    public TextureFormat Format { get; }
    public ShortSize Size { get; }
    public long SizeInBytes { get; }
    public TextureUsage Usage { get; }
    public SampleCount SampleCount { get; }

    /// <summary>The number of mip levels: 1, or the full chain down to 1 x 1 for a texture created with generated mipmaps.</summary>
    public ushort LevelCount { get; }

    internal Texture(Pointer<SDL_GPUTexture> sdlGpuTexture, ShortSize size, TextureFormat format, long sizeInBytes, TextureUsage usage, SampleCount sampleCount = SampleCount.Count1, ushort levelCount = 1)
    {
        SdlGpuTexture = sdlGpuTexture;
        Size = size;
        Format = format;
        SizeInBytes = sizeInBytes;
        Usage = usage;
        SampleCount = sampleCount;
        LevelCount = levelCount;
    }

    public Vector4 CalculateTextureRegionUVs(ShortRectangle sourceRectangle, SpriteFlip flip = SpriteFlip.None)
    {
        float left = sourceRectangle.X;
        float top = sourceRectangle.Y;
        float right = sourceRectangle.X + sourceRectangle.Width;
        float bottom = sourceRectangle.Y + sourceRectangle.Height;

        (ushort width, ushort height) = Size;

        float u0 = left / width;
        float v0 = top / height;
        float u1 = right / width;
        float v1 = bottom / height;

        if ((flip & SpriteFlip.Horizontal) != 0)
        {
            (u0, u1) = (u1, u0);
        }

        if ((flip & SpriteFlip.Vertical) != 0)
        {
            (v0, v1) = (v1, v0);
        }

        return new Vector4(u0, v0, u1, v1);
    }

    internal void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(Texture));
        }
    }

    public abstract void Dispose();
}

public class UserTexture: Texture
{
    private readonly GpuDevice _gpuDevice;

    // Every sample is stored, so a multisampled texture takes that many times the memory. SampleCount's values are SDL's, the base-2 logarithm of the count.
    internal UserTexture(GpuDevice gpuDevice, Pointer<SDL_GPUTexture> sdlGpuTexture, ShortSize size, TextureFormat format, TextureUsage usage, SampleCount sampleCount = SampleCount.Count1, ushort levelCount = 1)
        : base(sdlGpuTexture, size, format, CalculateSizeInBytes(format, size, levelCount) << (int)sampleCount, usage, sampleCount, levelCount)
    {
        _gpuDevice = gpuDevice;
    }

    // Each level halves the one above with each side floored at 1, so a 1024 x 1 chain takes nearly twice its first level, not 4/3.
    private static long CalculateSizeInBytes(TextureFormat format, ShortSize size, ushort levelCount)
    {
        long sizeInBytes = 0;
        for (int level = 0; level < levelCount; level++)
        {
            sizeInBytes += format.CalculateSizeInBytes(Math.Max(size.Width >> level, 1), Math.Max(size.Height >> level, 1));
        }

        return sizeInBytes;
    }

    public override void Dispose()
    {
        _gpuDevice.ReleaseTexture(this);
    }
}

// Aliases the backing texture's native handle without taking ownership of it.
internal sealed class BorrowedTexture : Texture
{
    internal BorrowedTexture(Texture backingTexture)
        : base(backingTexture.SdlGpuTexture, backingTexture.Size, backingTexture.Format, backingTexture.SizeInBytes, backingTexture.Usage, backingTexture.SampleCount, backingTexture.LevelCount)
    {
    }

    // A borrowed handle never owns or invalidates the shared native texture.
    public override void Dispose() { }

    internal void Invalidate() => SdlGpuTexture = Pointer<SDL_GPUTexture>.Null;
}

public class SwapchainTexture : Texture
{
    // SDL creates a window's swapchain textures as color targets only.
    internal SwapchainTexture(Pointer<SDL_GPUTexture> sdlGpuTexture, ShortSize size, TextureFormat format, TextureUsage usage = TextureUsage.ColorTarget)
        : base(sdlGpuTexture, size, format, format.CalculateSizeInBytes(size.Width, size.Height), usage)
    {
    }

    public override void Dispose()
    {
    }
}
