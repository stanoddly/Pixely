using System.Numerics;
using Pixely.Gpu;

namespace Pixely.Models;

public enum AlphaMode
{
    Opaque,
    Mask,
    Blend
}

/// <summary>A texture with the sampler settings the file asks for. The consumer creates and owns the <see cref="Sampler"/>.</summary>
public sealed record ModelTexture(Texture Texture, SamplerConfig Sampler);

/// <summary>
/// The base color and normal map of a glTF material. <see cref="BaseColorFactor"/> is linear RGBA, and <see cref="BaseColorTexture"/> is
/// <see cref="TextureFormat.R8G8B8A8UnormSrgb"/>, so sampling it returns linear values too.
/// </summary>
public sealed record ModelMaterial(string? Name, LinearColor BaseColorFactor, ModelTexture? BaseColorTexture, AlphaMode AlphaMode, float AlphaCutoff, bool DoubleSided)
{
    /// <summary>The material glTF uses for a primitive without one.</summary>
    public static ModelMaterial Default { get; } = new(null, new LinearColor(1, 1, 1, 1), null, AlphaMode.Opaque, 0.5f, false);

    /// <summary>
    /// The tangent-space normal map as <see cref="TextureFormat.R8G8B8A8Unorm"/>, or null. A sample times 2 minus 1 is the normal, with
    /// its X along the vertex's tangent and its Y along the bitangent (see <see cref="TangentVertex"/>).
    /// </summary>
    public ModelTexture? NormalTexture { get; init; }

    /// <summary>Multiplies the X and Y of the normal read from <see cref="NormalTexture"/>, which is normalized after that.</summary>
    public float NormalScale { get; init; } = 1;
}
