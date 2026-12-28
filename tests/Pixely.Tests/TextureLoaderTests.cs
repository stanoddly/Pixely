using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Testing;

namespace Pixely.Tests;

public class TextureLoaderTests
{
    private const string Path = "textures/picture.ktx2";

    // An array of two 8 x 4 layers, two BC7 blocks each: red and green, then blue and white. Written by Khronos's ktx 4.4.2 with
    // "ktx create --raw --format BC7_SRGB_BLOCK --width 8 --height 4 --layers 2".
    private const string ArrayFile = "q0tUWCAyMLsNChoKkgAAAAEAAAAIAAAABAAAAAAAAAACAAAAAQAAAAEAAAAAAAAAaAAAACwAAACUAAAAMAAAAAAAAAAAAAAAAAAAAAAAAADQAAAAAAAAAEAAAAAAAAAAQAAAAAAAAAAsAAAAAAAAAAIAKACGAQIAAwMAABAAAAAAAAAAAAB/AAAAAAAAAAAA/////ywAAABLVFh3cml0ZXIAa3R4IGNyZWF0ZSB2NC40LjIgLyBsaWJrdHggdjQuNC4yAAAAAAAAAAAAAAAAACD/PwAAAPz/AwAAAAAAAAAgAMD/DwD8/wMAAAAAAAAAIAAAAPD///8DAAAAAAAAACD/////////AwAAAAAAAAA=";

    private const string Layer0 = "20FF3F000000FCFF03000000000000002000C0FF0F00FCFF0300000000000000";
    private const string Layer1 = "20000000F0FFFFFF030000000000000020FFFFFFFFFFFFFF0300000000000000";

    // One pixel.
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGMQaPjwHwAEpAKA9ht6wgAAAABJRU5ErkJggg==";

    // Offsets of the header's fields.
    private const int VkFormat = 12;
    private const int Width = 20;
    private const int Height = 24;
    private const int Depth = 28;
    private const int LayerCount = 32;
    private const int FaceCount = 36;
    private const int LevelCount = 40;
    private const int SupercompressionScheme = 44;
    private const int MetadataOffset = 56;
    private const int MetadataLength = 60;
    private const int DataOffset = 80;
    private const int DataLength = 88;

    private StubGpuDevice _device = null!;
    private GpuMemorySystem _gpuMemorySystem = null!;

    [SetUp]
    public void SetUp()
    {
        _device = StubGpuDevice.Create();
        _gpuMemorySystem = new GpuMemorySystem(_device);
    }

    [TearDown]
    public void TearDown()
    {
        _gpuMemorySystem.Dispose();
        _device.Dispose();
    }

    [Test]
    public void LoadArray_UploadsEachLayersBlocksUnchanged()
    {
        Gpu.TextureArray texture = CreateLoader(CreateFile()).LoadArray(Path);
        _gpuMemorySystem.Submit();

        Assert.Multiple(() =>
        {
            Assert.That(texture.Size, Is.EqualTo(new ShortSize(8, 4)));
            Assert.That(texture.LayerCount, Is.EqualTo(2));
            Assert.That(texture.Format, Is.EqualTo(TextureFormat.Bc7RgbaUnormSrgb));
            Assert.That(texture.SizeInBytes, Is.EqualTo(64));
            Assert.That(Convert.ToHexString(_device.ReadTexture(texture, 0)), Is.EqualTo(Layer0));
            Assert.That(Convert.ToHexString(_device.ReadTexture(texture, 1)), Is.EqualTo(Layer1));
        });
    }

    [Test]
    public void Load_OfAKtx2File_UploadsItsBlocksUnchanged()
    {
        Texture texture = CreateLoader(CreateSingleTextureFile()).Load(Path);
        _gpuMemorySystem.Submit();

        Assert.Multiple(() =>
        {
            Assert.That(texture.Size, Is.EqualTo(new ShortSize(8, 4)));
            Assert.That(Convert.ToHexString(_device.ReadTexture(texture)), Is.EqualTo(Layer0));
        });
    }

    [Test]
    public void LoadArray_OfAFileWithoutSrgb_IsUnorm()
    {
        Gpu.TextureArray texture = CreateLoader(CreateFile((VkFormat, 145))).LoadArray(Path);

        Assert.That(texture.Format, Is.EqualTo(TextureFormat.Bc7RgbaUnorm));
    }

    [Test]
    public void Load_OfAnArray_Throws()
    {
        AssertNotSupported(() => CreateLoader(CreateFile()).Load(Path), "LoadArray");
    }

    [Test]
    public void LoadArray_OfASingleTexture_Throws()
    {
        AssertNotSupported(() => CreateLoader(CreateSingleTextureFile()).LoadArray(Path), "load it with Load.");
    }

