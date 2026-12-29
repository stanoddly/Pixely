// A C# port of mikktspace.c, altered from the original: it reads only triangles, returns only what a normal map needs, replaces the
// recursive and most of the quadratic steps, and limits the work that is left. The original's notice:
//
// Copyright (C) 2011 by Morten S. Mikkelsen
//
// This software is provided 'as-is', without any express or implied warranty. In no event will the authors be held liable for any
// damages arising from the use of this software.
//
// Permission is granted to anyone to use this software for any purpose, including commercial applications, and to alter it and
// redistribute it freely, subject to the following restrictions:
//
// 1. The origin of this software must not be misrepresented; you must not claim that you wrote the original software. If you use this
//    software in a product, an acknowledgment in the product documentation would be appreciated but is not required.
// 2. Altered source versions must be plainly marked as such, and must not be misrepresented as being the original software.
// 3. This notice may not be removed or altered from any source distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using Pixely.Gpu;

namespace Pixely.Models.Gltf;

// Computes tangents with the default settings of MikkTSpace, which normal maps are baked for (https://github.com/mmikk/MikkTSpace).
// A corner is one of the three vertices of a triangle, numbered 3 * triangle + 0 to 2, and it also stands for the edge from it to the
// next corner of its triangle. The arithmetic keeps the original's order of operations, so rounding splits tangents where it does.
internal sealed class TangentGenerator
{
    // A closed mesh takes about 80 comparisons a triangle. This many take about a second.
    public const long MaxComparisons = 1L << 28;

    // The smallest normal float, FLT_MIN in C.
    private const float SmallestNormal = 1.17549435e-38f;

    private const int DictionaryEntrySize = 3 * sizeof(int);
    private const int None = -1;

    private readonly AccessorReader _accessors;
    private long _remainingComparisons = MaxComparisons;

    // The comparisons are limited over the generator's lifetime, so one generator serves one file.
    public TangentGenerator(AccessorReader accessors)
    {
        _accessors = accessors;
    }

    // Returns the tangent of every corner: a unit vector that is not parallel to the vertex's normal, and in W the sign of the bitangent.
    // Corners that share a vertex can get different tangents, so the caller must split such vertices.
    public Vector4[] Generate(PositionTextureNormalVertex[] vertices, IndexArrays indices, string name)
    {
        int cornerCount = indices.Length;
        int triangleCount = cornerCount / 3;
        _accessors.Charge(
            cornerCount * (long)(2 * sizeof(int) + sizeof(bool) + Unsafe.SizeOf<Edge>() + Unsafe.SizeOf<Vector4>())
            + triangleCount * (long)(2 * Unsafe.SizeOf<Vector3>() + sizeof(TriangleFlags) + sizeof(int)), name);

        int[] corners = WeldVertices(vertices, indices, name);
        Triangles triangles = ReadTriangles(vertices, corners);
        int[] neighbors = FindNeighbors(corners, triangles.Flags);

        // MikkTSpace gives a corner that no group reaches the X axis. glTF's V axis points down the image while the Y axis of its normal
        // maps points up, so every sign is the opposite of the original's.
        Vector4[] tangents = new Vector4[cornerCount];
        Array.Fill(tangents, new Vector4(1, 0, 0, 1));

        bool[] assigned = new bool[cornerCount];
        // A group has at most one corner of each triangle.
        List<int> group = new(triangleCount);
        GroupScratch scratch = new();
        for (int corner = 0; corner < cornerCount; corner++)
        {
            if (assigned[corner] || (triangles.Flags[corner / 3] & (TriangleFlags.Degenerate | TriangleFlags.WithoutDirection)) != 0)
            {
                continue;
            }

            CollectGroup(corner, neighbors, triangles.Flags, assigned, group);
            WriteGroupTangents(group, vertices, corners, triangles, scratch, tangents, name);
        }

        CopyToDegenerateTriangles(corners, triangles.Flags, tangents, name);

        for (int corner = 0; corner < cornerCount; corner++)
        {
            tangents[corner] = EnsureUsable(tangents[corner], vertices[corners[corner]].Normal);
        }

        return tangents;
    }

