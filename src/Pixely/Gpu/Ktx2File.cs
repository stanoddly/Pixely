using System.Buffers.Binary;
using System.Text;

namespace Pixely.Gpu;

/// <summary>
/// The block-compressed layers of a KTX 2.0 file, https://registry.khronos.org/KTX/specs/2.0/ktxspec.v2.html. It reads only what
/// Pixely can upload, one mip level of BC7 without supercompression. It does not check the parts it has no use for, such as the
/// data format descriptor.
/// </summary>
internal sealed class Ktx2File
{
    // The identifier, 9 fields of 4 bytes and the index of the other sections. The level index follows, 24 bytes per level.
    private const int HeaderLength = 80;
    private const int LevelIndexEntryLength = 24;

    private const uint VkFormatBc7UnormBlock = 145;
    private const uint VkFormatBc7SrgbBlock = 146;

    private const int BlockSide = 4;

    private readonly byte[] _file;
    private readonly int _dataOffset;
    private readonly int _dataLength;

    private Ktx2File(byte[] file, int dataOffset, int dataLength, TextureFormat format, ShortSize size, ushort layerCount)
    {
        _file = file;
        _dataOffset = dataOffset;
        _dataLength = dataLength;
        Format = format;
        Size = size;
        LayerCount = layerCount;
    }

