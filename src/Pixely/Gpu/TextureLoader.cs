using Pixely.Content;

namespace Pixely.Gpu;

/// <summary>
/// Loads sampled textures. A path names an image, such as a PNG, or a KTX 2.0 file, which <see cref="Load(string)"/> recognizes by
/// its first bytes. A KTX 2.0 file fixes its format and has no mipmaps, so a method that is asked for another format or for
/// mipmaps throws <see cref="NotSupportedException"/>, see docs/textures.md.
/// </summary>
public interface ITextureLoader
{
    /// <summary>Loads an image as <see cref="TextureFormat.R8G8B8A8UnormSrgb"/>, or a KTX 2.0 file in its own format.</summary>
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
    /// Loads a sampled texture array from a KTX 2.0 file that holds all its layers, in the file's own format, see docs/textures.md.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is malformed.</exception>
    /// <exception cref="NotSupportedException">The file holds no texture array or something else the loader does not support, or the device lacks the file's format.</exception>
    TextureArray LoadArray(string path);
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
        return LoadFile(path, null, false);
    }

    public Texture Load(Image image)
    {
        return _gpuMemorySystem.CreateTexture(image);
    }

    public Texture Load(string path, TextureFormat format)
    {
        return LoadFile(path, format, false);
    }

    public Texture Load(Image image, TextureFormat format)
    {
        return _gpuMemorySystem.CreateTexture(image, format);
    }

    public Texture Load(string path, bool generateMipmaps)
    {
        return LoadFile(path, null, generateMipmaps);
    }

    public Texture Load(Image image, bool generateMipmaps)
    {
        return _gpuMemorySystem.CreateTexture(image, generateMipmaps);
    }

    public Texture Load(string path, TextureFormat format, bool generateMipmaps)
    {
        return LoadFile(path, format, generateMipmaps);
    }

    public Texture Load(Image image, TextureFormat format, bool generateMipmaps)
    {
        return _gpuMemorySystem.CreateTexture(image, format, generateMipmaps);
    }

    public TextureArray LoadArray(string path)
    {
        ContentFile contentFile = _contentSource.GetFile(path);
        if (!contentFile.StartsWith(Ktx2File.Identifier))
        {
            throw new NotSupportedException($"'{path}' is not a KTX 2.0 file, the only kind that holds a texture array; load an image with {nameof(Load)}.");
        }

        Ktx2File file = ReadKtx2File(contentFile, path);
        if (file.LayerCount == 0)
        {
            throw new NotSupportedException($"'{path}' holds a single texture; load it with {nameof(Load)}.");
        }

        ThrowIfFormatNotSupported(file, path, TextureType.TwoDArray);
        return _gpuMemorySystem.CreateTextureArray(file.Data, file.Size, file.LayerCount, file.Format);
    }

    // Without a format, an image is sRGB color and a KTX 2.0 file has its own.
    private Texture LoadFile(string path, TextureFormat? format, bool generateMipmaps)
    {
        // An app's own image loader can serve paths that the content source does not have.
        if (_contentSource.TryGetFile(path, out ContentFile? contentFile) && contentFile.StartsWith(Ktx2File.Identifier))
        {
            return LoadKtx2(contentFile, path, format, generateMipmaps);
        }

        using Image image = _imageLoader.Load(path);
        return Load(image, format ?? TextureFormat.R8G8B8A8UnormSrgb, generateMipmaps);
    }

    private Texture LoadKtx2(ContentFile contentFile, string path, TextureFormat? format, bool generateMipmaps)
    {
        if (generateMipmaps)
        {
            throw new NotSupportedException($"'{path}' is a KTX 2.0 file, whose block-compressed texture cannot get generated mipmaps.");
        }

        Ktx2File file = ReadKtx2File(contentFile, path);
        if (file.LayerCount != 0)
        {
            throw new NotSupportedException($"'{path}' holds a texture array; load it with {nameof(LoadArray)}.");
        }

        if (format != null && format != file.Format)
        {
            throw new NotSupportedException($"'{path}' has the texture format {file.Format} and cannot be loaded as {format}.");
        }

        ThrowIfFormatNotSupported(file, path, TextureType.TwoD);
        return _gpuMemorySystem.CreateTexture(file.Data, file.Size, file.Format);
    }

    private static Ktx2File ReadKtx2File(ContentFile contentFile, string path)
    {
        using Stream stream = contentFile.Open();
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