    // Returns for every corner the first vertex the primitive uses with the same position, normal and texture coordinates.
    private int[] WeldVertices(PositionTextureNormalVertex[] vertices, IndexArrays indices, string name)
    {
        Dictionary<PositionTextureNormalVertex, int> welded = new();
        int[] corners = new int[indices.Length];
        for (int corner = 0; corner < corners.Length; corner++)
        {
            int vertex = indices[corner];
            if (!welded.TryGetValue(vertices[vertex], out int first))
            {
                _accessors.Charge(Unsafe.SizeOf<PositionTextureNormalVertex>() + DictionaryEntrySize + sizeof(int), name);
                first = vertex;
                welded.Add(vertices[vertex], first);
            }

            corners[corner] = first;
        }

        return corners;
    }

    // Computes the directions in which U and V grow over each triangle.
    private static Triangles ReadTriangles(PositionTextureNormalVertex[] vertices, int[] corners)
    {
        int count = corners.Length / 3;
        Triangles triangles = new(new Vector3[count], new Vector3[count], new TriangleFlags[count]);
        for (int triangle = 0; triangle < count; triangle++)
        {
            PositionTextureNormalVertex vertex0 = vertices[corners[triangle * 3]];
            PositionTextureNormalVertex vertex1 = vertices[corners[triangle * 3 + 1]];
            PositionTextureNormalVertex vertex2 = vertices[corners[triangle * 3 + 2]];
            if (vertex0.Position == vertex1.Position || vertex0.Position == vertex2.Position || vertex1.Position == vertex2.Position)
            {
                triangles.Flags[triangle] = TriangleFlags.Degenerate;
                continue;
            }

            Vector2 texture1 = vertex1.TextureCoords - vertex0.TextureCoords;
            Vector2 texture2 = vertex2.TextureCoords - vertex0.TextureCoords;
            Vector3 edge1 = vertex1.Position - vertex0.Position;
            Vector3 edge2 = vertex2.Position - vertex0.Position;
            float area = texture1.X * texture2.Y - texture1.Y * texture2.X;
            TriangleFlags flags = area > 0 ? TriangleFlags.PreservesOrientation : TriangleFlags.None;
            bool hasDirection = false;
            if (IsNotZero(area))
            {
                Vector3 directionU = texture2.Y * edge1 - texture1.Y * edge2;
                Vector3 directionV = -texture2.X * edge1 + texture1.X * edge2;
                float lengthU = MathF.Sqrt(Dot(directionU, directionU));
                float lengthV = MathF.Sqrt(Dot(directionV, directionV));
                float sign = area > 0 ? 1 : -1;
                if (IsNotZero(lengthU))
                {
                    triangles.DirectionsU[triangle] = sign / lengthU * directionU;
                }

                if (IsNotZero(lengthV))
                {
                    triangles.DirectionsV[triangle] = sign / lengthV * directionV;
                }

                hasDirection = IsNotZero(lengthU / MathF.Abs(area)) && IsNotZero(lengthV / MathF.Abs(area));
            }

            triangles.Flags[triangle] = hasDirection ? flags : flags | TriangleFlags.WithoutDirection;
        }

        return triangles;
    }

