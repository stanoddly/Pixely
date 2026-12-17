using Pixely.Content;

namespace Pixely.Gpu;

public interface ICopyPass: IDisposable
{
    bool IsEmpty { get; }
    GpuVertexBuffer<TVertexType> CreateVertexBuffer<TVertexType>(ReadOnlySpan<TVertexType> vertices) where TVertexType: unmanaged, IVertexType;

    GpuVertexBuffer<TVertexType> CreateVertexBuffer<TVertexType>(Shape<TVertexType> shape)
        where TVertexType : unmanaged, IVertexType;

    /// <summary>Writes <paramref name="vertices"/> at the start of the buffer. The rest of the buffer is undefined afterwards. A render pass that bound the buffer before the update keeps drawing the previous contents until it binds the buffer again. The update runs when <see cref="GpuMemorySystem.Submit"/> submits it; a command buffer submitted before that reads undefined contents from the buffer.</summary>
    void UpdateVertexBuffer<TVertexType>(GpuVertexBuffer<TVertexType> vertexBuffer, ReadOnlySpan<TVertexType> vertices) where TVertexType: unmanaged, IVertexType;

    GpuIndexBuffer CreateIndexBuffer(ReadOnlySpan<ushort> indices);

    GpuIndexBuffer CreateIndexBuffer(ReadOnlySpan<uint> indices);

    /// <summary>Writes <paramref name="indices"/> at the start of the buffer. The rest of the buffer is undefined afterwards. A render pass that bound the buffer before the update keeps drawing the previous contents until it binds the buffer again. The update runs when <see cref="GpuMemorySystem.Submit"/> submits it; a command buffer submitted before that reads undefined contents from the buffer.</summary>
    void UpdateIndexBuffer(GpuIndexBuffer indexBuffer, ReadOnlySpan<ushort> indices);

    /// <summary>Writes <paramref name="indices"/> at the start of the buffer. The rest of the buffer is undefined afterwards. A render pass that bound the buffer before the update keeps drawing the previous contents until it binds the buffer again. The update runs when <see cref="GpuMemorySystem.Submit"/> submits it; a command buffer submitted before that reads undefined contents from the buffer.</summary>
    void UpdateIndexBuffer(GpuIndexBuffer indexBuffer, ReadOnlySpan<uint> indices);

    /// <summary>Creates a storage buffer with <paramref name="data"/> that graphics shaders can read, with the usage <see cref="StorageBufferUsage.GraphicsStorageRead"/>.</summary>
    GpuStorageBuffer<T> CreateStorageBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged;

    /// <summary>Creates a storage buffer of <paramref name="length"/> elements with undefined contents, without an upload. A compute shader writes it, or <see cref="UpdateStorageBuffer{T}"/> fills it.</summary>
    GpuStorageBuffer<T> CreateStorageBuffer<T>(int length, StorageBufferUsage usage) where T : unmanaged;

    /// <summary>Writes <paramref name="data"/> at the start of the buffer. The rest of the buffer is undefined afterwards. A render or compute pass that bound the buffer before the update, including a compute pass that began with it as a read-write buffer, keeps using the previous contents; bind the buffer again, or begin another compute pass, to use the update. The update runs when <see cref="GpuMemorySystem.Submit"/> submits it; a command buffer submitted before that reads undefined contents from the buffer.</summary>
    void UpdateStorageBuffer<T>(GpuStorageBuffer<T> storageBuffer, ReadOnlySpan<T> data) where T : unmanaged;

    Texture CreateTexture(Image image);
    Texture CreateTexture(Image image, TextureFormat format);

    /// <summary>
    /// Creates a sampled <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> texture, with the full chain of mipmaps when
    /// <paramref name="generateMipmaps"/> is true. See <see cref="GpuMemorySystem.CreateTexture(Image, TextureFormat, bool)"/>.
    /// </summary>
    Texture CreateTexture(Image image, bool generateMipmaps);

    /// <summary>
    /// Creates a sampled texture with <paramref name="format"/>, with the full chain of mipmaps when
    /// <paramref name="generateMipmaps"/> is true. See <see cref="GpuMemorySystem.CreateTexture(Image, TextureFormat, bool)"/>.
    /// </summary>
    Texture CreateTexture(Image image, TextureFormat format, bool generateMipmaps);
    TextureArray CreateTextureArray(ReadOnlySpan<Image> images);
    TextureArray CreateTextureArray(ReadOnlySpan<Image> images, TextureFormat format);
}
