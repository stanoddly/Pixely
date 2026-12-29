import model_common;

StructuredBuffer<JointMatrix> joints : register(t0, space0);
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
    uint4 Joints : TEXCOORD3;
    float4 Weights : TEXCOORD4;
    float4 Tangent : TEXCOORD5;
};

[shader("vertex")]
NormalMappedVertexToFragment vertexMain(VertexInput input)
{
    // The joint matrices place the mesh in the scene, and world places the copy being drawn; normalMatrix is not used here.
    JointMatrix skin = weigh(joints[input.Joints[0]], input.Weights[0]);
    for (int i = 1; i < 4; i++)
    {
        skin = add(skin, weigh(joints[input.Joints[i]], input.Weights[i]));
    }

    skin = place(skin, vertexConstants.world);
    float matrixSizeSquared = dot(skin.Row0.xyz, skin.Row0.xyz) + dot(skin.Row1.xyz, skin.Row1.xyz) + dot(skin.Row2.xyz, skin.Row2.xyz);
    return toNormalMappedFragment(
        transformPosition(skin, input.Position), transformNormal(skin, input.Normal), transformDirection(skin, input.Tangent.xyz), input.Tangent.w,
        matrixSizeSquared, getDeterminant(skin), input.TexCoord, vertexConstants.viewProjection);
}

[shader("fragment")]
float4 fragmentMain(NormalMappedVertexToFragment input) : SV_Target0
{
    float4 baseColor = baseColorTexture.Sample(baseColorSampler, input.TexCoord) * fragmentConstants.baseColorFactor;
    float3 normalSample = normalTexture.Sample(normalSampler, input.TexCoord).xyz;
    return shadeNormalMapped(input, baseColor, normalSample, fragmentConstants);
}