    // Returns for every edge the edge of another triangle that joins the same vertices in the other direction, or None.
    private static int[] FindNeighbors(int[] corners, TriangleFlags[] flags)
    {
        int[] neighbors = new int[corners.Length];
        Array.Fill(neighbors, None);

        Edge[] edges = new Edge[corners.Length];
        int edgeCount = 0;
        for (int corner = 0; corner < corners.Length; corner++)
        {
            if ((flags[corner / 3] & TriangleFlags.Degenerate) == 0)
            {
                int start = corners[corner];
                int end = corners[Next(corner)];
                edges[edgeCount++] = new Edge(Math.Min(start, end), Math.Max(start, end), corner);
            }
        }

        // The original leaves the edges of its last vertex unsorted, so it can miss neighbors there. This finds them.
        edges.AsSpan(0, edgeCount).Sort();

        // More than two triangles can share an edge. In the order of the triangles, each pairs with the first later one that is free
        // and runs the other way. Such partners are taken in order, so one cursor per direction finds them all in one pass.
        int runStart = 0;
        while (runStart < edgeCount)
        {
            int runEnd = runStart + 1;
            while (runEnd < edgeCount && edges[runEnd].Low == edges[runStart].Low && edges[runEnd].High == edges[runStart].High)
            {
                runEnd++;
            }

            int nextForward = runStart;
            int nextBackward = runStart;
            for (int index = runStart; index < runEnd; index++)
            {
                int corner = edges[index].Corner;
                if (neighbors[corner] != None)
                {
                    continue;
                }

                bool forward = IsForward(corner);
                ref int partner = ref forward ? ref nextBackward : ref nextForward;
                partner = Math.Max(partner, index + 1);
                while (partner < runEnd && (IsForward(edges[partner].Corner) == forward || neighbors[edges[partner].Corner] != None))
                {
                    partner++;
                }

                if (partner < runEnd)
                {
                    neighbors[corner] = edges[partner].Corner;
                    neighbors[edges[partner].Corner] = corner;
                }
            }

            runStart = runEnd;
        }

        return neighbors;

        bool IsForward(int corner) => corners[corner] < corners[Next(corner)];
    }

    // Collects the corners around the first one's vertex that are connected through neighbors with the same orientation. Each triangle
    // has two edges at the vertex, so the triangles form a chain or a ring, walked from the first corner in both directions.
    private static void CollectGroup(int first, int[] neighbors, TriangleFlags[] flags, bool[] assigned, List<int> group)
    {
        TriangleFlags orientation = flags[first / 3] & TriangleFlags.PreservesOrientation;
        group.Clear();
        group.Add(first);
        assigned[first] = true;

        for (int edge = neighbors[first]; edge != None; edge = neighbors[Next(edge)])
        {
            if (!TryAdd(Next(edge)))
            {
                break;
            }
        }

        for (int corner = neighbors[Previous(first)]; corner != None; corner = neighbors[Previous(corner)])
        {
            if (!TryAdd(corner))
            {
                break;
            }
        }

        // Sums and comparisons run in the order of the triangles.
        group.Sort();

        bool TryAdd(int corner)
        {
            if (assigned[corner])
            {
                return false;
            }

            int triangle = corner / 3;
            if ((flags[triangle] & TriangleFlags.WithoutDirection) != 0 && !assigned[triangle * 3] && !assigned[triangle * 3 + 1] && !assigned[triangle * 3 + 2])
            {
                // A triangle without a direction of its own takes the orientation of the first group that reaches it.
                flags[triangle] = flags[triangle] & ~TriangleFlags.PreservesOrientation | orientation;
            }

            if ((flags[triangle] & TriangleFlags.PreservesOrientation) != orientation)
            {
                return false;
            }

            assigned[corner] = true;
            group.Add(corner);
            return true;
        }
    }

