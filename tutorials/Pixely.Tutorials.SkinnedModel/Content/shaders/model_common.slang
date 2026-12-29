// Shared by the model_*.slang programs.

// Matrices are System.Numerics matrices, which use row vectors. Uploaded as they are, the shader reads each one transposed, so
// mul(matrix, column) gives the same result as row * matrix in C#.
struct VertexConstants
{
    float4x4 viewProjection;
    float4x4 world;
    float4x4 normalMatrix;
};

struct FragmentConstants
{
    float4 baseColorFactor;
    // xyz: the direction the light travels, in world space.
    float4 lightDirection;
    float4 cameraPosition;
    // Fragments with less alpha are discarded; negative for materials that are not alpha-masked.
    float alphaCutoff;
    // Read only by the programs with a normal map. normalScale multiplies its X and Y. drawsBackFaces is 1 without culling, otherwise 0.
    float normalScale;
    float drawsBackFaces;
    float padding;
};

struct VertexToFragment
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float2 TexCoord : TEXCOORD2;
};

VertexToFragment toFragment(float3 worldPosition, float3 worldNormal, float2 texCoord, float4x4 viewProjection)
{
    VertexToFragment output;
    output.Position = mul(viewProjection, float4(worldPosition, 1.0));
    output.WorldPosition = worldPosition;
    output.Normal = worldNormal;
    output.TexCoord = texCoord;
    return output;
}

// A transformed normal far shorter than its matrix has no reliable direction, such as under a node collapsed to zero on an axis;
// the untransformed normal stands in then. matrixSizeSquared is the sum of the matrix's squared entries. The threshold is relative to
// it, because a cofactor matrix scales with the square of the model's scale, so a fixed threshold would reject small models.
float3 directionOrFallback(float3 transformed, float matrixSizeSquared, float3 fallback)
{
    return dot(transformed, transformed) > matrixSizeSquared * 1e-12 ? transformed : fallback;
}

// The rows of a System.Numerics matrix, so a row-vector point transforms as p.x * Row0 + p.y * Row1 + p.z * Row2 + p.w * Row3.
// Four float4 rows read the same on every backend, unlike a float4x4 in a storage buffer, whose layout depends on the compiler.
struct JointMatrix
{
    float4 Row0;
    float4 Row1;
    float4 Row2;
    float4 Row3;
};

JointMatrix weigh(JointMatrix joint, float weight)
{
    joint.Row0 *= weight;
    joint.Row1 *= weight;
    joint.Row2 *= weight;
    joint.Row3 *= weight;
    return joint;
}

JointMatrix add(JointMatrix left, JointMatrix right)
{
    left.Row0 += right.Row0;
    left.Row1 += right.Row1;
    left.Row2 += right.Row2;
    left.Row3 += right.Row3;
    return left;
}

// Each row of the joint matrix times world gives the same row of their product, so the result transforms by the joint, then by world.
JointMatrix place(JointMatrix joint, float4x4 world)
{
    joint.Row0 = mul(world, joint.Row0);
    joint.Row1 = mul(world, joint.Row1);
    joint.Row2 = mul(world, joint.Row2);
    joint.Row3 = mul(world, joint.Row3);
    return joint;
}

float3 transformPosition(JointMatrix skin, float3 position)
{
    return position.x * skin.Row0.xyz + position.y * skin.Row1.xyz + position.z * skin.Row2.xyz + skin.Row3.xyz;
}

float3 transformDirection(JointMatrix skin, float3 direction)
{
    return direction.x * skin.Row0.xyz + direction.y * skin.Row1.xyz + direction.z * skin.Row2.xyz;
}

float getDeterminant(JointMatrix skin)
{
    return dot(skin.Row0.xyz, cross(skin.Row1.xyz, skin.Row2.xyz));
}

// Normals transform by the inverse transpose of the blended 3x3, which is its cofactor matrix divided by its determinant. The rows of
// the cofactor matrix are these cross products. Multiplying by the sign of the determinant instead of dividing keeps normals pointing
// outward under mirroring; the length does not matter because the result is normalized.
float3 transformNormal(JointMatrix skin, float3 normal)
{
    float3 c0 = cross(skin.Row1.xyz, skin.Row2.xyz);
    float3 c1 = cross(skin.Row2.xyz, skin.Row0.xyz);
    float3 c2 = cross(skin.Row0.xyz, skin.Row1.xyz);
    float3 transformed = (normal.x * c0 + normal.y * c1 + normal.z * c2) * (getDeterminant(skin) < 0.0 ? -1.0 : 1.0);
    return directionOrFallback(transformed, dot(c0, c0) + dot(c1, c1) + dot(c2, c2), normal);
}

