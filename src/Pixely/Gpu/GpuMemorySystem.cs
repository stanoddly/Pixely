using System.Runtime.CompilerServices;
using Pixely.Content;
using Pixely.Utilities;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Gpu;

public class GpuMemorySystem: ICopyPass
{
    private readonly GpuDevice _gpuDevice;
    private readonly UploadTransferBuffer _uploadTransferBuffer;

    // Uploads are recorded from the update phase until the render phase submits them, into a command buffer of this class's own.
    private CommandBuffer? _commandBuffer;
    private CopyPass? _copyPass;

    // Textures created with mipmaps since the last submit. SDL generates mipmaps outside of any pass, and the copy pass stays
    // open until the submit, so the submit generates them once it has ended the copy pass.
    private readonly List<Texture> _texturesToGenerateMipmapsFor = new();

    public GpuMemorySystem(GpuDevice gpuDevice) : this(gpuDevice, false)
    {
    }

    internal GpuMemorySystem(GpuDevice gpuDevice, bool waitsForUploads)
    {
        _gpuDevice = gpuDevice;
        _uploadTransferBuffer = new UploadTransferBuffer(gpuDevice);
        WaitsForUploads = waitsForUploads;
    }

    // Whether Submit() returns only once the uploads have finished on the GPU, see PixelyConfig.UploadWait.
    internal bool WaitsForUploads { get; }

    public bool IsEmpty => _copyPass == null || _copyPass.IsEmpty;

    private CopyPass GetOrCreateCopyPass()
    {
        if (_copyPass == null)
        {
            _commandBuffer ??= _gpuDevice.AcquireCommandBuffer();
            // A failure keeps the command buffer, so the next upload begins the copy pass on it again.
            _copyPass = _commandBuffer.BeginCopyPassCore(_uploadTransferBuffer);
        }

        return _copyPass;
    }

    public GpuVertexBuffer<TVertexType> CreateVertexBuffer<TVertexType>(ReadOnlySpan<TVertexType> vertices) where TVertexType : unmanaged, IVertexType
    {
        return GetOrCreateCopyPass().CreateVertexBuffer(vertices);
    }

    public GpuVertexBuffer<TVertexType> CreateVertexBuffer<TVertexType>(Shape<TVertexType> shape) where TVertexType : unmanaged, IVertexType
    {
        return GetOrCreateCopyPass().CreateVertexBuffer(shape);
    }

    public void UpdateVertexBuffer<TVertexType>(GpuVertexBuffer<TVertexType> vertexBuffer, ReadOnlySpan<TVertexType> vertices) where TVertexType : unmanaged, IVertexType
    {
        GetOrCreateCopyPass().UpdateVertexBuffer(vertexBuffer, vertices);
    }

    public GpuIndexBuffer CreateIndexBuffer(ReadOnlySpan<ushort> indices)
    {
        return GetOrCreateCopyPass().CreateIndexBuffer(indices);
    }

    public GpuIndexBuffer CreateIndexBuffer(ReadOnlySpan<uint> indices)
    {
        return GetOrCreateCopyPass().CreateIndexBuffer(indices);
    }

    public void UpdateIndexBuffer(GpuIndexBuffer indexBuffer, ReadOnlySpan<ushort> indices)
    {
        GetOrCreateCopyPass().UpdateIndexBuffer(indexBuffer, indices);
    }

    public void UpdateIndexBuffer(GpuIndexBuffer indexBuffer, ReadOnlySpan<uint> indices)
    {
        GetOrCreateCopyPass().UpdateIndexBuffer(indexBuffer, indices);
    }

