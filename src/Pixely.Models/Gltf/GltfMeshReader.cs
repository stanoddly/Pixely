using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Pixely.Gpu;

namespace Pixely.Models.Gltf;

// Reads meshes into the vertex, skin and index arrays the loader uploads.
internal static class GltfMeshReader
{
    private const int TrianglesMode = 4;

    public static ImmutableArray<MeshData> ReadMeshes(GltfRootDto root, AccessorReader accessors)
    {
        GltfMeshDto[] meshDtos = root.Meshes ?? [];
        GltfMaterialDto[] materials = root.Materials ?? [];
        SharedArrays shared = new();
        TangentGenerator tangentGenerator = new(accessors);
        ImmutableArray<MeshData>.Builder meshes = ImmutableArray.CreateBuilder<MeshData>(meshDtos.Length);

        for (int meshIndex = 0; meshIndex < meshDtos.Length; meshIndex++)
        {
            GltfPrimitiveDto[] primitiveDtos = meshDtos[meshIndex].Primitives ?? [];
            if (primitiveDtos.Length == 0)
            {
                throw new InvalidDataException($"meshes[{meshIndex}]: primitives is empty.");
            }

            ImmutableArray<PrimitiveData>.Builder primitives = ImmutableArray.CreateBuilder<PrimitiveData>(primitiveDtos.Length);
            for (int primitiveIndex = 0; primitiveIndex < primitiveDtos.Length; primitiveIndex++)
            {
                string name = $"meshes[{meshIndex}].primitives[{primitiveIndex}]";
                primitives.Add(ReadPrimitive(primitiveDtos[primitiveIndex], name, materials, accessors, shared, tangentGenerator));
            }

            meshes.Add(new MeshData(meshDtos[meshIndex].Name, primitives.MoveToImmutable()));
        }

        return meshes.MoveToImmutable();
    }

    private static PrimitiveData ReadPrimitive(GltfPrimitiveDto primitive, string name, GltfMaterialDto[] materials, AccessorReader accessors, SharedArrays shared, TangentGenerator tangentGenerator)
    {
        int mode = primitive.Mode ?? TrianglesMode;
        if (mode != TrianglesMode)
        {
            throw new NotSupportedException($"{name}: primitive mode {mode} is not supported; only triangles (4) are.");
        }

        if (primitive.Targets is { Length: > 0 })
        {
            throw new NotSupportedException($"{name}: morph targets are not supported.");
        }

        if (primitive.Material is { } material && (material < 0 || material >= materials.Length))
        {
            throw new InvalidDataException($"{name}: material {material} is out of range.");
        }

        Dictionary<string, int> attributes = primitive.Attributes ?? new Dictionary<string, int>();
        foreach (string attribute in attributes.Keys)
        {
            if ((attribute.StartsWith("JOINTS_", StringComparison.Ordinal) || attribute.StartsWith("WEIGHTS_", StringComparison.Ordinal))
                && attribute is not ("JOINTS_0" or "WEIGHTS_0"))
            {
                throw new NotSupportedException($"{name}: {attribute} is not supported; only one set of joints and weights is.");
            }
        }

        if (!attributes.TryGetValue("POSITION", out int positionAccessor))
        {
            throw new NotSupportedException($"{name}: primitives without POSITION are not supported.");
        }

        if (!attributes.TryGetValue("NORMAL", out int normalAccessor))
        {
            throw new NotSupportedException($"{name}: primitives without NORMAL are not supported.");
        }

        bool hasJoints = attributes.TryGetValue("JOINTS_0", out int jointsAccessor);
        bool hasWeights = attributes.TryGetValue("WEIGHTS_0", out int weightsAccessor);
        if (hasJoints != hasWeights)
        {
            throw new InvalidDataException($"{name}: JOINTS_0 and WEIGHTS_0 must be both present or both absent.");
        }

        bool hasTexCoords = attributes.TryGetValue("TEXCOORD_0", out int texCoordAccessor);
        bool hasNormalTexture = primitive.Material is { } materialIndex && materials[materialIndex].NormalTexture is not null;
        if (hasNormalTexture && !hasTexCoords)
        {
            throw new InvalidDataException($"{name}: its material has a normalTexture, but the primitive has no TEXCOORD_0.");
        }

        (int Position, int Normal, int? TexCoord) vertexKey = (positionAccessor, normalAccessor, hasTexCoords ? texCoordAccessor : null);
        if (!shared.Vertices.TryGetValue(vertexKey, out PositionTextureNormalVertex[]? vertices))
        {
            vertices = ReadVertices(name, positionAccessor, normalAccessor, vertexKey.TexCoord, accessors);
            shared.Vertices.Add(vertexKey, vertices);
        }

        int vertexCount = vertices.Length;

        SkinVertex[]? skin = null;
        int maxJoint = -1;
        if (hasJoints)
        {
            if (!shared.Skins.TryGetValue((jointsAccessor, weightsAccessor), out (SkinVertex[] Skin, int MaxJoint) skinData))
            {
                skinData = ReadSkin(name, jointsAccessor, weightsAccessor, accessors);
                shared.Skins.Add((jointsAccessor, weightsAccessor), skinData);
            }

            CheckCount(name, "JOINTS_0 and WEIGHTS_0", skinData.Skin.Length, vertexCount);
            (skin, maxJoint) = skinData;
        }

        IndexArrays indices;
        if (primitive.Indices is { } indexAccessor)
        {
            if (!shared.Indices.TryGetValue(indexAccessor, out (IndexArrays Indices, uint MaxIndex) indexData))
            {
                indexData = ReadIndices(name, indexAccessor, accessors);
                shared.Indices.Add(indexAccessor, indexData);
            }

            if (indexData.MaxIndex >= vertexCount)
            {
                throw new InvalidDataException($"{name}: index {indexData.MaxIndex} is out of range for {vertexCount} vertices.");
            }

            indices = indexData.Indices;
        }
        else
        {
            if (vertexCount % 3 != 0)
            {
                throw new InvalidDataException($"{name}: {vertexCount} vertices without indices do not form whole triangles.");
            }

            if (!shared.SequentialIndices.TryGetValue(vertexCount, out indices))
            {
                indices = CreateSequentialIndices(vertexCount, name, accessors);
                shared.SequentialIndices.Add(vertexCount, indices);
            }
        }

        TangentVertex[]? tangents = null;
        if (hasNormalTexture)
        {
            if (attributes.TryGetValue("TANGENT", out int tangentAccessor))
            {
                if (!shared.Tangents.TryGetValue(tangentAccessor, out tangents))
                {
                    tangents = ReadTangents(name, tangentAccessor, accessors);
                    shared.Tangents.Add(tangentAccessor, tangents);
                }

                CheckCount(name, "TANGENT", tangents.Length, vertexCount);
            }
            else
            {
                (int Position, int Normal, int TexCoord, int? Joints, int? Weights, int? Indices) meshKey =
                    (positionAccessor, normalAccessor, texCoordAccessor, hasJoints ? jointsAccessor : null, hasJoints ? weightsAccessor : null, primitive.Indices);
                if (!shared.TangentMeshes.TryGetValue(meshKey, out TangentMesh? tangentMesh))
                {
                    tangentMesh = GenerateTangents(vertices, skin, indices, $"{name}: generating tangents, which a primitive with TANGENT does not need", accessors, tangentGenerator);
                    shared.TangentMeshes.Add(meshKey, tangentMesh);
                }

                (vertices, skin, tangents, indices) = tangentMesh;
            }
        }

        return new PrimitiveData(vertices, skin, tangents, indices.Indices16, indices.Indices32, primitive.Material, maxJoint);
    }