    // Averages the directions of the group's triangles. A corner leaves out triangles whose direction is the exact opposite of its own,
    // so a group usually has one tangent, and a few in the worst case.
    private void WriteGroupTangents(List<int> group, PositionTextureNormalVertex[] vertices, int[] corners, Triangles triangles, GroupScratch scratch, Vector4[] tangents, string name)
    {
        int count = group.Count;
        Compare((long)count * count, name);
        if (scratch.DirectionsU.Length < count)
        {
            int length = Math.Max(count, 2 * scratch.DirectionsU.Length);
            _accessors.Charge(length * (long)(2 * Unsafe.SizeOf<Vector3>() + sizeof(int)), name);
            scratch.DirectionsU = new Vector3[length];
            scratch.DirectionsV = new Vector3[length];
            scratch.Members = new int[length];
        }

        Vector3 normal = vertices[corners[group[0]]].Normal;
        for (int index = 0; index < count; index++)
        {
            int triangle = group[index] / 3;
            scratch.DirectionsU[index] = Project(triangles.DirectionsU[triangle], normal);
            scratch.DirectionsV[index] = Project(triangles.DirectionsV[triangle], normal);
        }

        float sign = (triangles.Flags[group[0] / 3] & TriangleFlags.PreservesOrientation) != 0 ? -1 : 1;
        Vector3? wholeGroupTangent = null;
        List<(int[] Members, Vector3 Tangent)>? parts = null;
        for (int index = 0; index < count; index++)
        {
            Vector3 directionU = scratch.DirectionsU[index];
            Vector3 directionV = scratch.DirectionsV[index];
            bool withoutDirection = IsWithoutDirection(index);
            int memberCount = 0;
            for (int other = 0; other < count; other++)
            {
                if (withoutDirection || other == index || IsWithoutDirection(other)
                    || (Dot(directionU, scratch.DirectionsU[other]) > -1 && Dot(directionV, scratch.DirectionsV[other]) > -1))
                {
                    scratch.Members[memberCount++] = other;
                }
            }

            ReadOnlySpan<int> members = scratch.Members.AsSpan(0, memberCount);
            Vector3 tangent;
            if (memberCount == count)
            {
                tangent = wholeGroupTangent ??= Average(members);
            }
            else
            {
                tangent = FindOrAddPart(members);
            }

            tangents[group[index]] = new Vector4(tangent, sign);
        }

        bool IsWithoutDirection(int index) => (triangles.Flags[group[index] / 3] & TriangleFlags.WithoutDirection) != 0;

        Vector3 FindOrAddPart(ReadOnlySpan<int> members)
        {
            parts ??= new List<(int[] Members, Vector3 Tangent)>();
            foreach ((int[] partMembers, Vector3 partTangent) in parts)
            {
                Compare(members.Length, name);
                if (members.SequenceEqual(partMembers))
                {
                    return partTangent;
                }
            }

            _accessors.Charge(members.Length * (long)sizeof(int) + Unsafe.SizeOf<(int[], Vector3)>(), name);
            Vector3 tangent = Average(members);
            parts.Add((members.ToArray(), tangent));
            return tangent;
        }

        // Weights each triangle's direction by the triangle's angle at the vertex.
        Vector3 Average(ReadOnlySpan<int> members)
        {
            Vector3 sum = Vector3.Zero;
            foreach (int member in members)
            {
                if (IsWithoutDirection(member))
                {
                    continue;
                }

                int corner = group[member];
                Vector3 position = vertices[corners[corner]].Position;
                Vector3 toPrevious = Project(vertices[corners[Previous(corner)]].Position - position, normal);
                Vector3 toNext = Project(vertices[corners[Next(corner)]].Position - position, normal);
                float angle = (float)Math.Acos(Math.Clamp(Dot(toPrevious, toNext), -1, 1));
                sum += angle * scratch.DirectionsU[member];
            }

            return NormalizeUnlessZero(sum);
        }
    }