    public GpuStorageBuffer<T> CreateStorageBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        return GetOrCreateCopyPass().CreateStorageBuffer(data);
    }

    /// <summary>Creates a storage buffer of <paramref name="length"/> elements with undefined contents, without an upload. A compute shader writes it, or <see cref="UpdateStorageBuffer{T}"/> fills it.</summary>
    public GpuStorageBuffer<T> CreateStorageBuffer<T>(int length, StorageBufferUsage usage) where T : unmanaged
    {
        uint sizeBytes = GpuStorageBuffer<T>.ValidateAllocationSize(length, nameof(length));

        const StorageBufferUsage allUsages = StorageBufferUsage.GraphicsStorageRead | StorageBufferUsage.ComputeStorageRead | StorageBufferUsage.ComputeStorageWrite;
        if (usage == 0 || (usage & ~allUsages) != 0)
        {
            throw new ArgumentException($"A storage buffer needs one or more of {allUsages}, but the usage is '{usage}'.", nameof(usage));
        }

        Pointer<SDL_GPUBuffer> rawBuffer = _gpuDevice.CreateBufferCore((SDL_GPUBufferUsageFlags)usage, sizeBytes, (uint)Unsafe.SizeOf<T>());

        GpuStorageBuffer<T> storageBuffer = new GpuStorageBuffer<T>(_gpuDevice, rawBuffer, length, usage);
        _gpuDevice.RegisterStorageBuffer(storageBuffer);
        return storageBuffer;
    }

    public void UpdateStorageBuffer<T>(GpuStorageBuffer<T> storageBuffer, ReadOnlySpan<T> data) where T : unmanaged
    {
        GetOrCreateCopyPass().UpdateStorageBuffer(storageBuffer, data);
    }

    /// <summary>Creates a sampled <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> texture from 4-byte R, G, B, A pixels, so sampling returns linear light.</summary>
    public Texture CreateTexture(Image image)
    {
        return GetOrCreateCopyPass().CreateTexture(image);
    }

    /// <summary>Creates a sampled texture with <paramref name="format"/>, <see cref="TextureFormat.R8G8B8A8Unorm"/> for data or <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> for color, from 4-byte R, G, B, A pixels.</summary>
    public Texture CreateTexture(Image image, TextureFormat format)
    {
        return GetOrCreateCopyPass().CreateTexture(image, format);
    }

    /// <summary>
    /// Creates a sampled <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> texture from 4-byte R, G, B, A pixels, with the full
    /// chain of mipmaps when <paramref name="generateMipmaps"/> is true. See <see cref="CreateTexture(Image, TextureFormat, bool)"/>.
    /// </summary>
    public Texture CreateTexture(Image image, bool generateMipmaps)
    {
        return CreateTexture(image, TextureFormat.R8G8B8A8UnormSrgb, generateMipmaps);
    }

    /// <summary>
    /// Creates a sampled texture with <paramref name="format"/>, <see cref="TextureFormat.R8G8B8A8Unorm"/> for data or
    /// <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> for color, from 4-byte R, G, B, A pixels. With
    /// <paramref name="generateMipmaps"/> it has the full chain of mipmaps down to 1 x 1, which the GPU generates from the image
    /// when <see cref="Submit"/> submits the upload, see docs/textures.md. A chain of more than one level makes it also a color target.
    /// A sampler reads past the first level only up to its <see cref="SamplerConfig.MaxLod"/>.
    /// </summary>
    public Texture CreateTexture(Image image, TextureFormat format, bool generateMipmaps)
    {
        Texture texture = GetOrCreateCopyPass().CreateTexture(image, format, generateMipmaps);
        if (texture.LevelCount > 1)
        {
            _texturesToGenerateMipmapsFor.Add(texture);
        }

        return texture;
    }

    /// <summary>Creates a sampled <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> texture array, one layer per image.</summary>
    public TextureArray CreateTextureArray(ReadOnlySpan<Image> images)
    {
        return GetOrCreateCopyPass().CreateTextureArray(images);
    }

    /// <summary>Creates a sampled texture array with <paramref name="format"/>, <see cref="TextureFormat.R8G8B8A8Unorm"/> for data or <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> for color, one layer per image.</summary>
    public TextureArray CreateTextureArray(ReadOnlySpan<Image> images, TextureFormat format)
    {
        return GetOrCreateCopyPass().CreateTextureArray(images, format);
    }

    // Data in the texture's own format, which can be block-compressed, as the GPU stores it.
    internal Texture CreateTexture(ReadOnlySpan<byte> data, ShortSize size, TextureFormat format)
    {
        return GetOrCreateCopyPass().CreateTexture(data, size, format);
    }

    // The layers follow one another in the data without padding.
    internal TextureArray CreateTextureArray(ReadOnlySpan<byte> data, ShortSize size, ushort layerCount, TextureFormat format)
    {
        return GetOrCreateCopyPass().CreateTextureArray(data, size, layerCount, format);
    }

    // Nothing consumes uploads once the app tears down and the device is destroyed next, so a pending command buffer is cancelled
    // rather than submitted; submitting would make the device destruction wait for work nobody reads.
    public void Dispose()
    {
        if (_commandBuffer != null)
        {
            _copyPass?.End();
            _copyPass = null;
            _commandBuffer.Cancel();
            _commandBuffer = null;
        }

        _texturesToGenerateMipmapsFor.Clear();

        _uploadTransferBuffer.Dispose();
    }

    // The V3DV driver of the Raspberry Pi 5 bins a draw, sorting its triangles into screen tiles, before an upload submitted ahead
    // of it has finished, although SDL ends the copy with the barrier Vulkan requires. A buffer updated every frame then leaves
    // holes in the tiles its triangles have moved into. Automatic waits there only: elsewhere a wait just stalls the CPU.
    internal static bool ShouldWaitForUploads(UploadWait uploadWait, string? nativeDriverName)
    {
        return uploadWait switch
        {
            UploadWait.Automatic => nativeDriverName != null && nativeDriverName.StartsWith("V3DV", StringComparison.Ordinal),
            UploadWait.On => true,
            UploadWait.Off => false,
            _ => throw new ArgumentOutOfRangeException(nameof(uploadWait), uploadWait, "Unknown upload wait")
        };
    }

    /// <summary>
    /// Submits the uploads recorded since the last submit. Uploads run only once this is called: a command buffer submitted
    /// earlier that reads a buffer updated since the last submit reads undefined contents. Render coordinators call this
    /// every frame, after the renderers and before the frame's own command buffer, except in the browser on a frame that gets
    /// no swapchain texture: there the uploads wait for the next drawn frame. Call it yourself before submitting any
    /// other command buffer that reads updated buffers. An app without window rendering must always call it itself: until
    /// then every update of a buffer cycles it into a new copy, because the unsubmitted uploads keep the earlier copies in use.
    /// With <see cref="PixelyConfig.UploadWait"/> on, which is the default on the Raspberry Pi's V3DV driver, it returns only
    /// once the uploads have finished on the GPU.
    /// </summary>
    public void Submit()
    {
        if (_commandBuffer == null)
        {
            return;
        }

        _copyPass?.End();
        _copyPass = null;
        CommandBuffer commandBuffer = _commandBuffer;
        _commandBuffer = null;

        // The list goes with the command buffer, which cannot be submitted again, so a failure does not leave a texture for the
        // next submit to generate a second time. A texture disposed since its creation has no handle left to generate.
        try
        {
            foreach (Texture texture in _texturesToGenerateMipmapsFor)
            {
                if (!texture.IsDisposed)
                {
                    commandBuffer.GenerateMipmaps(texture);
                }
            }
        }
        finally
        {
            _texturesToGenerateMipmapsFor.Clear();
        }

#if !BROWSER
        // The fence signals once the uploads have finished, so the frame submitted after this cannot start before them.
        if (WaitsForUploads)
        {
            using (GpuFence fence = commandBuffer.SubmitAndAcquireFence())
            {
                _gpuDevice.WaitForFences([fence]);
            }

            return;
        }
#endif

        commandBuffer.Submit();
    }
}