    private static TangentVertex[] ReadTangents(string name, int tangentAccessor, AccessorReader accessors)
    {
        float[] values = accessors.ReadFloats(tangentAccessor, AccessorUse.Tangent);
        int vertexCount = values.Length / 4;
        accessors.Charge((long)vertexCount * Unsafe.SizeOf<TangentVertex>(), name);
        TangentVertex[] tangents = new TangentVertex[vertexCount];
        for (int vertex = 0; vertex < vertexCount; vertex++)
        {
            float sign = values[vertex * 4 + 3];
            if (sign is not (1 or -1))
            {
                throw new InvalidDataException($"{name}: the tangent of vertex {vertex} has a W of {sign}; it must be 1 or -1.");
            }

            Vector4 direction = new(values[vertex * 4], values[vertex * 4 + 1], values[vertex * 4 + 2], 0);
            tangents[vertex] = new TangentVertex(GltfValues.Normalize(direction, name, $"the tangent of vertex {vertex}") with { W = sign });
        }

        return tangents;
    }

    // Generated tangents belong to the corners of triangles, and corners that share a vertex can have different ones, such as where the
    // texture is mirrored. So the primitive is rebuilt with one vertex for each pair of a vertex and a tangent its triangles use.
    private static TangentMesh GenerateTangents(PositionTextureNormalVertex[] vertices, SkinVertex[]? skin, IndexArrays indices, string name, AccessorReader accessors, TangentGenerator tangentGenerator)
    {
        Vector4[] cornerTangents = tangentGenerator.Generate(vertices, indices, name);

        // The size in the new arrays and in the dictionary.
        int vertexSize = Unsafe.SizeOf<PositionTextureNormalVertex>() + Unsafe.SizeOf<TangentVertex>() + (skin is null ? 0 : Unsafe.SizeOf<SkinVertex>())
                         + Unsafe.SizeOf<(int, Vector4)>() + 4 * sizeof(int);
        accessors.Charge(indices.Length * (long)sizeof(uint), name);
        uint[] newIndices = new uint[indices.Length];
        Dictionary<(int Vertex, Vector4 Tangent), int> newVertices = new();
        for (int corner = 0; corner < newIndices.Length; corner++)
        {
            (int Vertex, Vector4 Tangent) key = (indices[corner], cornerTangents[corner]);
            if (!newVertices.TryGetValue(key, out int newVertex))
            {
                accessors.Charge(vertexSize, name);
                newVertex = newVertices.Count;
                newVertices.Add(key, newVertex);
            }

            newIndices[corner] = (uint)newVertex;
        }

        PositionTextureNormalVertex[] splitVertices = new PositionTextureNormalVertex[newVertices.Count];
        SkinVertex[]? splitSkin = skin is null ? null : new SkinVertex[newVertices.Count];
        TangentVertex[] tangents = new TangentVertex[newVertices.Count];
        foreach (((int source, Vector4 tangent), int newVertex) in newVertices)
        {
            splitVertices[newVertex] = vertices[source];
            tangents[newVertex] = new TangentVertex(tangent);
            if (splitSkin is not null)
            {
                splitSkin[newVertex] = skin![source];
            }
        }

        // 16-bit indices address 65,535 vertices, as in CreateSequentialIndices.
        if (newVertices.Count > ushort.MaxValue)
        {
            return new TangentMesh(splitVertices, splitSkin, tangents, new IndexArrays(null, newIndices));
        }

        accessors.Charge(indices.Length * (long)sizeof(ushort), name);
        return new TangentMesh(splitVertices, splitSkin, tangents, new IndexArrays(Array.ConvertAll(newIndices, index => (ushort)index), null));
    }