    // A triangle with two corners at one position has no area, but its corners take the tangent of a triangle that shares the vertex, so
    // that they do not split it.
    private void CopyToDegenerateTriangles(int[] corners, TriangleFlags[] flags, Vector4[] tangents, string name)
    {
        int degenerateCorners = 3 * flags.Count(triangleFlags => (triangleFlags & TriangleFlags.Degenerate) != 0);
        if (degenerateCorners == 0)
        {
            return;
        }

        // The vertices of these triangles, sorted, and for each the first corner of another triangle. A dictionary would hash an index to
        // itself, so a file could choose indices that all collide.
        _accessors.Charge(2L * degenerateCorners * sizeof(int), name);
        int[] vertices = new int[degenerateCorners];
        int[] sources = new int[degenerateCorners];
        Array.Fill(sources, None);
        int count = 0;
        for (int corner = 0; corner < corners.Length; corner++)
        {
            if ((flags[corner / 3] & TriangleFlags.Degenerate) != 0)
            {
                vertices[count++] = corners[corner];
            }
        }

        Array.Sort(vertices);

        // Binary search finds the same one of equal entries every time, so the others stay unused.
        for (int corner = 0; corner < corners.Length; corner++)
        {
            if ((flags[corner / 3] & TriangleFlags.Degenerate) == 0 && Array.BinarySearch(vertices, corners[corner]) is >= 0 and int index && sources[index] == None)
            {
                sources[index] = corner;
            }
        }

        for (int corner = 0; corner < corners.Length; corner++)
        {
            if ((flags[corner / 3] & TriangleFlags.Degenerate) != 0 && sources[Array.BinarySearch(vertices, corners[corner])] is >= 0 and int source)
            {
                tangents[corner] = tangents[source];
            }
        }
    }

    // Texture coordinates that do not span an area, directions that cancel out and values that overflow can leave no usable tangent. The
    // normal map then has no direction of its own, and any vector perpendicular to the normal gives a valid tangent space.
    private static Vector4 EnsureUsable(Vector4 tangent, Vector3 normal)
    {
        Vector3 direction = tangent.AsVector3();
        // Comparisons with NaN are false, so a tangent that is not finite is replaced too.
        if (MathF.Abs(direction.LengthSquared() - 1) < 0.01f && Vector3.Cross(normal, direction).LengthSquared() > 1e-6f)
        {
            return tangent;
        }

        Vector3 axis = MathF.Abs(normal.X) < 0.7f ? Vector3.UnitX : Vector3.UnitY;
        return new Vector4(Vector3.Normalize(axis - Vector3.Dot(axis, normal) * normal), tangent.W);
    }

    private void Compare(long count, string name)
    {
        if (count > _remainingComparisons)
        {
            throw new InvalidDataException($"{name}: the file needs more than {MaxComparisons} comparisons of triangles around their vertices.");
        }

        _remainingComparisons -= count;
    }

    private static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;

    private static int Previous(int corner) => corner % 3 == 0 ? corner + 2 : corner - 1;

    private static Vector3 Project(Vector3 vector, Vector3 normal) => NormalizeUnlessZero(vector - Dot(normal, vector) * normal);

    private static Vector3 NormalizeUnlessZero(Vector3 vector) =>
        IsNotZero(vector.X) || IsNotZero(vector.Y) || IsNotZero(vector.Z) ? 1 / MathF.Sqrt(Dot(vector, vector)) * vector : vector;

    // Vector3.Dot can add in another order, which rounds differently.
    private static float Dot(Vector3 left, Vector3 right) => left.X * right.X + left.Y * right.Y + left.Z * right.Z;

    private static bool IsNotZero(float value) => MathF.Abs(value) > SmallestNormal;

    [Flags]
    private enum TriangleFlags : byte
    {
        None = 0,
        // Two corners are at the same position.
        Degenerate = 1,
        // The texture coordinates give no direction, so the triangle joins any group and adds nothing to its average.
        WithoutDirection = 2,
        // The texture coordinates run the same way around as the positions, not mirrored.
        PreservesOrientation = 4
    }

    private readonly record struct Triangles(Vector3[] DirectionsU, Vector3[] DirectionsV, TriangleFlags[] Flags);

    private readonly record struct Edge(int Low, int High, int Corner) : IComparable<Edge>
    {
        public int CompareTo(Edge other)
        {
            int result = Low.CompareTo(other.Low);
            if (result == 0)
            {
                result = High.CompareTo(other.High);
            }

            return result == 0 ? Corner.CompareTo(other.Corner) : result;
        }
    }

    // Arrays that every group reuses.
    private sealed class GroupScratch
    {
        public Vector3[] DirectionsU { get; set; } = [];
        public Vector3[] DirectionsV { get; set; } = [];
        public int[] Members { get; set; } = [];
    }
}
