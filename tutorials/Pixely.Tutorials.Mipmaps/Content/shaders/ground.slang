// System.Numerics matrices use row vectors. Uploaded as they are, the shader reads each one transposed, so mul(matrix, column)
// gives the same result as row * matrix in C#.
struct VertexConstants
{
    float4x4 viewProjection;
};

ConstantBuffer<VertexConstants> vertexConstants : register(b0, space1);
Texture2D<float4> groundTexture : register(t0, space2);
SamplerState groundSampler : register(s0, space2);

struct VertexInput
{
    float3 Position : TEXCOORD0;
    float2 TexCoord : TEXCOORD1;
};

struct VertexToFragment
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
};

[shader("vertex")]
VertexToFragment vertexMain(VertexInput input)
{
    VertexToFragment output;
    output.Position = mul(vertexConstants.viewProjection, float4(input.Position, 1.0));
    output.TexCoord = input.TexCoord;
    return output;
}

[shader("fragment")]
float4 fragmentMain(VertexToFragment input) : SV_Target0
{
    return groundTexture.Sample(groundSampler, input.TexCoord);
}
