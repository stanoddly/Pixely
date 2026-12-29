import model_common;

ConstantBuffer<VertexConstants> vertexConstants : register(b0, space1);
Texture2D<float4> baseColorTexture : register(t0, space2);
SamplerState baseColorSampler : register(s0, space2);
Texture2D<float4> normalTexture : register(t1, space2);
SamplerState normalSampler : register(s1, space2);
ConstantBuffer<FragmentConstants> fragmentConstants : register(b0, space3);

struct VertexInput
{
    float3 Position : TEXCOORD0;
    float2 TexCoord : TEXCOORD1;
    float3 Normal : TEXCOORD2;
    float4 Tangent : TEXCOORD3;
};

[shader("vertex")]
NormalMappedVertexToFragment vertexMain(VertexInput input)
{
    float3 worldPosition = mul(vertexConstants.world, float4(input.Position, 1.0)).xyz;
    float3 worldNormal = transformNormal((float3x3)vertexConstants.normalMatrix, input.Normal);
    float3x3 world = (float3x3)vertexConstants.world;
    float matrixSizeSquared = dot(world[0], world[0]) + dot(world[1], world[1]) + dot(world[2], world[2]);
    return toNormalMappedFragment(
        worldPosition, worldNormal, mul(world, input.Tangent.xyz), input.Tangent.w, matrixSizeSquared, dot(world[0], cross(world[1], world[2])), input.TexCoord, vertexConstants.viewProjection);
}

[shader("fragment")]
float4 fragmentMain(NormalMappedVertexToFragment input) : SV_Target0
{
    float4 baseColor = baseColorTexture.Sample(baseColorSampler, input.TexCoord) * fragmentConstants.baseColorFactor;
    float3 normalSample = normalTexture.Sample(normalSampler, input.TexCoord).xyz;
    return shadeNormalMapped(input, baseColor, normalSample, fragmentConstants);
}
