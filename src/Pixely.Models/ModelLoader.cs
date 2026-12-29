using System.Collections.Immutable;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Models.Gltf;

namespace Pixely.Models;

public sealed class ModelLoader : IModelLoader
{
    private readonly ContentSource _contentSource;
    private readonly IImageDecoder _imageDecoder;
    private readonly GpuMemorySystem _gpuMemorySystem;

    public ModelLoader(ContentSource contentSource, IImageDecoder imageDecoder, GpuMemorySystem gpuMemorySystem)
    {
        _contentSource = contentSource;
        _imageDecoder = imageDecoder;
        _gpuMemorySystem = gpuMemorySystem;
    }

    public Model Load(ReadOnlySpan<char> path)
    {
        byte[] file;
        using (Stream stream = _contentSource.OpenStream(path))
        {
            file = new byte[stream.Length];
            stream.ReadExactly(file);
        }

        // The file bytes and the CPU arrays in ModelData are not referenced by the result, so they are released when this returns.
        ModelData data = GltfModelReader.Read(file);

        using ResourceScope scope = new();
        ImmutableArray<ModelMesh> meshes = UploadMeshes(data.Meshes, scope);
        ImmutableArray<ModelMaterial> materials = UploadMaterials(data.Materials, data.Images, scope);

        return new Model(data.Nodes, data.ParentFirstOrder, data.Scenes, data.DefaultScene, meshes, materials, data.Skins, data.Animations, scope.Release());
    }

    private ImmutableArray<ModelMesh> UploadMeshes(ImmutableArray<MeshData> meshData, ResourceScope scope)
    {
        // Primitives that read the same accessors share their arrays, and so their buffers. Arrays compare by reference.
        Dictionary<PositionTextureNormalVertex[], GpuVertexBuffer<PositionTextureNormalVertex>> vertexBuffers = new();
        Dictionary<SkinVertex[], GpuVertexBuffer<SkinVertex>> skinBuffers = new();
        Dictionary<TangentVertex[], GpuVertexBuffer<TangentVertex>> tangentBuffers = new();
        Dictionary<object, GpuIndexBuffer> indexBuffers = new();

        ImmutableArray<ModelMesh>.Builder meshes = ImmutableArray.CreateBuilder<ModelMesh>(meshData.Length);
        foreach (MeshData mesh in meshData)
        {
            ImmutableArray<ModelPrimitive>.Builder primitives = ImmutableArray.CreateBuilder<ModelPrimitive>(mesh.Primitives.Length);
            foreach (PrimitiveData primitive in mesh.Primitives)
            {
                if (!vertexBuffers.TryGetValue(primitive.Vertices, out GpuVertexBuffer<PositionTextureNormalVertex>? vertices))
                {
                    vertices = scope.Add(_gpuMemorySystem.CreateVertexBuffer<PositionTextureNormalVertex>(primitive.Vertices));
                    vertexBuffers.Add(primitive.Vertices, vertices);
                }

                GpuVertexBuffer<SkinVertex>? skin = null;
                if (primitive.Skin is { } skinVertices && !skinBuffers.TryGetValue(skinVertices, out skin))
                {
                    skin = scope.Add(_gpuMemorySystem.CreateVertexBuffer<SkinVertex>(skinVertices));
                    skinBuffers.Add(skinVertices, skin);
                }

                GpuVertexBuffer<TangentVertex>? tangents = null;
                if (primitive.Tangents is { } tangentVertices && !tangentBuffers.TryGetValue(tangentVertices, out tangents))
                {
                    tangents = scope.Add(_gpuMemorySystem.CreateVertexBuffer<TangentVertex>(tangentVertices));
                    tangentBuffers.Add(tangentVertices, tangents);
                }

                object indexArray = (object?)primitive.Indices16 ?? primitive.Indices32!;
                if (!indexBuffers.TryGetValue(indexArray, out GpuIndexBuffer? indices))
                {
                    indices = scope.Add(primitive.Indices16 is { } indices16
                        ? _gpuMemorySystem.CreateIndexBuffer(indices16)
                        : _gpuMemorySystem.CreateIndexBuffer(primitive.Indices32!));
                    indexBuffers.Add(indexArray, indices);
                }

                primitives.Add(new ModelPrimitive(vertices, skin, tangents, indices, primitive.Material));
            }

            meshes.Add(new ModelMesh(mesh.Name, primitives.MoveToImmutable()));
        }

        return meshes.MoveToImmutable();
    }

    private ImmutableArray<ModelMaterial> UploadMaterials(ImmutableArray<MaterialData> materialData, ImmutableArray<ReadOnlyMemory<byte>> images, ResourceScope scope)
    {
        // glTF base color textures are sRGB, so sampling returns linear values. Normal maps hold directions, which are linear as stored.
        const TextureFormat baseColorFormat = TextureFormat.R8G8B8A8UnormSrgb;
        const TextureFormat normalFormat = TextureFormat.R8G8B8A8Unorm;

        // Materials that use an image in the same format share its texture, and so do images with the same buffer view bytes, which
        // compare equal. A shared texture gets mipmaps when any of its samplers reads past the first level.
        Dictionary<(ReadOnlyMemory<byte> EncodedImage, TextureFormat Format), Texture> textures = new();
        HashSet<(ReadOnlyMemory<byte> EncodedImage, TextureFormat Format)> imagesWithMipmaps = new();
        foreach (MaterialData material in materialData)
        {
            FindMipmaps(material.BaseColorTexture, baseColorFormat);
            FindMipmaps(material.NormalTexture, normalFormat);
        }

        ImmutableArray<ModelMaterial>.Builder materials = ImmutableArray.CreateBuilder<ModelMaterial>(materialData.Length);
        foreach (MaterialData material in materialData)
        {
            ModelTexture? baseColorTexture = Upload(material.BaseColorTexture, baseColorFormat);
            materials.Add(new ModelMaterial(material.Name, material.BaseColorFactor, baseColorTexture, material.AlphaMode, material.AlphaCutoff, material.DoubleSided)
            {
                NormalTexture = Upload(material.NormalTexture, normalFormat),
                NormalScale = material.NormalScale
            });
        }

        return materials.MoveToImmutable();

        void FindMipmaps(TextureData? texture, TextureFormat format)
        {
            if (texture is not null && texture.Sampler.MaxLod >= 1)
            {
                imagesWithMipmaps.Add((images[texture.Image], format));
            }
        }

        ModelTexture? Upload(TextureData? textureData, TextureFormat format)
        {
            if (textureData is null)
            {
                return null;
            }

            (ReadOnlyMemory<byte> EncodedImage, TextureFormat Format) key = (images[textureData.Image], format);
            if (!textures.TryGetValue(key, out Texture? texture))
            {
                using Image image = _imageDecoder.Decode(key.EncodedImage.Span);
                texture = scope.Add(_gpuMemorySystem.CreateTexture(image, format, imagesWithMipmaps.Contains(key)));
                textures.Add(key, texture);
            }

            return new ModelTexture(texture, textureData.Sampler);
        }
    }
}
