using Pixely.Content;

namespace Pixely.Gpu;

public interface ITextureLoader
{
    Texture Load(string path);
    Texture Load(Image image);
    Texture Load(string path, TextureFormat format);
    Texture Load(Image image, TextureFormat format);

    /// <summary>
    /// Loads a sampled <see cref="TextureFormat.R8G8B8A8UnormSrgb"/> texture, with the full chain of mipmaps when
    /// <paramref name="generateMipmaps"/> is true. See <see cref="GpuMemorySystem.CreateTexture(Image, TextureFormat, bool)"/>.
    /// </summary>
    Texture Load(string path, bool generateMipmaps);

    /// <inheritdoc cref="Load(string, bool)"/>
    Texture Load(Image image, bool generateMipmaps);

    /// <summary>
    /// Loads a sampled texture with <paramref name="format"/>, with the full chain of mipmaps when
    /// <paramref name="generateMipmaps"/> is true. See <see cref="GpuMemorySystem.CreateTexture(Image, TextureFormat, bool)"/>.
    /// </summary>
    Texture Load(string path, TextureFormat format, bool generateMipmaps);

    /// <inheritdoc cref="Load(string, TextureFormat, bool)"/>
    Texture Load(Image image, TextureFormat format, bool generateMipmaps);
}

public class TextureLoader : ITextureLoader
{
    private readonly IImageLoader _imageLoader;
    private readonly GpuMemorySystem _gpuMemorySystem;

    public TextureLoader(IImageLoader imageLoader, GpuMemorySystem gpuMemorySystem)
    {
        _imageLoader = imageLoader;
        _gpuMemorySystem = gpuMemorySystem;
    }

    public Texture Load(string path)
    {
        using Image image = _imageLoader.Load(path);
        return Load(image);
    }

    public Texture Load(Image image)
    {
        return _gpuMemorySystem.CreateTexture(image);
    }

    public Texture Load(string path, TextureFormat format)
    {
        using Image image = _imageLoader.Load(path);
        return Load(image, format);
    }

    public Texture Load(Image image, TextureFormat format)
    {
        return _gpuMemorySystem.CreateTexture(image, format);
    }

    public Texture Load(string path, bool generateMipmaps)
    {
        return Load(path, TextureFormat.R8G8B8A8UnormSrgb, generateMipmaps);
    }

    public Texture Load(Image image, bool generateMipmaps)
    {
        return _gpuMemorySystem.CreateTexture(image, generateMipmaps);
    }

    public Texture Load(string path, TextureFormat format, bool generateMipmaps)
    {
        using Image image = _imageLoader.Load(path);
        return Load(image, format, generateMipmaps);
    }

    public Texture Load(Image image, TextureFormat format, bool generateMipmaps)
    {
        return _gpuMemorySystem.CreateTexture(image, format, generateMipmaps);
    }
}
