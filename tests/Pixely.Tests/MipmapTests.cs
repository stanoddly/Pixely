using Pixely.Content;
using Pixely.Gpu;
using Pixely.Testing;

namespace Pixely.Tests;

public class MipmapTests
{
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

    [TestCase(1, 1, 1)]
    [TestCase(2, 2, 2)]
    [TestCase(3, 5, 3)]
    [TestCase(1024, 256, 11)]
    [TestCase(1024, 1, 11)]
    public void CreateTexture_WithMipmaps_HasTheFullChain(int width, int height, int expectedLevelCount)
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(width, height), TextureFormat.R8G8B8A8UnormSrgb, true);

        Assert.That(texture.LevelCount, Is.EqualTo(expectedLevelCount));
    }

    [Test]
    public void CreateTexture_WithoutMipmaps_HasOneLevel()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, false);

        Assert.Multiple(() =>
        {
            Assert.That(texture.LevelCount, Is.EqualTo(1));
            Assert.That(texture.Usage, Is.EqualTo(TextureUsage.Sampler));
            Assert.That(texture.SizeInBytes, Is.EqualTo(4 * 4 * 4));
        });
    }

    [Test]
    public void CreateTexture_WithMipmapsWithoutAFormat_IsSrgb()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), true);

        Assert.That(texture.Format, Is.EqualTo(TextureFormat.R8G8B8A8UnormSrgb));
    }

    // 4 x 4, 2 x 2 and 1 x 1 levels; 1024 x 1 halves only its width, so its chain is nearly twice its first level.
    [TestCase(4, 4, (16 + 4 + 1) * 4)]
    [TestCase(1024, 1, 2047 * 4)]
    public void CreateTexture_WithMipmaps_SizeInBytesCountsEveryLevel(int width, int height, long expectedSizeInBytes)
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(width, height), TextureFormat.R8G8B8A8Unorm, true);

        Assert.Multiple(() =>
        {
            Assert.That(texture.SizeInBytes, Is.EqualTo(expectedSizeInBytes));
            Assert.That(_device.MemoryStats.TextureBytes, Is.EqualTo(expectedSizeInBytes));
        });
    }

    [Test]
    public void CreateTexture_WithMipmaps_IsAlsoAColorTarget()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);

        Assert.That(texture.Usage, Is.EqualTo(TextureUsage.Sampler | TextureUsage.ColorTarget));
    }

    [Test]
    public void CreateTexture_WithMipmapsOfOnePixel_IsOnlySampled()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(1, 1), TextureFormat.R8G8B8A8UnormSrgb, true);

        Assert.That(texture.Usage, Is.EqualTo(TextureUsage.Sampler));
    }

    [Test]
    public void Submit_GeneratesTheMipmapsOfTexturesCreatedWithThem()
    {
        Texture first = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, false);
        Texture second = _gpuMemorySystem.CreateTexture(CreateImage(8, 2), TextureFormat.R8G8B8A8Unorm, true);

        _gpuMemorySystem.Submit();

        Assert.That(_device.SubmittedCommandBuffers.Single().MipmapGenerations, Is.EqualTo(new[] { first, second }));
    }

    [Test]
    public void Submit_TextureOfOneLevel_GeneratesNothing()
    {
        _gpuMemorySystem.CreateTexture(CreateImage(1, 1), TextureFormat.R8G8B8A8UnormSrgb, true);

        _gpuMemorySystem.Submit();

        Assert.That(_device.SubmittedCommandBuffers.Single().MipmapGenerations, Is.Empty);
    }

    [Test]
    public void Submit_TextureDisposedBeforeTheSubmit_GeneratesNothing()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        texture.Dispose();

        _gpuMemorySystem.Submit();

        Assert.That(_device.SubmittedCommandBuffers.Single().MipmapGenerations, Is.Empty);
    }

    [Test]
    public void Submit_Later_DoesNotGenerateAnEarlierTextureAgain()
    {
        _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        _gpuMemorySystem.Submit();

        _gpuMemorySystem.CreateIndexBuffer(new ushort[] { 0, 1, 2 });
        _gpuMemorySystem.Submit();

        Assert.That(_device.SubmittedCommandBuffers[1].MipmapGenerations, Is.Empty);
    }

    [Test]
    public void Dispose_BeforeTheSubmit_GeneratesNothing()
    {
        _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);

        _gpuMemorySystem.Dispose();

        Assert.That(_device.SubmittedCommandBuffers, Is.Empty);
    }

    [Test]
    public void GenerateMipmaps_WhileACopyPassIsOpen_Throws()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        CommandBuffer commandBuffer = _device.AcquireCommandBuffer();
        using UploadTransferBuffer transferBuffer = new(_device);
        commandBuffer.BeginCopyPassCore(transferBuffer);

        Assert.Throws<InvalidOperationException>(() => commandBuffer.GenerateMipmaps(texture));

        commandBuffer.Cancel();
    }

    [Test]
    public void SubmitAndDownloadTexture_LevelBelowTheFirstOnTheStub_Throws()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        _gpuMemorySystem.Submit();

        Assert.Throws<NotSupportedException>(() => _device.AcquireCommandBuffer().SubmitAndDownloadTexture(texture, 1));
    }

    [Test]
    public void SubmitAndDownloadTexture_LevelPastTheChain_Throws()
    {
        Texture texture = _gpuMemorySystem.CreateTexture(CreateImage(4, 4), TextureFormat.R8G8B8A8UnormSrgb, true);
        _gpuMemorySystem.Submit();
        CommandBuffer commandBuffer = _device.AcquireCommandBuffer();

        Assert.Throws<ArgumentOutOfRangeException>(() => commandBuffer.SubmitAndDownloadTexture(texture, 3));

        commandBuffer.Cancel();
    }

    // A side of 65535 has 16 levels, so the last is level 15.
    [Test]
    public void Trilinear_AllowsEveryLevel_AndOtherwiseMatchesLinear()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SamplerConfig.Trilinear.MaxLod, Is.GreaterThanOrEqualTo(15f));
            Assert.That(SamplerConfig.Trilinear with { MaxLod = SamplerConfig.Linear.MaxLod }, Is.EqualTo(SamplerConfig.Linear));
        });
    }

    private static RawImage CreateImage(int width, int height) => new(new byte[width * height * 4], new ShortSize((ushort)width, (ushort)height), PixelFormat.Abgr8888);
}
