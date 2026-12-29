using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Nodes;
using Pixely.Gpu;
using Pixely.Models.Gltf;

namespace Pixely.Models.Tests;

public class TangentTests
{
    // Every vertex faces +Z unless a test says otherwise. Texture coordinates start at the image's top left, so V grows downward.

    [Test]
    public void Read_SuppliedTangents_AreNormalizedAndLeaveTheMeshAsItIs()
    {
        GlbBuilder builder = new();
        JsonObject primitive = AddMesh(builder, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [new(0, 1), new(1, 1), new(0, 0)], [2, 0, 1]);
        primitive["attributes"]!["TANGENT"] = builder.AddFloats("VEC4", 2, 0, 0, 1, 0, 1, 0, -1, 1, 0, 0, 1);

        PrimitiveData data = builder.Read().Meshes[0].Primitives[0];

        Assert.That(data.Tangents, Is.EqualTo(new TangentVertex[] { new(new Vector4(1, 0, 0, 1)), new(new Vector4(0, 1, 0, -1)), new(new Vector4(1, 0, 0, 1)) }));
        Assert.That(data.Indices16, Is.EqualTo(new ushort[] { 2, 0, 1 }));
    }

    [TestCase(1, 0, 0, 0, TestName = "Read_SuppliedTangentWithoutSign_Throws")]
    [TestCase(0, 0, 0, 1, TestName = "Read_SuppliedTangentOfZeroLength_Throws")]
    public void Read_InvalidSuppliedTangent_Throws(float x, float y, float z, float w)
    {
        GlbBuilder builder = new();
        AddTriangleWithTexture(builder)["attributes"]!["TANGENT"] = builder.AddFloats("VEC4", 1, 0, 0, 1, 1, 0, 0, 1, x, y, z, w);

        Assert.Throws<InvalidDataException>(() => builder.Read());
    }

    [Test]
    public void Read_FewerSuppliedTangentsThanVertices_Throws()
    {
        GlbBuilder builder = new();
        AddTriangleWithTexture(builder)["attributes"]!["TANGENT"] = builder.AddFloats("VEC4", 1, 0, 0, 1, 1, 0, 0, 1);

        Assert.Throws<InvalidDataException>(() => builder.Read());
    }

    [Test]
    public void Read_SuppliedTangentsWithoutANormalTexture_AreIgnored()
    {
        GlbBuilder builder = new();
        JsonObject primitive = AddTriangleWithTexture(builder);
        primitive["attributes"]!["TANGENT"] = builder.AddFloats("VEC4", new float[12]);
        primitive.Remove("material");

        Assert.That(builder.Read().Meshes[0].Primitives[0].Tangents, Is.Null);
    }

    [Test]
    public void Read_NormalTextureWithoutTextureCoordinates_Throws()
    {
        GlbBuilder builder = new();
        ((JsonObject)AddTriangleWithTexture(builder)["attributes"]!).Remove("TEXCOORD_0");

        Assert.Throws<InvalidDataException>(() => builder.Read());
    }

    // The bitangent, cross(normal, tangent) * W, must point up the image, along +Y here.
    [TestCase(1, TestName = "Read_UprightTexture_HasATangentToTheRightAndPositiveSign")]
    [TestCase(-1, TestName = "Read_MirroredTexture_HasATangentToTheLeftAndNegativeSign")]
    public void Read_MissingTangents_FollowTheTexture(int right)
    {
        GlbBuilder builder = new();
        AddMesh(builder, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [new(0, 1), new(right, 1), new(0, 0)], [0, 1, 2]);

        Assert.That(builder.Read().Meshes[0].Primitives[0].Tangents, Is.All.EqualTo(new TangentVertex(new Vector4(right, 0, 0, right))));
    }

    [Test]
    public void Read_TrianglesSharingAVertex_AverageTheirDirectionsByAngle()
    {
        // At the origin, U grows along +X over the first triangle's 90 degrees and along (1, 1) over the second one's 45 degrees.
        GlbBuilder builder = new();
        AddMesh(builder, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(-1, 1, 0)], [new(0, 0), new(1, 0), new(0, -1), new(-1, -2)], [0, 1, 2, 0, 2, 3]);

        PrimitiveData data = builder.Read().Meshes[0].Primitives[0];

