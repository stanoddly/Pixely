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

    /// <summary>
    /// Loads a sampled BC7 texture from a KTX 2.0 file. Its blocks go to the GPU as they are, and the file chooses between
    /// <see cref="TextureFormat.Bc7RgbaUnorm"/> and <see cref="TextureFormat.Bc7RgbaUnormSrgb"/>, see docs/textures.md. Ask
    /// <see cref="GpuDevice.IsTextureFormatSupported"/> first whether the device takes the format.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is malformed.</exception>
    /// <exception cref="NotSupportedException">The file holds a texture array or something else the loader does not support, or the device lacks the file's format.</exception>
    Texture LoadKtx2(string path);

    /// <summary>Loads a sampled BC7 texture array from a KTX 2.0 file that holds all its layers. See <see cref="LoadKtx2"/>.</summary>
    /// <exception cref="InvalidDataException">The file is malformed.</exception>
    /// <exception cref="NotSupportedException">The file holds no texture array or something else the loader does not support, or the device lacks the file's format.</exception>
    TextureArray LoadKtx2Array(string path);
}

public class TextureLoader : ITextureLoader
{
    private readonly IImageLoader _imageLoader;
    private readonly GpuMemorySystem _gpuMemorySystem;
    private readonly ContentSource _contentSource;
    private readonly GpuDevice _gpuDevice;

    public TextureLoader(IImageLoader imageLoader, GpuMemorySystem gpuMemorySystem, ContentSource contentSource, GpuDevice gpuDevice)
    {
        _imageLoader = imageLoader;
        _gpuMemorySystem = gpuMemorySystem;
        _contentSource = contentSource;
        _gpuDevice = gpuDevice;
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

    public Texture LoadKtx2(string path)
    {
        Ktx2File file = ReadKtx2File(path);
        if (file.LayerCount != 0)
        {
            throw new NotSupportedException($"'{path}' holds a texture array; load it with {nameof(LoadKtx2Array)}.");
        }

        ThrowIfFormatNotSupported(file, path, TextureType.TwoD);
        return _gpuMemorySystem.CreateTexture(file.Data, file.Size, file.Format);
    }

    public TextureArray LoadKtx2Array(string path)
    {
        Ktx2File file = ReadKtx2File(path);
        if (file.LayerCount == 0)
        {
            throw new NotSupportedException($"'{path}' holds no texture array; load it with {nameof(LoadKtx2)}.");
        }

        ThrowIfFormatNotSupported(file, path, TextureType.TwoDArray);
        return _gpuMemorySystem.CreateTextureArray(file.Data, file.Size, file.LayerCount, file.Format);
    }

    private Ktx2File ReadKtx2File(string path)
    {
        using Stream stream = _contentSource.OpenStream(path);
        byte[] file = new byte[stream.Length];
        stream.ReadExactly(file);
        return Ktx2File.Parse(file, path);
    }

    private void ThrowIfFormatNotSupported(Ktx2File file, string path, TextureType type)
    {
        if (!_gpuDevice.IsTextureFormatSupported(file.Format, type, TextureUsage.Sampler))
        {
            throw new NotSupportedException($"'{path}' has the texture format {file.Format}, which this GPU does not support.");
        }
    }
}