    private static PositionTextureNormalVertex[] ReadVertices(string name, int positionAccessor, int normalAccessor, int? texCoordAccessor, AccessorReader accessors)
    {
        float[] positions = accessors.ReadFloats(positionAccessor, AccessorUse.Position);
        int vertexCount = positions.Length / 3;

        float[] normals = accessors.ReadFloats(normalAccessor, AccessorUse.Normal);
        CheckCount(name, "NORMAL", normals.Length / 3, vertexCount);

        float[]? texCoords = null;
        if (texCoordAccessor is { } accessor)
        {
            texCoords = accessors.ReadFloats(accessor, AccessorUse.TexCoord);
            CheckCount(name, "TEXCOORD_0", texCoords.Length / 2, vertexCount);
        }

        accessors.Charge((long)vertexCount * Unsafe.SizeOf<PositionTextureNormalVertex>(), name);
        PositionTextureNormalVertex[] vertices = new PositionTextureNormalVertex[vertexCount];
        for (int vertex = 0; vertex < vertexCount; vertex++)
        {
            Vector3 position = new(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]);
            Vector3 normal = new(normals[vertex * 3], normals[vertex * 3 + 1], normals[vertex * 3 + 2]);
            // Exporters often write normals that are not quite unit length, so they are repaired instead of rejected.
            Vector4 unitNormal = GltfValues.Normalize(new Vector4(normal, 0), name, $"the normal of vertex {vertex}");
            Vector2 texCoord = texCoords is null ? Vector2.Zero : new Vector2(texCoords[vertex * 2], texCoords[vertex * 2 + 1]);
            vertices[vertex] = new PositionTextureNormalVertex(position, texCoord, new Vector3(unitNormal.X, unitNormal.Y, unitNormal.Z));
        }