        // 90 * (1, 0) + 45 * (0.70711, 0.70711) = (121.820, 31.820), whose length is 125.907.
        Vector4 tangent = data.Tangents![Array.FindIndex(data.Vertices, vertex => vertex.Position == Vector3.Zero)].Tangent;
        Assert.That(tangent.X, Is.EqualTo(0.96754f).Within(1e-4f));
        Assert.That(tangent.Y, Is.EqualTo(0.25273f).Within(1e-4f));
    }

    [Test]
    public void Read_TextureMirroredAlongAnEdge_SplitsTheEdgesVerticesWithTheirSkin()
    {
        // Two squares side by side. U grows away from the edge between them, which has vertices 1 and 4.
        GlbBuilder builder = new();
        Vector3[] positions = [new(-1, 0, 0), new(0, 0, 0), new(1, 0, 0), new(-1, 1, 0), new(0, 1, 0), new(1, 1, 0)];
        Vector2[] texCoords = [new(1, 1), new(0, 1), new(1, 1), new(1, 0), new(0, 0), new(1, 0)];
        ushort[] indices = [0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4];
        JsonObject primitive = AddMesh(builder, positions, texCoords, indices);
        primitive["attributes"]!["JOINTS_0"] = builder.AddUShorts("VEC4", Enumerable.Range(0, 6).SelectMany(vertex => new ushort[] { (ushort)vertex, 0, 0, 0 }).ToArray());
        primitive["attributes"]!["WEIGHTS_0"] = builder.AddFloats("VEC4", Enumerable.Range(0, 6).SelectMany(_ => new float[] { 1, 0, 0, 0 }).ToArray());

        PrimitiveData data = builder.Read().Meshes[0].Primitives[0];

        Assert.That(data.Vertices, Has.Length.EqualTo(8));
        for (int corner = 0; corner < indices.Length; corner++)
        {
            int vertex = data.Indices16![corner];
            float direction = corner < 6 ? -1 : 1;
            Assert.That(data.Vertices[vertex].Position, Is.EqualTo(positions[indices[corner]]), $"position of corner {corner}");
            Assert.That(data.Vertices[vertex].TextureCoords, Is.EqualTo(texCoords[indices[corner]]), $"texture coordinates of corner {corner}");
            Assert.That(data.Skin![vertex].Joint0, Is.EqualTo(indices[corner]), $"joint of corner {corner}");
            Assert.That(data.Tangents![vertex].Tangent, Is.EqualTo(new Vector4(direction, 0, 0, direction)), $"tangent of corner {corner}");
        }
    }

    [Test]
    public void Read_TriangleWithoutArea_DoesNotSplitTheVerticesItShares()
    {
        // The second triangle has two corners at the same position.
        GlbBuilder builder = new();
        AddMesh(builder, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [new(1, 0), new(1, 1), new(0, 0)], [0, 1, 2, 0, 1, 1]);

        Assert.That(builder.Read().Meshes[0].Primitives[0].Vertices, Has.Length.EqualTo(3));
    }

    [Test]
    public void Read_DefaultTangentParallelToTheNormal_IsReplacedByAPerpendicularOne()
    {
        // Without an area in the texture, MikkTSpace falls back to a tangent along +X, which is the normal here.
        GlbBuilder builder = new();
        AddMesh(builder, [new(0, 0, 0), new(0, 1, 0), new(0, 0, 1)], [new(0.5f, 0.5f), new(0.5f, 0.5f), new(0.5f, 0.5f)], [0, 1, 2], Vector3.UnitX);

        Vector4 tangent = builder.Read().Meshes[0].Primitives[0].Tangents![0].Tangent;

        Assert.That(tangent.X, Is.EqualTo(0).Within(1e-6f));
        Assert.That(new Vector2(tangent.Y, tangent.Z).Length(), Is.EqualTo(1).Within(1e-6f));
    }

    [Test]
    public void Read_PrimitivesReadingTheSameAccessors_ShareGeneratedTangents()
    {
        GlbBuilder builder = new();
        JsonObject primitive = AddTriangleWithTexture(builder);
        builder.Json["meshes"]![0]!["primitives"]!.AsArray().Add(primitive.DeepClone());

        ImmutableArray<PrimitiveData> primitives = builder.Read().Meshes[0].Primitives;

        Assert.That(primitives[1].Tangents, Is.SameAs(primitives[0].Tangents));
        Assert.That(primitives[1].Vertices, Is.SameAs(primitives[0].Vertices));
    }

    // 65,535 is the restart value of 16-bit indices, so they address 65,535 vertices at most.
    [TestCase(0, 65535, TestName = "Read_SplitTo65535Vertices_KeepsSixteenBitIndices")]
    [TestCase(1, 65536, TestName = "Read_SplitTo65536Vertices_WidensTheIndices")]
    public void Read_SplitAtTheLimitOfSixteenBitIndices(int extraVertices, int expectedVertices)
    {
        const int triangleCount = 21844;
        List<Vector3> positions = Enumerable.Range(0, triangleCount).SelectMany(x => new Vector3[] { new(2 * x, 0, 0), new(2 * x + 1, 0, 0), new(2 * x, 1, 0) }).ToList();
        List<Vector2> texCoords = Enumerable.Range(0, triangleCount).SelectMany(_ => new Vector2[] { new(0, 1), new(1, 1), new(0, 0) }).ToList();
        List<ushort> indices = Enumerable.Range(0, triangleCount * 3).Select(vertex => (ushort)vertex).ToList();
        // The first triangle again from behind, where its texture is mirrored, splits its three vertices.
        indices.AddRange([0, 2, 1]);
        if (extraVertices == 1)
        {
            // Completes the second triangle to a square, whose texture continues.
            indices.AddRange([4, (ushort)positions.Count, 5]);
            positions.Add(new Vector3(3, 1, 0));
            texCoords.Add(new Vector2(1, 0));
        }

        GlbBuilder builder = new();
        AddMesh(builder, [.. positions], [.. texCoords], [.. indices]);

        PrimitiveData data = builder.Read().Meshes[0].Primitives[0];

        Assert.That(data.Vertices, Has.Length.EqualTo(expectedVertices));
        Assert.That(data.Indices16 is null, Is.EqualTo(extraVertices == 1));
        Assert.That(data.Indices32 is null, Is.EqualTo(extraVertices == 0));
    }

    [Test]
    public void Read_DenseMeshWithTheSmallestAttributes_StaysWithinTheConversionBudget()
    {
        // A grid has about 6 indices per vertex, as closed meshes do, and 16-bit indices and texture coordinates make the file small.
        const int side = 100;
        Vector3[] positions = Enumerable.Range(0, side * side).Select(vertex => new Vector3(vertex % side, vertex / side, 0)).ToArray();
        ushort[] indices = Enumerable.Range(0, side * side).Where(vertex => vertex % side < side - 1 && vertex / side < side - 1)
            .SelectMany(vertex => new[] { vertex, vertex + 1, vertex + side, vertex + 1, vertex + side + 1, vertex + side }).Select(vertex => (ushort)vertex).ToArray();
        GlbBuilder builder = new();
        JsonObject primitive = AddMesh(builder, positions, null, indices);
        byte[] texCoords = positions.SelectMany(position => BitConverter.GetBytes((ushort)(position.X * 600)).Concat(BitConverter.GetBytes((ushort)(position.Y * 600)))).ToArray();
        primitive["attributes"]!["TEXCOORD_0"] = builder.AddBytes("VEC2", AccessorReader.UnsignedShort, true, texCoords);

        Assert.That(builder.Read().Meshes[0].Primitives[0].Tangents, Has.Length.EqualTo(side * side));
    }

    [Test]
    public void Read_TooManyTrianglesAroundOneVertex_ThrowsAndNamesTheRemedy()
    {
        const int triangleCount = 20000;
        Vector2[] rim = Enumerable.Range(0, triangleCount).Select(index => new Vector2(MathF.Cos(MathF.Tau * index / triangleCount), MathF.Sin(MathF.Tau * index / triangleCount))).ToArray();
        ushort[] indices = Enumerable.Range(0, triangleCount).SelectMany(index => new[] { (ushort)0, (ushort)(index + 1), (ushort)((index + 1) % triangleCount + 1) }).ToArray();
        GlbBuilder builder = new();
        AddMesh(builder, [Vector3.Zero, .. rim.Select(point => new Vector3(point, 0))], [Vector2.Zero, .. rim], indices);

        InvalidDataException exception = Assert.Throws<InvalidDataException>(() => builder.Read())!;

        Assert.That(exception.Message, Does.StartWith("meshes[0].primitives[0]").And.Contain("TANGENT"));
    }

    private static JsonObject AddTriangleWithTexture(GlbBuilder builder) =>
        AddMesh(builder, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [new(0, 1), new(1, 1), new(0, 0)], [0, 1, 2]);

    // Adds a mesh with one primitive, whose material has a normal texture. Returns the primitive's JSON.
    private static JsonObject AddMesh(GlbBuilder builder, Vector3[] positions, Vector2[]? texCoords, ushort[] indices, Vector3? normal = null)
    {
        int image = builder.Add("images", new JsonObject { ["bufferView"] = builder.AddBufferView(ImageHeaders.Png(2, 2)), ["mimeType"] = "image/png" });
        int texture = builder.Add("textures", new JsonObject { ["source"] = image });
        int material = builder.Add("materials", new JsonObject { ["normalTexture"] = new JsonObject { ["index"] = texture } });

        Vector3 facing = normal ?? Vector3.UnitZ;
        JsonObject attributes = new()
        {
            ["POSITION"] = builder.AddFloats("VEC3", positions.SelectMany(position => new[] { position.X, position.Y, position.Z }).ToArray()),
            ["NORMAL"] = builder.AddFloats("VEC3", positions.SelectMany(_ => new[] { facing.X, facing.Y, facing.Z }).ToArray())
        };
        if (texCoords is not null)
        {
            attributes["TEXCOORD_0"] = builder.AddFloats("VEC2", texCoords.SelectMany(texCoord => new[] { texCoord.X, texCoord.Y }).ToArray());
        }

        JsonObject primitive = new() { ["attributes"] = attributes, ["indices"] = builder.AddUShorts("SCALAR", indices), ["material"] = material };
        builder.Add("meshes", new JsonObject { ["primitives"] = new JsonArray(primitive) });
        return primitive;
    }
}