    // A device can support a format for 2D textures only, so each method asks about its own type.
    [Test]
    public void LoadArray_OnADeviceWithoutBc7Arrays_Throws()
    {
        using StubGpuDevice device = StubGpuDevice.Create(new StubGpuDeviceOptions { IsTextureFormatSupported = (_, type, _) => type != TextureType.TwoDArray });
        using GpuMemorySystem gpuMemorySystem = new(device);

        AssertNotSupported(() => CreateLoader(CreateFile(), device, gpuMemorySystem).LoadArray(Path), "Bc7RgbaUnormSrgb");
    }

    [Test]
    public void Load_OnADeviceWithoutBc7_Throws()
    {
        using StubGpuDevice device = StubGpuDevice.Create(new StubGpuDeviceOptions { IsTextureFormatSupported = (_, type, _) => type != TextureType.TwoD });
        using GpuMemorySystem gpuMemorySystem = new(device);

        AssertNotSupported(() => CreateLoader(CreateSingleTextureFile(), device, gpuMemorySystem).Load(Path), "Bc7RgbaUnormSrgb");
    }

    // 37 is VK_FORMAT_R8G8B8A8_UNORM, and 0 is what a Basis Universal file has. 65536 needs 17 bits, one more than Pixely's sizes have.
    [TestCase(VkFormat, 37u, "VkFormat 37")]
    [TestCase(VkFormat, 0u, "VkFormat 0")]
    [TestCase(SupercompressionScheme, 2u, "supercompression scheme 2")]
    [TestCase(Depth, 4u, "3D")]
    [TestCase(FaceCount, 6u, "cubemaps")]
    [TestCase(LevelCount, 2u, "2 mip levels")]
    [TestCase(Width, 6u, "6x4")]
    [TestCase(Height, 6u, "8x6")]
    [TestCase(Height, 0u, "8x0")]
    [TestCase(Width, 65536u, "65536x4")]
    [TestCase(LayerCount, 65536u, "65536 layers")]
    public void LoadArray_OfAnUnsupportedFile_Throws(int field, uint value, string reason)
    {
        AssertNotSupported(() => CreateLoader(CreateFile((field, value))).LoadArray(Path), reason);
    }

    [TestCase("KTXorientation", "ru")]
    [TestCase("KTXswizzle", "bgra")]
    public void LoadArray_OfAFileThatAsksToRearrangeItsPixels_Throws(string key, string value)
    {
        AssertNotSupported(() => CreateLoader(CreateFileWithMetadata(("KTXwriter", "me"), (key, value))).LoadArray(Path), $"{key} '{value}'");
    }

    [Test]
    public void LoadArray_OfAFileThatStatesTheDefaults_Loads()
    {
        byte[] file = CreateFileWithMetadata(("KTXorientation", "rd"), ("KTXswizzle", "rgba"));

        Assert.That(CreateLoader(file).LoadArray(Path).LayerCount, Is.EqualTo(2));
    }

    // Four bytes are fewer than the ones that tell a KTX 2.0 file.
    [Test]
    public void LoadArray_OfAnImage_Throws()
    {
        AssertNotSupported(() => CreateLoader([0x89, 0x50, 0x4E, 0x47]).LoadArray(Path), "load an image with Load.");
    }

    [Test]
    public void Load_OfAnImage_UploadsItsPixelsAsSrgb()
    {
        Texture texture = CreateLoader(Convert.FromBase64String(Png)).Load(Path);
        _gpuMemorySystem.Submit();

        Assert.That((texture.Format, Convert.ToHexString(_device.ReadTexture(texture))), Is.EqualTo((TextureFormat.R8G8B8A8UnormSrgb, "1080F0FF")));
    }

    // An app can register an image loader that makes its images or reads them from elsewhere.
    [Test]
    public void Load_OfAPathOnlyTheImageLoaderKnows_LoadsTheImage()
    {
        TextureLoader loader = new(new GeneratedImageLoader(), _gpuMemorySystem, DictionaryContentSource.Empty, _device);

        Assert.That(loader.Load("generated/red").Size, Is.EqualTo(new ShortSize(1, 1)));
    }

