import model_common;

StructuredBuffer<JointMatrix> joints : register(t0, space0);
ConstantBuffer<VertexConstants> vertexConstants : register(b0, space1);
Texture2D<float4> baseColorTexture : register(t0, space2);
SamplerState baseColorSampler : register(s0, space2);
ConstantBuffer<FragmentConstants> fragmentConstants : register(b0, space3);

struct VertexInput
{
    float3 Position : TEXCOORD0;
    float2 TexCoord : TEXCOORD1;
    float3 Normal : TEXCOORD2;
    uint4 Joints : TEXCOORD3;
    float4 Weights : TEXCOORD4;
};

[shader("vertex")]
VertexToFragment vertexMain(VertexInput input)
{
    // The joint matrices place the mesh in the scene, and world places the copy being drawn; normalMatrix is not used here.
    JointMatrix skin = weigh(joints[input.Joints[0]], input.Weights[0]);
    for (int i = 1; i < 4; i++)
    {
        skin = add(skin, weigh(joints[input.Joints[i]], input.Weights[i]));
    }

    skin = place(skin, vertexConstants.world);
    return toFragment(transformPosition(skin, input.Position), transformNormal(skin, input.Normal), input.TexCoord, vertexConstants.viewProjection);
}

[shader("fragment")]
float4 fragmentMain(VertexToFragment input) : SV_Target0
{
    float4 baseColor = baseColorTexture.Sample(baseColorSampler, input.TexCoord) * fragmentConstants.baseColorFactor;
    return shade(input, baseColor, fragmentConstants);
}
