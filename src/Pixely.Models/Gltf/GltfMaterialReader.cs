using System.Collections.Immutable;
using System.Numerics;
using Pixely.Gpu;

namespace Pixely.Models.Gltf;

// Reads materials and the images they use.
internal static class GltfMaterialReader
{
    public static ImmutableArray<MaterialData> ReadMaterials(GltfRootDto root)
    {
        GltfMaterialDto[] materialDtos = root.Materials ?? [];
        ImmutableArray<MaterialData>.Builder materials = ImmutableArray.CreateBuilder<MaterialData>(materialDtos.Length);

        for (int index = 0; index < materialDtos.Length; index++)
        {
            GltfMaterialDto material = materialDtos[index];
            string name = $"materials[{index}]";

            LinearColor baseColorFactor = new(1, 1, 1, 1);
            if (material.PbrMetallicRoughness?.BaseColorFactor is { } factor)
            {
                if (factor.Length != 4 || !factor.All(value => value is >= 0 and <= 1))
                {
                    throw new InvalidDataException($"{name}: baseColorFactor must be 4 numbers between 0 and 1.");
                }

                baseColorFactor = new LinearColor(factor[0], factor[1], factor[2], factor[3]);
            }

            TextureData? baseColorTexture = material.PbrMetallicRoughness?.BaseColorTexture is { } baseColorInfo ? ReadTexture(root, baseColorInfo, $"{name}: baseColorTexture") : null;
            TextureData? normalTexture = material.NormalTexture is { } normalInfo ? ReadTexture(root, normalInfo, $"{name}: normalTexture") : null;
            float normalScale = material.NormalTexture?.Scale ?? 1;
            if (!float.IsFinite(normalScale))
            {
                throw new InvalidDataException($"{name}: normalTexture.scale {normalScale} is not finite.");
            }

            AlphaMode alphaMode = material.AlphaMode switch
            {
                null or "OPAQUE" => AlphaMode.Opaque,
                "MASK" => AlphaMode.Mask,
                "BLEND" => AlphaMode.Blend,
                _ => throw new InvalidDataException($"{name}: alphaMode '{material.AlphaMode}' is not OPAQUE, MASK or BLEND.")
            };

            float alphaCutoff = material.AlphaCutoff ?? 0.5f;
            if (!float.IsFinite(alphaCutoff) || alphaCutoff < 0)
            {
                throw new InvalidDataException($"{name}: alphaCutoff {alphaCutoff} is out of range.");
            }

            materials.Add(new MaterialData(material.Name, baseColorFactor, baseColorTexture, normalTexture, normalScale, alphaMode, alphaCutoff, material.DoubleSided ?? false));
        }

        return materials.MoveToImmutable();
    }

    private static TextureData ReadTexture(GltfRootDto root, GltfTextureInfoDto textureInfo, string name)
    {
        GltfTextureDto[] textures = root.Textures ?? [];
        int textureIndex = textureInfo.Index ?? throw new InvalidDataException($"{name}.index is missing.");
        if (textureIndex < 0 || textureIndex >= textures.Length)
        {
            throw new InvalidDataException($"{name}: texture {textureIndex} is out of range.");
        }

        if ((textureInfo.TexCoord ?? 0) != 0)
        {
            throw new NotSupportedException($"{name} uses TEXCOORD_{textureInfo.TexCoord}; only TEXCOORD_0 is supported.");
        }

        GltfTextureDto texture = textures[textureIndex];
        int source = texture.Source ?? throw new NotSupportedException($"textures[{textureIndex}] has no source; textures defined only by extensions are not supported.");
        if (source < 0 || source >= (root.Images?.Length ?? 0))
        {
            throw new InvalidDataException($"textures[{textureIndex}]: source {source} is out of range.");
        }

        SamplerConfig sampler = GltfSamplers.Default;
        if (texture.Sampler is { } samplerIndex)
        {
            GltfSamplerDto[] samplers = root.Samplers ?? [];
            if (samplerIndex < 0 || samplerIndex >= samplers.Length)
            {
                throw new InvalidDataException($"textures[{textureIndex}]: sampler {samplerIndex} is out of range.");
            }

            sampler = GltfSamplers.ToSamplerConfig(samplers[samplerIndex], $"samplers[{samplerIndex}]");
        }

        return new TextureData(source, sampler);
    }

    // Only images a material uses are read, so an unused image the loader cannot read, such as an external occlusion map, does
    // not fail the load. Unused entries stay empty. Images with the same buffer view bytes compare equal, and the loader uploads them
    // once as colors and once as normals, so their pixels count once toward the total for each of the two.
    public static ImmutableArray<ReadOnlyMemory<byte>> ReadImages(GltfRootDto root, ImmutableArray<MaterialData> materials, AccessorReader accessors)
    {
        GltfImageDto[] imageDtos = root.Images ?? [];
        ReadOnlyMemory<byte>[] images = new ReadOnlyMemory<byte>[imageDtos.Length];
        HashSet<(int Image, bool IsNormalMap)> read = new();
        HashSet<(ReadOnlyMemory<byte> Data, bool IsNormalMap)> counted = new();
        Dictionary<(ReadOnlyMemory<byte> Data, string MimeType), long> pixelCounts = new();
        long totalPixels = 0;

        foreach (MaterialData material in materials)
        {
            ReadImage(material.BaseColorTexture, isNormalMap: false);
            ReadImage(material.NormalTexture, isNormalMap: true);
        }

        return [.. images];

        void ReadImage(TextureData? texture, bool isNormalMap)
        {
            if (texture is not { Image: int index } || !read.Add((index, isNormalMap)))
            {
                return;
            }

            GltfImageDto image = imageDtos[index];
            if (image.Uri is not null)
            {
                throw new NotSupportedException($"images[{index}] has a uri; external and data URI images are not supported.");
            }

            int bufferView = image.BufferView ?? throw new InvalidDataException($"images[{index}] has neither a uri nor a bufferView.");
            if (image.MimeType is not ("image/png" or "image/jpeg"))
            {
                throw new NotSupportedException($"images[{index}]: mimeType '{image.MimeType}' is not supported; only image/png and image/jpeg are.");
            }

            ReadOnlyMemory<byte> data = accessors.GetBufferView(bufferView, out _);
            if (!pixelCounts.TryGetValue((data, image.MimeType), out long pixelCount))
            {
                (int width, int height) = ImageHeader.Check(data.Span, image.MimeType, $"images[{index}]");
                pixelCount = (long)width * height;
                pixelCounts.Add((data, image.MimeType), pixelCount);
            }

            if (counted.Add((data, isNormalMap)))
            {
                totalPixels += pixelCount;
                if (totalPixels > ImageHeader.MaxTotalPixels)
                {
                    throw new InvalidDataException($"images[{index}]: the images together have more than {ImageHeader.MaxTotalPixels} pixels.");
                }
            }

            images[index] = data;
        }
    }
}
