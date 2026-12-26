using Pixely.Gpu;

namespace Pixely.Models.Gltf;

// Maps glTF samplers (glTF 2.0, section 5.26) to SamplerConfig.
internal static class GltfSamplers
{
    private const int Nearest = 9728;
    private const int Linear = 9729;
    private const int NearestMipmapNearest = 9984;
    private const int LinearMipmapNearest = 9985;
    private const int NearestMipmapLinear = 9986;
    private const int LinearMipmapLinear = 9987;
    private const int ClampToEdge = 33071;
    private const int MirroredRepeat = 33648;
    private const int Repeat = 10497;

    // OpenGL's minification without mipmaps, as Vulkan's VkSamplerCreateInfo emulates it with SamplerMipmapMode.Nearest: only the
    // first level is read. At 0, Vulkan and Direct3D 12 would always magnify and never use MinFilter.
    private const float FirstLevelMaxLod = 0.25f;

    // A texture without a sampler repeats. glTF leaves its filters to the client.
    public static SamplerConfig Default { get; } = SamplerConfig.Trilinear with
    {
        AddressModeU = SamplerAddressMode.Repeat,
        AddressModeV = SamplerAddressMode.Repeat
    };

    public static SamplerConfig ToSamplerConfig(GltfSamplerDto sampler, string name)
    {
        (TextureFilter minFilter, SamplerMipmapMode mipmapMode, float maxLod) = sampler.MinFilter switch
        {
            Nearest => (TextureFilter.Nearest, SamplerMipmapMode.Nearest, FirstLevelMaxLod),
            Linear => (TextureFilter.Linear, SamplerMipmapMode.Nearest, FirstLevelMaxLod),
            NearestMipmapNearest => (TextureFilter.Nearest, SamplerMipmapMode.Nearest, Default.MaxLod),
            LinearMipmapNearest => (TextureFilter.Linear, SamplerMipmapMode.Nearest, Default.MaxLod),
            NearestMipmapLinear => (TextureFilter.Nearest, SamplerMipmapMode.Linear, Default.MaxLod),
            LinearMipmapLinear => (TextureFilter.Linear, SamplerMipmapMode.Linear, Default.MaxLod),
            null => (Default.MinFilter, Default.MipmapMode, Default.MaxLod),
            _ => throw new InvalidDataException($"{name}: minFilter {sampler.MinFilter} is not a glTF minification filter.")
        };

        return Default with
        {
            MagFilter = sampler.MagFilter switch
            {
                null or Linear => TextureFilter.Linear,
                Nearest => TextureFilter.Nearest,
                _ => throw new InvalidDataException($"{name}: magFilter {sampler.MagFilter} is not a glTF magnification filter.")
            },
            MinFilter = minFilter,
            MipmapMode = mipmapMode,
            MaxLod = maxLod,
            AddressModeU = ToAddressMode(sampler.WrapS, name, "wrapS"),
            AddressModeV = ToAddressMode(sampler.WrapT, name, "wrapT")
        };
    }

    private static SamplerAddressMode ToAddressMode(int? wrap, string name, string property) => wrap switch
    {
        null or Repeat => SamplerAddressMode.Repeat,
        ClampToEdge => SamplerAddressMode.ClampToEdge,
        MirroredRepeat => SamplerAddressMode.MirroredRepeat,
        _ => throw new InvalidDataException($"{name}: {property} {wrap} is not a glTF wrap mode.")
    };
}
