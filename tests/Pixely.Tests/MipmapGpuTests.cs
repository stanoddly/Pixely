using Pixely.Content;
using Pixely.Gpu;

namespace Pixely.Tests;

// Generates mipmaps on a real GPU and downloads the levels. CI has no GPU, so it runs only when asked for, on each backend the
// machine has: dotnet test --filter FullyQualifiedName~MipmapGpuTests. With GPU validation on, SDL logs its validation errors
// to the console, which the test output shows.
[Explicit("Needs a GPU")]
[NonParallelizable]
public class MipmapGpuTests
{
    private PixelyFactory? _factory;
    private GpuDevice? _device;
    private GpuMemorySystem? _gpuMemorySystem;

    [TearDown]
    public void TearDown()
    {
        _gpuMemorySystem?.Dispose();
        _device?.Dispose();
        _factory?.Dispose();
    }

    // Two black and two white texels average to linear 0.5, which sRGB encodes as 188. Averaging the encoded bytes gives 128.
    [TestCase(GpuBackend.Vulkan)]
    [TestCase(GpuBackend.Direct3D12)]
    [TestCase(GpuBackend.Metal)]
    public void GeneratedLevel_OfBlackAndWhiteSrgbTexels_IsLinearHalfGray(GpuBackend backend)
    {
        GpuMemorySystem gpuMemorySystem = Create(backend);
        Texture texture = gpuMemorySystem.CreateTexture(CreateImage(2, 2, [Black, White, White, Black]), TextureFormat.R8G8B8A8UnormSrgb, true);
        gpuMemorySystem.Submit();

        byte[] level = Download(texture, 1);

        Assert.That(level, Is.EqualTo(new byte[] { 188, 188, 188, 255 }).Using<byte>((a, b) => Math.Abs(a - b) <= 2));
    }

    // 8 x 2 has levels of 4 x 1, 2 x 1 and 1 x 1. Before XDL floored each side at 1, the last two had a height of 0 and stayed
    // undefined on Vulkan, and the last one read NaN coordinates on Direct3D 12.
    [TestCase(GpuBackend.Vulkan)]
    [TestCase(GpuBackend.Direct3D12)]
    [TestCase(GpuBackend.Metal)]
    public void GeneratedLevels_OfANonSquareTexture_AllHoldItsColor(GpuBackend backend)
    {
        byte[] color = [10, 200, 30, 255];
        GpuMemorySystem gpuMemorySystem = Create(backend);
        Texture texture = gpuMemorySystem.CreateTexture(CreateImage(8, 2, Enumerable.Repeat(color, 16).ToArray()), TextureFormat.R8G8B8A8Unorm, true);
        gpuMemorySystem.Submit();

        Assert.That(texture.LevelCount, Is.EqualTo(4));
        for (uint level = 1; level < texture.LevelCount; level++)
        {
            byte[] pixels = Download(texture, level);
            byte[] expected = Enumerable.Repeat(color, pixels.Length / 4).SelectMany(pixel => pixel).ToArray();
            Assert.That(pixels, Is.EqualTo(expected).Using<byte>((a, b) => Math.Abs(a - b) <= 1), $"Level {level}");
        }
    }

    private static readonly byte[] Black = [0, 0, 0, 255];
    private static readonly byte[] White = [255, 255, 255, 255];

    private GpuMemorySystem Create(GpuBackend backend)
    {
        bool available = backend switch
        {
            GpuBackend.Vulkan => OperatingSystem.IsLinux() || OperatingSystem.IsWindows(),
            GpuBackend.Direct3D12 => OperatingSystem.IsWindows(),
            GpuBackend.Metal => OperatingSystem.IsMacOS(),
            _ => false
        };
        if (!available)
        {
            Assert.Ignore($"{backend} is not available on this OS.");
        }

        _factory = new PixelyFactory(new PixelyConfig(EnableGpuValidation: true, GpuBackend: backend), null);
        _device = _factory.CreateGpuDevice();
        string expectedDriver = backend switch
        {
            GpuBackend.Vulkan => "vulkan",
            GpuBackend.Direct3D12 => "direct3d12",
            _ => "metal"
        };
        Assert.That(_device.Driver, Is.EqualTo(expectedDriver));

        _gpuMemorySystem = new GpuMemorySystem(_device);
        return _gpuMemorySystem;
    }

    private byte[] Download(Texture texture, uint level)
    {
        using Image image = _device!.AcquireCommandBuffer().SubmitAndDownloadTexture(texture, level);
        return image.Data.ToArray();
    }

    private static RawImage CreateImage(int width, int height, byte[][] pixels)
    {
        return new RawImage(pixels.SelectMany(pixel => pixel).ToArray(), new ShortSize((ushort)width, (ushort)height), PixelFormat.Abgr8888);
    }
}
