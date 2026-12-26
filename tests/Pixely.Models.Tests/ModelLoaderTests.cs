using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Testing;

namespace Pixely.Models.Tests;

public class ModelLoaderTests
{
    private const int Linear = 9729;
    private const int LinearMipmapLinear = 9987;

    // A white 2 x 2 PNG, whose full chain has two levels.
    private static readonly byte[] _image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAADklEQVR42mP4DwUMMAYAj4IP8SHNGCcAAAAASUVORK5CYII=");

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

    [TestCase(Linear, 1)]
    [TestCase(LinearMipmapLinear, 2)]
    public void Load_Texture_HasMipmapsWhenItsSamplerReadsThem(int minFilter, int expectedLevelCount)
    {
        GlbBuilder builder = new();
        AddTexturedMaterial(builder, builder.AddBufferView(_image), minFilter);

        using Model model = Load(builder);

        Assert.That(model.Materials[0].BaseColorTexture!.Texture.LevelCount, Is.EqualTo(expectedLevelCount));
    }

    [Test]
    public void Load_ImagesOnOneBufferView_ShareATextureWithMipmapsWhenOnlyTheSecondSamplerReadsThem()
    {
        GlbBuilder builder = new();
        int bufferView = builder.AddBufferView(_image);
        AddTexturedMaterial(builder, bufferView, Linear);
        AddTexturedMaterial(builder, bufferView, LinearMipmapLinear);

        using Model model = Load(builder);

        Texture first = model.Materials[0].BaseColorTexture!.Texture;
        Assert.That(model.Materials[1].BaseColorTexture!.Texture, Is.SameAs(first));
        Assert.That(first.LevelCount, Is.EqualTo(2));
    }

    private Model Load(GlbBuilder builder)
    {
        Dictionary<string, ImmutableArray<ContentFile>> files = new() { [""] = [new ByteContentFile("model.glb", builder.Build())] };
        using DictionaryContentSource contentSource = new(files.ToFrozenDictionary(), FrozenDictionary<string, ImmutableArray<string>>.Empty);
        return new ModelLoader(contentSource, new SdlImageDecoder(), _gpuMemorySystem).Load("model.glb");
    }

    // Adds an image on the buffer view, a sampler, a texture and a material that uses it.
    private static void AddTexturedMaterial(GlbBuilder builder, int bufferView, int minFilter)
    {
        int image = builder.Add("images", new JsonObject { ["bufferView"] = bufferView, ["mimeType"] = "image/png" });
        int sampler = builder.Add("samplers", new JsonObject { ["minFilter"] = minFilter });
        int texture = builder.Add("textures", new JsonObject { ["source"] = image, ["sampler"] = sampler });
        builder.Add("materials", new JsonObject { ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = texture } } });
    }
}