// normalMatrix is the cofactor matrix of world, the inverse transpose up to scale, which keeps normals perpendicular under any scale or
// mirroring.
float3 transformNormal(float3x3 normalMatrix, float3 normal)
{
    float matrixSizeSquared = dot(normalMatrix[0], normalMatrix[0]) + dot(normalMatrix[1], normalMatrix[1]) + dot(normalMatrix[2], normalMatrix[2]);
    return directionOrFallback(mul(normalMatrix, normal), matrixSizeSquared, normal);
}

float4 light(float4 baseColor, float3 normal, FragmentConstants constants)
{
    float diffuse = max(dot(normal, -normalize(constants.lightDirection.xyz)), 0.0);
    // Linear light: the sRGB swapchain encodes it on write.
    return float4(baseColor.rgb * (0.25 + 0.75 * diffuse), baseColor.a);
}

float4 shade(VertexToFragment input, float4 baseColor, FragmentConstants constants)
{
    if (baseColor.a < constants.alphaCutoff)
    {
        discard;
    }

    float3 normal = normalize(input.Normal);
    // Light the side that faces the camera. This lights the back of a double-sided face, and it needs no winding, so a mirrored
    // model needs no flag.
    if (dot(normal, constants.cameraPosition.xyz - input.WorldPosition) < 0.0)
    {
        normal = -normal;
    }

    return light(baseColor, normal, constants);
}

struct NormalMappedVertexToFragment
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    // xyz: the unit tangent, or zero where the transform left none. w: the sign of the bitangent.
    float4 Tangent : TEXCOORD2;
    float2 TexCoord : TEXCOORD3;
};

// worldTangent is the tangent transformed like a position, without the translation. matrixSizeSquared and determinant are of that
// transform's 3x3.
NormalMappedVertexToFragment toNormalMappedFragment(
    float3 worldPosition, float3 worldNormal, float3 worldTangent, float tangentSign, float matrixSizeSquared, float determinant, float2 texCoord, float4x4 viewProjection)
{
    NormalMappedVertexToFragment output;
    output.Position = mul(viewProjection, float4(worldPosition, 1.0));
    output.WorldPosition = worldPosition;
    output.Normal = normalize(worldNormal);
    bool collapsed = dot(worldTangent, worldTangent) <= matrixSizeSquared * 1e-12;
    // The transformed normal is kept pointing outward, so under mirroring the cross product with the tangent points the wrong way.
    output.Tangent = float4(collapsed ? float3(0.0) : normalize(worldTangent), determinant < 0.0 ? -tangentSign : tangentSign);
    output.TexCoord = texCoord;
    return output;
}

float4 shadeNormalMapped(NormalMappedVertexToFragment input, float4 baseColor, float3 normalSample, FragmentConstants constants)
{
    // The normal of the flat triangle, on the side that faces the camera. Derivatives come before discard, which can end them.
    float3 faceNormal = cross(ddx(input.WorldPosition), ddy(input.WorldPosition));
    faceNormal = dot(faceNormal, constants.cameraPosition.xyz - input.WorldPosition) < 0.0 ? -faceNormal : faceNormal;

    if (baseColor.a < constants.alphaCutoff)
    {
        discard;
    }

    // Normal maps are baked for interpolated vectors that are not normalized again, and for a bitangent computed from them.
    float3 normal = input.Normal;
    float3 tangent = input.Tangent.xyz;
    float3 bitangent = cross(normal, tangent) * (input.Tangent.w < 0.0 ? -1.0 : 1.0);
    float3 mapped = (normalSample * 2.0 - 1.0) * float3(constants.normalScale, constants.normalScale, 1.0);
    // The bitangent is zero where the transform collapsed the tangent, or left it parallel to the normal.
    float3 worldNormal = dot(bitangent, bitangent) > 1e-6 ? mapped.x * tangent + mapped.y * bitangent + mapped.z * normal : normal;

    // Seen from behind, the back of a double-sided face, the vertex normal points away from the side that is drawn. The mapped normal
    // cannot tell, as shade does, because it can lean away from the camera on a front face too. Like shade, this needs no winding.
    bool isBackFace = constants.drawsBackFaces > 0.0 && dot(normal, faceNormal) < 0.0;
    return light(baseColor, normalize(isBackFace ? -worldNormal : worldNormal), constants);
}