    /// <summary>The bytes every KTX 2.0 file starts with.</summary>
    public static ReadOnlySpan<byte> Identifier => [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    public TextureFormat Format { get; }

    public ShortSize Size { get; }

    /// <summary>0 for a file that does not hold a texture array. An array of one layer has 1.</summary>
    public ushort LayerCount { get; }

    /// <summary>The blocks of every layer, one layer after the other without padding.</summary>
    public ReadOnlySpan<byte> Data => _file.AsSpan(_dataOffset, _dataLength);

    /// <param name="file">The whole file, which starts with <see cref="Identifier"/>.</param>
    /// <param name="path">Names the file in exceptions.</param>
    public static Ktx2File Parse(byte[] file, string path)
    {
        if (file.Length < HeaderLength + LevelIndexEntryLength)
        {
            throw new InvalidDataException($"'{path}' is truncated: it ends within its header.");
        }

        uint vkFormat = ReadUInt32(file, 12);
        uint width = ReadUInt32(file, 20);
        uint height = ReadUInt32(file, 24);
        uint depth = ReadUInt32(file, 28);
        uint layerCount = ReadUInt32(file, 32);
        uint faceCount = ReadUInt32(file, 36);
        uint levelCount = ReadUInt32(file, 40);
        uint supercompressionScheme = ReadUInt32(file, 44);

        TextureFormat format = vkFormat switch
        {
            VkFormatBc7UnormBlock => TextureFormat.Bc7RgbaUnorm,
            VkFormatBc7SrgbBlock => TextureFormat.Bc7RgbaUnormSrgb,
            _ => throw new NotSupportedException($"'{path}' has the VkFormat {vkFormat}; only BC7 is supported, {VkFormatBc7UnormBlock} and {VkFormatBc7SrgbBlock}.")
        };

        if (supercompressionScheme != 0)
        {
            throw new NotSupportedException($"'{path}' has the supercompression scheme {supercompressionScheme}; supercompression is not supported.");
        }

        if (depth != 0)
        {
            throw new NotSupportedException($"'{path}' holds a 3D texture; only 2D textures and their arrays are supported.");
        }

        if (faceCount != 1)
        {
            throw new NotSupportedException($"'{path}' has {faceCount} faces; cubemaps are not supported.");
        }

        if (levelCount != 1)
        {
            throw new NotSupportedException($"'{path}' has {levelCount} mip levels; only a file with one level is supported.");
        }

        // Direct3D 12 refuses other sizes on some devices, and SDL's WebGPU backend rounds them up, which shifts what is sampled.
        if (!IsValidSide(width) || !IsValidSide(height))
        {
            throw new NotSupportedException($"'{path}' is {width}x{height} pixels; each side must be a multiple of {BlockSide} from {BlockSide} to {ushort.MaxValue / BlockSide * BlockSide}.");
        }

        if (layerCount > ushort.MaxValue)
        {
            throw new NotSupportedException($"'{path}' has {layerCount} layers; at most {ushort.MaxValue} are supported.");
        }

        CheckMetadata(file, path);

        ulong dataOffset = ReadUInt64(file, HeaderLength);
        ulong dataLength = ReadUInt64(file, HeaderLength + 8);
        ulong expectedLength = (ulong)format.CalculateSizeInBytes((int)width, (int)height) * Math.Max(layerCount, 1);
        if (dataLength != expectedLength)
        {
            throw new InvalidDataException($"'{path}' has {dataLength} bytes of texture data, but {width}x{height} pixels in {Math.Max(layerCount, 1)} layers need {expectedLength}.");
        }

        if (dataOffset < HeaderLength + LevelIndexEntryLength)
        {
            throw new InvalidDataException($"'{path}' has its texture data at byte {dataOffset}, within its header.");
        }

        if (!IsWithinFile(file, dataOffset, dataLength))
        {
            throw new InvalidDataException($"'{path}' is truncated: its texture data ends past the end of the file.");
        }

        return new Ktx2File(file, (int)dataOffset, (int)dataLength, format, new ShortSize((ushort)width, (ushort)height), (ushort)layerCount);
    }

    // Blocks cannot be flipped or have their channels swapped without unpacking them, so a file that asks for it would draw wrong.
    private static void CheckMetadata(byte[] file, string path)
    {
        uint metadataOffset = ReadUInt32(file, 56);
        uint metadataLength = ReadUInt32(file, 60);
        if (!IsWithinFile(file, metadataOffset, metadataLength))
        {
            throw new InvalidDataException($"'{path}' is truncated: its metadata ends past the end of the file.");
        }

        // Each entry is the length of its key and value, the key, a zero byte, the value, and padding to a multiple of 4.
        ReadOnlySpan<byte> metadata = file.AsSpan((int)metadataOffset, (int)metadataLength);
        while (metadata.Length > 0)
        {
            uint entryLength = metadata.Length < 4 ? uint.MaxValue : BinaryPrimitives.ReadUInt32LittleEndian(metadata);
            if (entryLength > metadata.Length - 4)
            {
                throw new InvalidDataException($"'{path}' has a metadata entry that ends past the end of the metadata.");
            }

            ReadOnlySpan<byte> entry = metadata.Slice(4, (int)entryLength);
            int keyLength = entry.IndexOf((byte)0);
            if (keyLength < 0)
            {
                throw new InvalidDataException($"'{path}' has a metadata entry whose key does not end.");
            }

            ReadOnlySpan<byte> key = entry[..keyLength];
            ReadOnlySpan<byte> value = entry[(keyLength + 1)..].TrimEnd((byte)0);
            if (key.SequenceEqual("KTXorientation"u8) && !value.SequenceEqual("rd"u8))
            {
                throw new NotSupportedException($"'{path}' has the KTXorientation '{Encoding.UTF8.GetString(value)}'; only 'rd', the first row at the top, is supported.");
            }

            if (key.SequenceEqual("KTXswizzle"u8) && !value.SequenceEqual("rgba"u8))
            {
                throw new NotSupportedException($"'{path}' has the KTXswizzle '{Encoding.UTF8.GetString(value)}'; only 'rgba' is supported.");
            }

            long paddedLength = 4 + (((long)entryLength + 3) & ~3L);
            metadata = metadata[(int)Math.Min(paddedLength, metadata.Length)..];
        }
    }

    private static bool IsValidSide(uint side) => side is > 0 and <= ushort.MaxValue && side % BlockSide == 0;

    private static bool IsWithinFile(byte[] file, ulong offset, ulong length) => offset <= (ulong)file.Length && length <= (ulong)file.Length - offset;

    private static uint ReadUInt32(byte[] file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));

    private static ulong ReadUInt64(byte[] file, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(offset));
}