        return vertices;
    }

    private static (SkinVertex[] Skin, int MaxJoint) ReadSkin(string name, int jointsAccessor, int weightsAccessor, AccessorReader accessors)
    {
        uint[] joints = accessors.ReadIntegers(jointsAccessor, AccessorUse.Joints).Values;
        float[] weights = accessors.ReadFloats(weightsAccessor, AccessorUse.Weights);
        int vertexCount = joints.Length / 4;
        CheckCount(name, "WEIGHTS_0", weights.Length / 4, vertexCount);

        accessors.Charge((long)vertexCount * Unsafe.SizeOf<SkinVertex>(), name);
        SkinVertex[] skin = new SkinVertex[vertexCount];
        int maxJoint = -1;
        for (int vertex = 0; vertex < vertexCount; vertex++)
        {
            Vector4 weight = new(weights[vertex * 4], weights[vertex * 4 + 1], weights[vertex * 4 + 2], weights[vertex * 4 + 3]);
            if (weight.X < 0 || weight.Y < 0 || weight.Z < 0 || weight.W < 0)
            {
                throw new InvalidDataException($"{name}: vertex {vertex} has a negative weight.");
            }

            // Quantized weights rarely sum to exactly 1, and exporters often miss it, so the sum is repaired instead of checked. The
            // sum is a double, so four large finite weights cannot overflow it.
            // A joint repeated within a vertex is kept: the blend adds its weights, which equals one combined weight.
            double sum = (double)weight.X + weight.Y + weight.Z + weight.W;
            if (sum < GltfValues.MinimumLength)
            {
                throw new InvalidDataException($"{name}: the weights of vertex {vertex} sum to 0.");
            }

            ushort joint0 = (ushort)joints[vertex * 4];
            ushort joint1 = (ushort)joints[vertex * 4 + 1];
            ushort joint2 = (ushort)joints[vertex * 4 + 2];
            ushort joint3 = (ushort)joints[vertex * 4 + 3];
            maxJoint = Math.Max(maxJoint, Math.Max(Math.Max(joint0, joint1), Math.Max(joint2, joint3)));
            Vector4 normalized = new((float)(weight.X / sum), (float)(weight.Y / sum), (float)(weight.Z / sum), (float)(weight.W / sum));
            skin[vertex] = new SkinVertex(joint0, joint1, joint2, joint3, normalized);
        }

        return (skin, maxJoint);
    }

    private static (IndexArrays Indices, uint MaxIndex) ReadIndices(string name, int indexAccessor, AccessorReader accessors)
    {
        IntegerAccessorData indexData = accessors.ReadIntegers(indexAccessor, AccessorUse.Indices);
        uint[] indices = indexData.Values;
        if (indices.Length % 3 != 0)
        {
            throw new InvalidDataException($"{name}: {indices.Length} indices do not form whole triangles.");
        }

        bool wide = indexData.ComponentType == AccessorReader.UnsignedInt;
        uint maxIndex = 0;
        foreach (uint index in indices)
        {
            // glTF forbids the largest value of the index type, because graphics APIs can read it as a primitive restart. Byte
            // indices are uploaded as 16 bits, where 255 is an ordinary index, and a 32-bit one is always past the vertex count.
            if (!wide && index == ushort.MaxValue)
            {
                throw new InvalidDataException($"{name}: index {index} is the primitive restart value of 16-bit indices.");
            }

            maxIndex = Math.Max(maxIndex, index);
        }

        if (wide)
        {
            return (new IndexArrays(null, indices), maxIndex);
        }

        accessors.Charge(indices.Length * (long)sizeof(ushort), name);
        return (new IndexArrays(Array.ConvertAll(indices, index => (ushort)index), null), maxIndex);
    }

    private static IndexArrays CreateSequentialIndices(int vertexCount, string name, AccessorReader accessors)
    {
        // 16-bit indices address 65,535 vertices, 0 to 65,534; 65,535 is the primitive restart value.
        bool narrow = vertexCount <= ushort.MaxValue;
        accessors.Charge((long)vertexCount * (narrow ? sizeof(ushort) : sizeof(uint)), name);
        if (narrow)
        {
            ushort[] indices16 = new ushort[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                indices16[i] = (ushort)i;
            }

            return new IndexArrays(indices16, null);
        }

        uint[] indices32 = new uint[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            indices32[i] = (uint)i;
        }

        return new IndexArrays(null, indices32);
    }

    private static void CheckCount(string name, string attribute, int count, int vertexCount)
    {
        if (count != vertexCount)
        {
            throw new InvalidDataException($"{name}: {attribute} has {count} elements, but POSITION has {vertexCount}.");
        }
    }

    // Primitives that read the same accessors share the converted arrays, so the loader uploads each array once.
    private sealed class SharedArrays
    {
        public Dictionary<(int Position, int Normal, int? TexCoord), PositionTextureNormalVertex[]> Vertices { get; } = new();
        public Dictionary<(int Joints, int Weights), (SkinVertex[] Skin, int MaxJoint)> Skins { get; } = new();
        public Dictionary<int, TangentVertex[]> Tangents { get; } = new();
        public Dictionary<(int Position, int Normal, int TexCoord, int? Joints, int? Weights, int? Indices), TangentMesh> TangentMeshes { get; } = new();
        public Dictionary<int, (IndexArrays Indices, uint MaxIndex)> Indices { get; } = new();
        public Dictionary<int, IndexArrays> SequentialIndices { get; } = new();
    }

    // The arrays of a primitive whose tangents were generated.
    private sealed record TangentMesh(PositionTextureNormalVertex[] Vertices, SkinVertex[]? Skin, TangentVertex[] Tangents, IndexArrays Indices);
}

// Exactly one of the two is set.
internal readonly record struct IndexArrays(ushort[]? Indices16, uint[]? Indices32)
{
    public int Length => Indices16?.Length ?? Indices32!.Length;

    public int this[int corner] => Indices16 is { } narrow ? narrow[corner] : (int)Indices32![corner];
}