    [Test]
    public void Load_OfAKtx2FileInAZipArchive_Loads()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string archivePath = System.IO.Path.Combine(directory, "Content.pk3");
            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                using Stream entry = archive.CreateEntry(Path).Open();
                entry.Write(CreateSingleTextureFile());
            }

            using ZipContentSource contentSource = ZipContentSource.Create(archivePath);
            TextureLoader loader = new(new SdlImageLoader(contentSource), _gpuMemorySystem, contentSource, _device);

            Assert.That(loader.Load(Path).Format, Is.EqualTo(TextureFormat.Bc7RgbaUnormSrgb));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public void Load_OfAKtx2FileInTheFormatAskedFor_Loads()
    {
        Texture texture = CreateLoader(CreateSingleTextureFile()).Load(Path, TextureFormat.Bc7RgbaUnormSrgb);

        Assert.That(texture.Format, Is.EqualTo(TextureFormat.Bc7RgbaUnormSrgb));
    }

    [Test]
    public void Load_OfAKtx2FileInAnotherFormatThanAskedFor_Throws()
    {
        AssertNotSupported(() => CreateLoader(CreateSingleTextureFile()).Load(Path, TextureFormat.R8G8B8A8UnormSrgb), "cannot be loaded as R8G8B8A8UnormSrgb");
    }

    [Test]
    public void Load_OfAKtx2FileWithGeneratedMipmaps_Throws()
    {
        AssertNotSupported(() => CreateLoader(CreateSingleTextureFile()).Load(Path, true), "mipmaps");
    }

    // The default format of an image must not count as one the caller asked for.
    [Test]
    public void Load_OfAKtx2FileWithoutGeneratedMipmaps_Loads()
    {
        Texture texture = CreateLoader(CreateSingleTextureFile()).Load(Path, false);

        Assert.That(texture.Format, Is.EqualTo(TextureFormat.Bc7RgbaUnormSrgb));
    }

    // The header with the entry of the first level is 104 bytes long.
    [Test]
    public void LoadArray_OfAFileCutInItsHeader_Throws()
    {
        AssertMalformed(CreateFile()[..103], "header");
    }

    [Test]
    public void LoadArray_OfAFileCutInItsBlocks_Throws()
    {
        AssertMalformed(CreateFile()[..^1], "texture data");
    }

    [TestCase(LayerCount, 3u, "need 96")]
    [TestCase(DataLength, 48u, "48 bytes")]
    [TestCase(DataOffset, uint.MaxValue, "past the end")]
    [TestCase(DataOffset, 103u, "within its header")]
    [TestCase(MetadataLength, 1000u, "metadata")]
    // Cuts the only entry, which is 48 bytes long with its length.
    [TestCase(MetadataLength, 44u, "metadata entry")]
    [TestCase(MetadataLength, 2u, "metadata entry")]
    public void LoadArray_OfAFileWhoseHeaderDoesNotFitItsContents_Throws(int field, uint value, string reason)
    {
        AssertMalformed(CreateFile((field, value)), reason);
    }

    private void AssertMalformed(byte[] file, string reason)
    {
        InvalidDataException? exception = Assert.Throws<InvalidDataException>(() => CreateLoader(file).LoadArray(Path));
        Assert.That(exception!.Message, Does.Contain(Path).And.Contain(reason));
    }

    private static void AssertNotSupported(Action load, string reason)
    {
        NotSupportedException? exception = Assert.Throws<NotSupportedException>(load);
        Assert.That(exception!.Message, Does.Contain(Path).And.Contain(reason));
    }

    private TextureLoader CreateLoader(byte[] file) => CreateLoader(file, _device, _gpuMemorySystem);

    private static TextureLoader CreateLoader(byte[] file, GpuDevice device, GpuMemorySystem gpuMemorySystem)
    {
        Dictionary<string, ImmutableArray<ContentFile>> files = new() { ["textures"] = [new ByteContentFile(Path, file)] };
        DictionaryContentSource contentSource = new(files.ToFrozenDictionary(), FrozenDictionary<string, ImmutableArray<string>>.Empty);
        return new TextureLoader(new SdlImageLoader(contentSource), gpuMemorySystem, contentSource, device);
    }

    private static byte[] CreateFile(params (int Field, uint Value)[] changes)
    {
        byte[] file = Convert.FromBase64String(ArrayFile);
        foreach ((int field, uint value) in changes)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(field), value);
        }

        return file;
    }

    // The first layer alone, as a file that is not an array.
    private static byte[] CreateSingleTextureFile() => CreateFile((LayerCount, 0), (DataLength, 32), (DataLength + 8, 32))[..^32];

    private static byte[] CreateFileWithMetadata(params (string Key, string Value)[] entries)
    {
        List<byte> metadata = new();
        foreach ((string key, string value) in entries)
        {
            byte[] entry = Encoding.UTF8.GetBytes($"{key}\0{value}\0");
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, entry.Length);
            metadata.AddRange(length);
            metadata.AddRange(entry);
            metadata.AddRange(new byte[(4 - entry.Length % 4) % 4]);
        }

        byte[] file = CreateFile();
        return [.. CreateFile((MetadataOffset, (uint)file.Length), (MetadataLength, (uint)metadata.Count)), .. metadata];
    }

    private sealed class GeneratedImageLoader : IImageLoader
    {
        public Image Load(ReadOnlySpan<char> path) => new RawImage(new byte[4], new ShortSize(1, 1), PixelFormat.Abgr8888);
    }
}
