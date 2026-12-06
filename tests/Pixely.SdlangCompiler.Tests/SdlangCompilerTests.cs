using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pixely.ShaderCommon;

namespace Pixely.SdlangCompiler.Tests;

public class SdlangCompilerTests
{
    private const string ShaderContent = """
                                         struct VertexInput
                                         {
                                             float3 Position : POSITION;
                                         };

                                         struct VertexToFragment
                                         {
                                             float4 Position : SV_Position;
                                         };

                                         [shader("vertex")]
                                         VertexToFragment vertexMain(VertexInput input)
                                         {
                                             VertexToFragment output;
                                             output.Position = float4(input.Position, 1.0);
                                             return output;
                                         }

                                         [shader("fragment")]
                                         float4 fragmentMain(VertexToFragment input) : SV_Target0
                                         {
                                             return float4(1.0);
                                         }
                                         """;

    private const string ShaderWithSourceDependencies = """
                                                        #include "shared $ sources/included # [value].slang"
                                                        import imported;

                                                        struct VertexInput
                                                        {
                                                            float3 Position : POSITION;
                                                        };

                                                        struct VertexToFragment
                                                        {
                                                            float4 Position : SV_Position;
                                                        };

                                                        [shader("vertex")]
                                                        VertexToFragment vertexMain(VertexInput input)
                                                        {
                                                            VertexToFragment output;
                                                            output.Position = float4(input.Position, 1.0);
                                                            return output;
                                                        }

                                                        [shader("fragment")]
                                                        float4 fragmentMain(VertexToFragment input) : SV_Target0
                                                        {
                                                            return includedColor() + importedColor();
                                                        }
                                                        """;

    private const string IncludedShaderSource = """
                                                 float4 includedColor()
                                                 {
                                                     return float4(0.25, 0.0, 0.0, 0.0);
                                                 }
                                                 """;

    private const string UpdatedIncludedShaderSource = """
                                                        float4 includedColor()
                                                        {
                                                            return float4(0.5, 0.0, 0.0, 0.0);
                                                        }
                                                        """;

    private const string ImportedShaderSource = """
                                                 public float4 importedColor()
                                                 {
                                                     return float4(0.0, 0.25, 0.0, 1.0);
                                                 }
                                                 """;

    private const string UpdatedImportedShaderSource = """
                                                        public float4 importedColor()
                                                        {
                                                            return float4(0.0, 0.5, 0.0, 1.0);
                                                        }
                                                        """;

    private const string ValidVertexShaderWithBindings = """
                                                         struct VertexInput {
                                                             float3 position : POSITION;
                                                             float2 texCoord : TEXCOORD0;
                                                         };

                                                         struct VertexOutput {
                                                             float4 position : SV_Position;
                                                             float2 texCoord : TEXCOORD0;
                                                         };

                                                         cbuffer VertexUniforms : register(b0, space1) {
                                                             float4x4 transform;
                                                         };

                                                         Texture2D<float4> myTexture : register(t0, space0);
                                                         SamplerState mySampler : register(s0, space0);

                                                         [shader("vertex")]
                                                         VertexOutput vertexMain(VertexInput input) {
                                                             VertexOutput output;
                                                             output.position = mul(transform, float4(input.position, 1.0));
                                                             output.texCoord = input.texCoord;
                                                             return output;
                                                         }

                                                         [shader("fragment")]
                                                         float4 fragmentMain(VertexOutput input) : SV_Target0 {
                                                             return input.position;
                                                         }
                                                         """;

    private const string VertexShaderWithSystemValueInputs = """
                                                            struct VertexInput {
                                                                float3 position : POSITION;
                                                                uint vertexId : SV_VertexID;
                                                                uint instanceId : SV_InstanceID;
                                                            };

                                                            struct VertexToFragment {
                                                                float4 position : SV_Position;
                                                            };

                                                            [shader("vertex")]
                                                            VertexToFragment vertexMain(VertexInput input)
                                                            {
                                                                VertexToFragment output;
                                                                output.position = float4(input.position.xy, float(input.vertexId + input.instanceId), 1.0);
                                                                return output;
                                                            }

                                                            [shader("fragment")]
                                                            float4 fragmentMain(VertexToFragment input) : SV_Target0
                                                            {
                                                                return input.position;
                                                            }
                                                            """;

    // Slang keeps VertexToFragment for the helper and copies nointerpolation onto its members without @location.
    private const string FragmentShaderPassingFlatInputToHelper = """
                                                                  struct VertexToFragment {
                                                                      float4 position : SV_Position;
                                                                      nointerpolation float4 color : TEXCOORD0;
                                                                  };

                                                                  struct VertexInput {
                                                                      float3 position : POSITION;
                                                                      float4 color : COLOR0;
                                                                  };

                                                                  float4 shade(VertexToFragment input) {
                                                                      return input.color;
                                                                  }

                                                                  [shader("vertex")]
                                                                  VertexToFragment vertexMain(VertexInput input) {
                                                                      VertexToFragment output;
                                                                      output.position = float4(input.position, 1.0);
                                                                      output.color = input.color;
                                                                      return output;
                                                                  }

                                                                  [shader("fragment")]
                                                                  float4 fragmentMain(VertexToFragment input) : SV_Target {
                                                                      return shade(input);
                                                                  }
                                                                  """;

    // vertexMain returns the struct a helper also returns, so the struct is stage output and keeps its @location.
    private const string VertexShaderReturningHelperStruct = """
                                                              struct VertexInput {
                                                                  float3 position : POSITION;
                                                                  float4 color : COLOR0;
                                                              };

                                                              struct VertexToFragment {
                                                                  float4 position : SV_Position;
                                                                  float4 color : TEXCOORD0;
                                                              };

                                                              VertexToFragment toFragment(float3 position, float4 color) {
                                                                  VertexToFragment output;
                                                                  output.position = float4(position, 1.0);
                                                                  output.color = color;
                                                                  return output;
                                                              }

                                                              [shader("vertex")]
                                                              VertexToFragment vertexMain(VertexInput input) {
                                                                  return toFragment(input.position, input.color);
                                                              }

                                                              [shader("fragment")]
                                                              float4 fragmentMain(VertexToFragment input) : SV_Target {
                                                                  return input.color;
                                                              }
                                                              """;

    // Slang keeps @location on Targets for the helper and turns both of its SV_Target semantics into @location(0).
    private const string FragmentShaderCopyingTargetsFromHelper = """
                                                              struct VertexInput {
                                                                  float3 position : POSITION;
                                                              };

                                                              struct VertexToFragment {
                                                                  float4 position : SV_Position;
                                                              };

                                                              struct Targets {
                                                                  float4 color : SV_Target0;
                                                                  float depth : SV_Target1;
                                                              };

                                                              struct TargetsWithDepth {
                                                                  float4 color : SV_Target0;
                                                                  float depth : SV_Target1;
                                                                  float fragmentDepth : SV_Depth;
                                                              };

                                                              Targets targetsOf(float4 color, float depth) {
                                                                  Targets targets;
                                                                  targets.color = color;
                                                                  targets.depth = depth;
                                                                  return targets;
                                                              }

                                                              [shader("vertex")]
                                                              VertexToFragment vertexMain(VertexInput input) {
                                                                  VertexToFragment output;
                                                                  output.position = float4(input.position, 1.0);
                                                                  return output;
                                                              }

                                                              [shader("fragment")]
                                                              TargetsWithDepth fragmentMain(VertexToFragment input) {
                                                                  Targets inner = targetsOf(float4(1.0, 0.0, 0.0, 1.0), input.position.z);
                                                                  TargetsWithDepth targets;
                                                                  targets.color = inner.color;
                                                                  targets.depth = inner.depth;
                                                                  targets.fragmentDepth = input.position.z;
                                                                  return targets;
                                                              }
                                                              """;

    private const string ValidFragmentShaderWithBindings = """
                                                           struct FragmentInput {
                                                               float4 position : SV_Position;
                                                               float2 texCoord : TEXCOORD0;
                                                           };

                                                           struct VertexInput {
                                                               float3 position : POSITION;
                                                               float2 texCoord : TEXCOORD0;
                                                           };

                                                           cbuffer FragmentUniforms : register(b0, space3) {
                                                               float4 tintColor;
                                                           };

                                                           Texture2D<float4> albedo : register(t0, space2);
                                                           SamplerState albedoSampler : register(s0, space2);

                                                           [shader("vertex")]
                                                           FragmentInput vertexMain(VertexInput input) {
                                                               FragmentInput output;
                                                               output.position = float4(input.position, 1.0);
                                                               output.texCoord = input.texCoord;
                                                               return output;
                                                           }

                                                           [shader("fragment")]
                                                           float4 fragmentMain(FragmentInput input) : SV_Target {
                                                               return albedo.Sample(albedoSampler, input.texCoord) * tintColor;
                                                           }
                                                           """;

    private const string ValidComputeShaderWithBindings = """
                                                          RWTexture2D<float4> outputTexture : register(u0, space1);

                                                          ConstantBuffer<float> time : register(b0, space2);

                                                          [numthreads(8, 8, 1)]
                                                          [shader("compute")]
                                                          void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                          {
                                                              outputTexture[dispatchThreadID.xy] = float4(time, 0.0, 0.0, 1.0);
                                                          }
                                                          """;

    private const string FragmentShaderWithTwoTextureSamplerPairsAndStorageBuffer = """
                                                                                    struct FragmentInput {
                                                                                        float4 position : SV_Position;
                                                                                        float2 texCoord : TEXCOORD0;
                                                                                    };

                                                                                    struct VertexInput {
                                                                                        float3 position : POSITION;
                                                                                        float2 texCoord : TEXCOORD0;
                                                                                    };

                                                                                    cbuffer FragmentUniforms : register(b0, space3) {
                                                                                        float4 tintColor;
                                                                                    };

                                                                                    Texture2D<float4> albedo : register(t0, space2);
                                                                                    SamplerState albedoSampler : register(s0, space2);
                                                                                    Texture2D<float4> normal : register(t1, space2);
                                                                                    SamplerState normalSampler : register(s1, space2);
                                                                                    StructuredBuffer<float4> palette : register(t2, space2);

                                                                                    [shader("vertex")]
                                                                                    FragmentInput vertexMain(VertexInput input) {
                                                                                        FragmentInput output;
                                                                                        output.position = float4(input.position, 1.0);
                                                                                        output.texCoord = input.texCoord;
                                                                                        return output;
                                                                                    }

                                                                                    [shader("fragment")]
                                                                                    float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                                        return albedo.Sample(albedoSampler, input.texCoord) * tintColor + normal.Sample(normalSampler, input.texCoord) + palette[0];
                                                                                    }
                                                                                    """;

    private const string ComputeShaderWithReadOnlyAndReadWriteResources = """
                                                                          Texture2D<float4> source : register(t0, space0);
                                                                          SamplerState sourceSampler : register(s0, space0);
                                                                          StructuredBuffer<float4> weights : register(t1, space0);
                                                                          RWTexture2D<float4> outputTexture : register(u0, space1);
                                                                          RWStructuredBuffer<float4> totals : register(u1, space1);

                                                                          ConstantBuffer<float> time : register(b0, space2);

                                                                          [numthreads(8, 8, 1)]
                                                                          [shader("compute")]
                                                                          void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                                          {
                                                                              float4 sample = source.SampleLevel(sourceSampler, float2(dispatchThreadID.xy) / 8.0, 0.0);
                                                                              outputTexture[dispatchThreadID.xy] = sample * weights[0] * time;
                                                                              totals[0] += sample;
                                                                          }
                                                                          """;

    private const string FragmentShaderWrongUniformSpace = """
                                                           struct FragmentInput {
                                                               float4 position : SV_Position;
                                                           };

                                                           struct VertexInput {
                                                               float3 position : POSITION;
                                                           };

                                                           cbuffer FragmentUniforms : register(b0, space0) {
                                                               float4 tintColor;
                                                           };

                                                           [shader("vertex")]
                                                           FragmentInput vertexMain(VertexInput input) {
                                                               FragmentInput output;
                                                               output.position = float4(input.position, 1.0);
                                                               return output;
                                                           }

                                                           [shader("fragment")]
                                                           float4 fragmentMain(FragmentInput input) : SV_Target {
                                                               return tintColor;
                                                           }
                                                           """;

    private const string FragmentShaderUniformIndexGap = """
                                                         struct FragmentInput {
                                                             float4 position : SV_Position;
                                                         };

                                                         struct VertexInput {
                                                             float3 position : POSITION;
                                                         };

                                                         ConstantBuffer<float4> tintColor : register(b1, space3);

                                                         [shader("vertex")]
                                                         FragmentInput vertexMain(VertexInput input) {
                                                             FragmentInput output;
                                                             output.position = float4(input.position, 1.0);
                                                             return output;
                                                         }

                                                         [shader("fragment")]
                                                         float4 fragmentMain(FragmentInput input) : SV_Target {
                                                             return tintColor;
                                                         }
                                                         """;

    private const string VertexShaderWrongUniformSpace = """
                                                         cbuffer VertexUniforms : register(b0, space3) {
                                                             float4x4 transform;
                                                         };

                                                         struct VertexInput {
                                                             float3 position : POSITION;
                                                         };

                                                         struct VertexOutput {
                                                             float4 position : SV_Position;
                                                         };

                                                         [shader("vertex")]
                                                         VertexOutput vertexMain(VertexInput input) {
                                                             VertexOutput output;
                                                             output.position = mul(transform, float4(input.position, 1.0));
                                                             return output;
                                                         }

                                                         [shader("fragment")]
                                                         float4 fragmentMain(VertexOutput input) : SV_Target0 {
                                                             return input.position;
                                                         }
                                                         """;

    private const string FragmentShaderWrongTextureSpace = """
                                                           struct FragmentInput {
                                                               float4 position : SV_Position;
                                                               float2 texCoord : TEXCOORD0;
                                                           };

                                                           struct VertexInput {
                                                               float3 position : POSITION;
                                                               float2 texCoord : TEXCOORD0;
                                                           };

                                                           Texture2D<float4> albedo : register(t0, space0);
                                                           SamplerState albedoSampler : register(s0, space0);

                                                           [shader("vertex")]
                                                           FragmentInput vertexMain(VertexInput input) {
                                                               FragmentInput output;
                                                               output.position = float4(input.position, 1.0);
                                                               output.texCoord = input.texCoord;
                                                               return output;
                                                           }

                                                           [shader("fragment")]
                                                           float4 fragmentMain(FragmentInput input) : SV_Target {
                                                               return albedo.Sample(albedoSampler, input.texCoord);
                                                           }
                                                           """;

    private const string FragmentShaderWrongIndexOrder = """
                                                         struct FragmentInput {
                                                             float4 position : SV_Position;
                                                             float2 texCoord : TEXCOORD0;
                                                         };

                                                         struct VertexInput {
                                                             float3 position : POSITION;
                                                             float2 texCoord : TEXCOORD0;
                                                         };

                                                         StructuredBuffer<float4> myData : register(t0, space2);
                                                         Texture2D<float4> albedo : register(t1, space2);
                                                         SamplerState albedoSampler : register(s0, space2);

                                                         [shader("vertex")]
                                                         FragmentInput vertexMain(VertexInput input) {
                                                             FragmentInput output;
                                                             output.position = float4(input.position, 1.0);
                                                             output.texCoord = input.texCoord;
                                                             return output;
                                                         }

                                                         [shader("fragment")]
                                                         float4 fragmentMain(FragmentInput input) : SV_Target {
                                                             return albedo.Sample(albedoSampler, input.texCoord) + myData[0];
                                                         }
                                                         """;

    private const string VertexShaderMismatchedSamplerIndex = """
                                                              struct VertexInput {
                                                                  float3 position : POSITION;
                                                                  float2 texCoord : TEXCOORD0;
                                                              };

                                                              struct VertexOutput {
                                                                  float4 position : SV_Position;
                                                                  float4 color : COLOR0;
                                                              };

                                                              Texture2D<float4> albedo : register(t0, space0);
                                                              SamplerState albedoSampler : register(s1, space0);

                                                              [shader("vertex")]
                                                              VertexOutput vertexMain(VertexInput input) {
                                                                  VertexOutput output;
                                                                  output.position = float4(input.position, 1.0);
                                                                  output.color = albedo.SampleLevel(albedoSampler, input.texCoord, 0.0);
                                                                  return output;
                                                              }

                                                              [shader("fragment")]
                                                              float4 fragmentMain(VertexOutput input) : SV_Target0 {
                                                                  return input.color;
                                                              }
                                                              """;

    private const string FragmentShaderMismatchedSamplerIndex = """
                                                                struct FragmentInput {
                                                                    float4 position : SV_Position;
                                                                    float2 texCoord : TEXCOORD0;
                                                                };

                                                                struct VertexInput {
                                                                    float3 position : POSITION;
                                                                    float2 texCoord : TEXCOORD0;
                                                                };

                                                                Texture2D<float4> albedo : register(t0, space2);
                                                                SamplerState albedoSampler : register(s1, space2);

                                                                [shader("vertex")]
                                                                FragmentInput vertexMain(VertexInput input) {
                                                                    FragmentInput output;
                                                                    output.position = float4(input.position, 1.0);
                                                                    output.texCoord = input.texCoord;
                                                                    return output;
                                                                }

                                                                [shader("fragment")]
                                                                float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                    return albedo.Sample(albedoSampler, input.texCoord);
                                                                }
                                                                """;

    private const string ComputeShaderMismatchedSamplerIndex = """
                                                               Texture2D<float4> inputTexture : register(t0, space0);
                                                               SamplerState inputSampler : register(s1, space0);
                                                               RWTexture2D<float4> outputTexture : register(u0, space1);

                                                               [numthreads(8, 8, 1)]
                                                               [shader("compute")]
                                                               void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                               {
                                                                   float2 uv = float2(dispatchThreadID.xy) / float2(8.0, 8.0);
                                                                   outputTexture[dispatchThreadID.xy] = inputTexture.SampleLevel(inputSampler, uv, 0.0);
                                                               }
                                                               """;

    private string _testDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "SdlangCompilerTests_" + Guid.NewGuid());
        Directory.CreateDirectory(_testDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    [Test]
    public void CompileShader_CreatesMetadataFile()
    {
        // Arrange
        string shaderPath = Path.Combine(_testDir, "test_shader.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        // Act
        compiler.Compile([shaderPath], force: true);

        // Assert
        string metadataPath = Path.Combine(_testDir, ".generated", "test_shader.metadata.json");
        Assert.That(File.Exists(metadataPath), Is.True, "Metadata file should be created");

        string json = File.ReadAllText(metadataPath);

        GraphicsShaderProgramMetadataDto? metadata = JsonSerializer.Deserialize(
            json,
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        Assert.That(metadata.Kind, Is.EqualTo(ShaderKindDto.Graphics));
        AssertGraphicsGeneratedTargets(metadata, "test_shader");
        Assert.That(metadata.SourceHash, Is.Not.Empty);
        Assert.That(metadata.SourceDependencies, Is.EqualTo(new[] { "test_shader.slang" }));

        using JsonDocument document = JsonDocument.Parse(json);
        Assert.That(document.RootElement.GetProperty("vertex").TryGetProperty("entryPoint", out JsonElement _), Is.False);
        Assert.That(document.RootElement.GetProperty("fragment").TryGetProperty("entryPoint", out JsonElement _), Is.False);
        Assert.That(document.RootElement.TryGetProperty("threadCountX", out JsonElement _), Is.False);
    }

    [Test]
    [Platform(Exclude = "Win")]
    public void CompileShader_SymbolicLinkInShaderPath_UsesRelativeSourceDependency()
    {
        string shaderDirectory = Path.Combine(_testDir, "shaders");
        string shaderDirectoryLink = Path.Combine(_testDir, "linked-shaders");
        Directory.CreateDirectory(shaderDirectory);
        Directory.CreateSymbolicLink(shaderDirectoryLink, shaderDirectory);
        string shaderPath = Path.Combine(shaderDirectoryLink, "test_shader.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.Combine(shaderDirectoryLink, ".generated", "test_shader.metadata.json");
        GraphicsShaderProgramMetadataDto metadata = ReadGraphicsMetadata(metadataPath);
        Assert.That(metadata.SourceDependencies, Is.EqualTo(new[] { "test_shader.slang" }));
    }

    [Test]
    public void CompileShader_ObsoleteGeneratedFiles_RemovesThem()
    {
        string shaderPath = Path.Combine(_testDir, "current.slang");
        string otherShaderPath = Path.Combine(_testDir, "other.slang");
        File.WriteAllText(shaderPath, ShaderContent);
        File.WriteAllText(otherShaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath, otherShaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string obsoleteCurrentOutput = Path.Combine(generatedDirectory, "current.spv");
        string removedMetadata = Path.Combine(generatedDirectory, "removed.metadata.json");
        string removedOutput = Path.Combine(generatedDirectory, "removed.vertex.spv");
        string retainedFile = Path.Combine(generatedDirectory, "retained.txt");
        File.WriteAllBytes(obsoleteCurrentOutput, [0]);
        File.Copy(Path.Combine(generatedDirectory, "current.metadata.json"), removedMetadata);
        File.WriteAllBytes(removedOutput, [0]);
        File.WriteAllText(retainedFile, "not a generated shader output");

        compiler.Compile([shaderPath], force: false);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(obsoleteCurrentOutput), Is.False);
            Assert.That(File.Exists(removedMetadata), Is.False);
            Assert.That(File.Exists(removedOutput), Is.False);
            Assert.That(File.Exists(Path.Combine(generatedDirectory, "other.vertex.spv")), Is.True);
            Assert.That(File.Exists(Path.Combine(generatedDirectory, "other.metadata.json")), Is.True);
            Assert.That(File.Exists(retainedFile), Is.True);
        });
    }

    [TestCase("{\"name\":\"vertexMain\"}", "bindings array")]
    [TestCase("{\"name\":\"vertexMain\",\"bindings\":{}}", "bindings array")]
    [TestCase("{\"name\":\"vertexMain\",\"bindings\":[0]}", "malformed binding")]
    [TestCase(
        "{\"name\":\"vertexMain\",\"bindings\":[{\"name\":\"color\",\"binding\":{}}]}",
        "malformed binding")]
    [TestCase(
        "{\"name\":\"vertexMain\",\"bindings\":[{\"name\":\"color\",\"binding\":{\"used\":true}}]}",
        "malformed binding")]
    public void GetUsedParameterNames_MalformedReflection_Throws(string json, string expectedMessage)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        ShaderCompilationException? exception = Assert.Throws<ShaderCompilationException>(() =>
            SdlangCompiler.GetUsedParameterNames(document.RootElement));

        Assert.That(exception.Message, Does.Contain(expectedMessage));
    }

    [Test]
    public void CompileShader_MissingGeneratedShader_Recompiles()
    {
        string shaderPath = Path.Combine(_testDir, "missing_output.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedShaderPath = Path.Combine(_testDir, ".generated", "missing_output.vertex.spv");
        File.Delete(generatedShaderPath);

        compiler.Compile([shaderPath], force: false);

        Assert.That(File.Exists(generatedShaderPath), Is.True);
    }

    [Test]
    public void CompileShader_MissingSourceDependencies_Recompiles()
    {
        string shaderPath = Path.Combine(_testDir, "legacy_metadata.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string generatedShaderPath = Path.Combine(generatedDirectory, "legacy_metadata.vertex.spv");
        string metadataPath = Path.Combine(generatedDirectory, "legacy_metadata.metadata.json");
        JsonObject metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        metadata.Remove("sourceDependencies");
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        File.WriteAllBytes(generatedShaderPath, [0]);

        compiler.Compile([shaderPath], force: false);

        Assert.That(new FileInfo(generatedShaderPath).Length, Is.GreaterThan(1));
    }

    [Test]
    public void CompileShader_LegacyMetadataFormat_Recompiles()
    {
        string shaderPath = Path.Combine(_testDir, "legacy_format.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string generatedShaderPath = Path.Combine(generatedDirectory, "legacy_format.vertex.spv");
        string metadataPath = Path.Combine(generatedDirectory, "legacy_format.metadata.json");
        JsonObject metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        metadata.Remove("kind");
        metadata["stage"] = "Vertex";
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        File.WriteAllBytes(generatedShaderPath, [0]);

        compiler.Compile([shaderPath], force: false);

        Assert.That(new FileInfo(generatedShaderPath).Length, Is.GreaterThan(1));
    }

    [Test]
    public void CompileShader_LegacyTargetSet_RecompilesWithDxil()
    {
        string shaderPath = Path.Combine(_testDir, "legacy_targets.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string dxilPath = Path.Combine(generatedDirectory, "legacy_targets.vertex.dxil");
        string metadataPath = Path.Combine(generatedDirectory, "legacy_targets.metadata.json");
        JsonObject metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        JsonArray shaders = metadata["vertex"]!["shaders"]!.AsArray();
        JsonNode dxilShader = shaders.Single(shader => shader!["format"]!.GetValue<string>() == "Dxil")!;
        shaders.Remove(dxilShader);
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        File.WriteAllBytes(dxilPath, [0]);

        compiler.Compile([shaderPath], force: false);

        GraphicsShaderProgramMetadataDto updatedMetadata = JsonSerializer.Deserialize(
            File.ReadAllText(metadataPath),
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto)!;
        Assert.That(new FileInfo(dxilPath).Length, Is.GreaterThan(1));
        AssertGraphicsGeneratedTargets(updatedMetadata, "legacy_targets");
    }

    [Test]
    public void CompileShader_LegacyGraphicsEntryPointNames_Recompiles()
    {
        string shaderPath = Path.Combine(_testDir, "legacy_entry_points.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string spirvPath = Path.Combine(generatedDirectory, "legacy_entry_points.vertex.spv");
        string metadataPath = Path.Combine(generatedDirectory, "legacy_entry_points.metadata.json");
        JsonObject metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        JsonArray vertexShaders = metadata["vertex"]!["shaders"]!.AsArray();
        JsonNode vertexSpirv = vertexShaders.Single(shader => shader!["format"]!.GetValue<string>() == "SpirV")!;
        vertexSpirv["entryPoint"] = "main";
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        File.WriteAllBytes(spirvPath, [0]);

        compiler.Compile([shaderPath], force: false);

        GraphicsShaderProgramMetadataDto updatedMetadata = ReadGraphicsMetadata(metadataPath);
        Assert.That(new FileInfo(spirvPath).Length, Is.GreaterThan(1));
        AssertGraphicsGeneratedTargets(updatedMetadata, "legacy_entry_points");
    }

    [Test]
    public void CompileShader_StageEntryPointsInMetadata_Recompiles()
    {
        string shaderPath = Path.Combine(_testDir, "stage_entry_points.slang");
        File.WriteAllText(shaderPath, ShaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string spirvPath = Path.Combine(generatedDirectory, "stage_entry_points.vertex.spv");
        string metadataPath = Path.Combine(generatedDirectory, "stage_entry_points.metadata.json");
        JsonObject metadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        metadata["vertex"]!["entryPoint"] = "vertexMain";
        metadata["fragment"]!["entryPoint"] = "fragmentMain";
        File.WriteAllText(metadataPath, metadata.ToJsonString());
        File.WriteAllBytes(spirvPath, [0]);

        compiler.Compile([shaderPath], force: false);

        JsonObject updatedMetadata = JsonNode.Parse(File.ReadAllText(metadataPath))!.AsObject();
        Assert.Multiple(() =>
        {
            Assert.That(new FileInfo(spirvPath).Length, Is.GreaterThan(1));
            Assert.That(updatedMetadata["vertex"]!["entryPoint"], Is.Null);
            Assert.That(updatedMetadata["fragment"]!["entryPoint"], Is.Null);
        });
    }

    [Test]
    public void CompileShader_SourceDependencyChanges_RecompilesGeneratedShaders()
    {
        string shaderPath = Path.Combine(_testDir, "dependency_shader.slang");
        string includedDirectory = Path.Combine(_testDir, "shared $ sources");
        string includedShaderPath = Path.Combine(includedDirectory, "included # [value].slang");
        string importedShaderPath = Path.Combine(_testDir, "imported.slang");
        Directory.CreateDirectory(includedDirectory);
        File.WriteAllText(shaderPath, ShaderWithSourceDependencies);
        File.WriteAllText(includedShaderPath, IncludedShaderSource);
        File.WriteAllText(importedShaderPath, ImportedShaderSource);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        string spirvPath = Path.Combine(generatedDirectory, "dependency_shader.fragment.spv");
        string metalPath = Path.Combine(generatedDirectory, "dependency_shader.fragment.metal");
        string metadataPath = Path.Combine(generatedDirectory, "dependency_shader.metadata.json");
        byte[] originalSpirv = File.ReadAllBytes(spirvPath);
        string originalMetal = File.ReadAllText(metalPath);
        GraphicsShaderProgramMetadataDto originalMetadata = ReadGraphicsMetadata(metadataPath);

        Assert.That(originalMetadata.SourceDependencies, Is.EqualTo(new[]
        {
            "dependency_shader.slang",
            "imported.slang",
            "shared $ sources/included # [value].slang"
        }));

        File.WriteAllText(includedShaderPath, UpdatedIncludedShaderSource);
        compiler.Compile([shaderPath], force: false);

        byte[] includedUpdateSpirv = File.ReadAllBytes(spirvPath);
        string includedUpdateMetal = File.ReadAllText(metalPath);
        GraphicsShaderProgramMetadataDto includedUpdateMetadata = ReadGraphicsMetadata(metadataPath);
        Assert.That(includedUpdateMetadata.SourceHash, Is.Not.EqualTo(originalMetadata.SourceHash));
        Assert.That(includedUpdateSpirv, Is.Not.EqualTo(originalSpirv));
        Assert.That(includedUpdateMetal, Is.Not.EqualTo(originalMetal));

        File.WriteAllText(importedShaderPath, UpdatedImportedShaderSource);
        compiler.Compile([shaderPath], force: false);

        GraphicsShaderProgramMetadataDto importedUpdateMetadata = ReadGraphicsMetadata(metadataPath);
        Assert.That(importedUpdateMetadata.SourceHash, Is.Not.EqualTo(includedUpdateMetadata.SourceHash));
        Assert.That(File.ReadAllBytes(spirvPath), Is.Not.EqualTo(includedUpdateSpirv));
        Assert.That(File.ReadAllText(metalPath), Is.Not.EqualTo(includedUpdateMetal));
        Assert.That(File.Exists(Path.Combine(generatedDirectory, "imported.spv")), Is.False);
        Assert.That(File.Exists(Path.Combine(generatedDirectory, "included # [value].spv")), Is.False);
    }

    [Test]
    public void CompileShader_VertexShaderWithSystemValueInputs_ReadsIndicesWithoutDrawParameters()
    {
        string shaderPath = Path.Combine(_testDir, "system_values.slang");
        File.WriteAllText(shaderPath, VertexShaderWithSystemValueInputs);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        HashSet<int> capabilities = SpirVCapabilities.Read(Path.Combine(generatedDirectory, "system_values.vertex.spv"));
        string metal = File.ReadAllText(Path.Combine(generatedDirectory, "system_values.vertex.metal"));

        Assert.That(capabilities, Does.Not.Contain(SpirVCapabilities.DrawParameters));
        Assert.That(metal, Does.Not.Contain("base_instance").And.Not.Contain("base_vertex"));
    }

    [TestCase("sv_vertexid")]
    [TestCase("SV_VertexId")]
    [TestCase("SV_StartVertexLocation")]
    public void CompileShader_VertexShaderReadingDrawParameters_Throws(string vertexIdSemantic)
    {
        string shaderPath = Path.Combine(_testDir, "draw_parameters.slang");
        File.WriteAllText(shaderPath, VertexShaderWithSystemValueInputs.Replace("SV_VertexID", vertexIdSemantic));

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        ShaderCompilationException? exception = Assert.Throws<ShaderCompilationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(exception.Message, Does.Contain("shaderDrawParameters"));
    }

    [Test]
    public void CompileShader_FailedCompileThenRestoredSource_KeepsPreviousOutputs()
    {
        string shaderPath = Path.Combine(_testDir, "restored.slang");
        File.WriteAllText(shaderPath, VertexShaderWithSystemValueInputs);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: false);

        string generatedDirectory = Path.Combine(_testDir, ".generated");
        Dictionary<string, string> originalOutputs = HashGeneratedFiles(generatedDirectory);

        // The SPIR-V target writes its output before the draw parameters check rejects it.
        File.WriteAllText(shaderPath, VertexShaderWithSystemValueInputs.Replace("SV_VertexID", "SV_StartVertexLocation"));
        Assert.Throws<ShaderCompilationException>(() => compiler.Compile([shaderPath], force: false));

        // A skipped compile leaves the metadata's timestamp alone, so the outputs are the cached ones, not a fresh compile.
        string metadataPath = Path.Combine(generatedDirectory, "restored.metadata.json");
        DateTime metadataWriteTime = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(metadataPath, metadataWriteTime);
        File.WriteAllText(shaderPath, VertexShaderWithSystemValueInputs);
        compiler.Compile([shaderPath], force: false);

        Assert.That(File.GetLastWriteTimeUtc(metadataPath), Is.EqualTo(metadataWriteTime));
        Assert.That(HashGeneratedFiles(generatedDirectory), Is.EquivalentTo(originalOutputs));
    }

    [Test]
    public void CompileShader_ValidVertexShaderWithBindings_Succeeds()
    {
        string shaderPath = Path.Combine(_testDir, "valid_vertex.slang");
        File.WriteAllText(shaderPath, ValidVertexShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.Combine(_testDir, ".generated", "valid_vertex.metadata.json");
        GraphicsShaderProgramMetadataDto metadata = JsonSerializer.Deserialize(
            File.ReadAllText(metadataPath),
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto)!;
        AssertGraphicsGeneratedTargets(metadata, "valid_vertex");
    }

    [Test]
    public void CompileShader_ValidFragmentShaderWithBindings_Succeeds()
    {
        string shaderPath = Path.Combine(_testDir, "valid_fragment.slang");
        File.WriteAllText(shaderPath, ValidFragmentShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.Combine(_testDir, ".generated", "valid_fragment.metadata.json");
        GraphicsShaderProgramMetadataDto metadata = JsonSerializer.Deserialize(
            File.ReadAllText(metadataPath),
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto)!;
        AssertGraphicsGeneratedTargets(metadata, "valid_fragment");
    }

    [Test]
    public void CompileShader_ValidFragmentShaderWithBindings_PairsTextureAndSamplerOnOneSpirVBinding()
    {
        string shaderPath = Path.Combine(_testDir, "spirv_bindings.slang");
        File.WriteAllText(shaderPath, ValidFragmentShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        Dictionary<string, SpirVBinding> bindings = SpirVBindings.Read(
            Path.Combine(_testDir, ".generated", "spirv_bindings.fragment.spv"));

        Assert.Multiple(() =>
        {
            // SDL GPU binds a sampled texture and its sampler as one combined image sampler descriptor,
            // so both have to land on the binding named by their register index, in the space's set.
            Assert.That(bindings["albedo"], Is.EqualTo(new SpirVBinding(2, 0)));
            Assert.That(bindings["albedoSampler"], Is.EqualTo(new SpirVBinding(2, 0)));
            Assert.That(bindings["FragmentUniforms"], Is.EqualTo(new SpirVBinding(3, 0)));
        });
    }

    [Test]
    public void CompileShader_ValidComputeShaderWithBindings_CreatesComputeMetadata()
    {
        string shaderPath = Path.Combine(_testDir, "valid_compute.slang");
        File.WriteAllText(shaderPath, ValidComputeShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.Combine(_testDir, ".generated", "valid_compute.metadata.json");
        Assert.That(File.Exists(metadataPath), Is.True);

        string json = File.ReadAllText(metadataPath);
        ComputeShaderMetadataDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.ComputeShaderMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        Assert.That(metadata.Stage, Is.EqualTo(ShaderStageDto.Compute));
        Assert.That(metadata.ThreadCountX, Is.EqualTo(8));
        Assert.That(metadata.ThreadCountY, Is.EqualTo(8));
        Assert.That(metadata.ThreadCountZ, Is.EqualTo(1));
        AssertGeneratedTargets(metadata.Shaders, "valid_compute", "computeMain");
    }

    [Test]
    public void CompileShader_ComputeEntryPointNamedMain_ThrowsCompilationException()
    {
        string shaderPath = Path.Combine(_testDir, "main_compute.slang");
        File.WriteAllText(shaderPath, ValidComputeShaderWithBindings.Replace("computeMain", "main", StringComparison.Ordinal));

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        ShaderCompilationException? exception = Assert.Throws<ShaderCompilationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(exception.Message, Does.Contain("must be named 'computeMain'"));
    }

    [Test]
    public void CompileShader_FragmentShaderWrongUniformSpace_ThrowsValidationException()
    {
        string shaderPath = Path.Combine(_testDir, "invalid_fragment.slang");
        File.WriteAllText(shaderPath, FragmentShaderWrongUniformSpace);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("space 0"));
        Assert.That(ex.Message, Does.Contain("space 3"));
        Assert.That(ex.Message, Does.Contain("uniform buffers"));
    }

    [Test]
    public void CompileShader_VertexShaderWrongUniformSpace_ThrowsValidationException()
    {
        string shaderPath = Path.Combine(_testDir, "invalid_vertex.slang");
        File.WriteAllText(shaderPath, VertexShaderWrongUniformSpace);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("space 3"));
        Assert.That(ex.Message, Does.Contain("space 1"));
        Assert.That(ex.Message, Does.Contain("uniform buffers"));
    }

    [Test]
    public void CompileShader_FragmentShaderUniformIndexGap_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderUniformIndexGap);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("'tintColor'"));
        Assert.That(ex.Message, Does.Contain("has index 1, but expected 0"));
    }

    [Test]
    public void CompileShader_FragmentShaderWrongTextureSpace_ThrowsValidationException()
    {
        string shaderPath = Path.Combine(_testDir, "invalid_texture.slang");
        File.WriteAllText(shaderPath, FragmentShaderWrongTextureSpace);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("space 0"));
        Assert.That(ex.Message, Does.Contain("space 2"));
    }

    [Test]
    public void CompileShader_FragmentShaderWrongIndexOrder_ThrowsValidationException()
    {
        string shaderPath = Path.Combine(_testDir, "invalid_order.slang");
        File.WriteAllText(shaderPath, FragmentShaderWrongIndexOrder);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("index"));
    }

    [TestCase(VertexShaderMismatchedSamplerIndex)]
    [TestCase(FragmentShaderMismatchedSamplerIndex)]
    [TestCase(ComputeShaderMismatchedSamplerIndex)]
    public void CompileShader_MismatchedSamplerTextureIndex_ThrowsValidationException(string shaderContent)
    {
        string shaderPath = CreateTemporaryShaderFile(shaderContent);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() =>
            compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("same index and space"));
    }

    [Test]
    public void CompileShader_ValidFragmentShaderWithBindings_InterleavesTextureAndSamplerInWgsl()
    {
        string shaderPath = CreateTemporaryShaderFile(ValidFragmentShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");

        // SDL GPU's WebGPU backend reads the bind group layout out of the WGSL text and expects each sampled
        // texture to be followed by its sampler, with no gap, and uniforms in their own group by slot.
        Assert.Multiple(() =>
        {
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(0\) var albedo_\d+ : texture_2d<f32>"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(1\) var albedoSampler_\d+ : sampler"));
            Assert.That(wgsl, Does.Match(@"@group\(3\) @binding\(0\) var<uniform> FragmentUniforms_\d+ :"));
        });
    }

    [Test]
    public void CompileShader_TwoTextureSamplerPairsAndStorageBuffer_AssignsDenseWgslBindings()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithTwoTextureSamplerPairsAndStorageBuffer);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");

        Assert.Multiple(() =>
        {
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(0\) var albedo_\d+ : texture_2d<f32>"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(1\) var albedoSampler_\d+ : sampler"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(2\) var normal_\d+ : texture_2d<f32>"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(3\) var normalSampler_\d+ : sampler"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(4\) var<storage, read> palette_\d+ :"));
            Assert.That(wgsl, Does.Match(@"@group\(3\) @binding\(0\) var<uniform> FragmentUniforms_\d+ :"));
        });
    }

    [Test]
    public void CompileShader_ComputeShaderWithReadOnlyAndReadWriteResources_AssignsWgslBindingsPerGroup()
    {
        string shaderPath = CreateTemporaryShaderFile(ComputeShaderWithReadOnlyAndReadWriteResources);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, null);

        Assert.Multiple(() =>
        {
            Assert.That(wgsl, Does.Match(@"@group\(0\) @binding\(0\) var source_\d+ : texture_2d<f32>"));
            Assert.That(wgsl, Does.Match(@"@group\(0\) @binding\(1\) var sourceSampler_\d+ : sampler"));
            Assert.That(wgsl, Does.Match(@"@group\(0\) @binding\(2\) var<storage, read> weights_\d+ :"));
            Assert.That(wgsl, Does.Match(@"@group\(1\) @binding\(0\) var outputTexture_\d+ : texture_storage_2d<"));
            Assert.That(wgsl, Does.Match(@"@group\(1\) @binding\(1\) var<storage, read_write> totals_\d+ :"));
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(0\) var<uniform> time_\d+ :"));
        });
    }

    [TestCase("float")]
    [TestCase("float2")]
    [TestCase("float4")]
    public void CompileShader_UnfilterableTexture_AddsWebGpuDirectiveForItsBinding(string texelType)
    {
        string shaderPath = CreateTemporaryShaderFile(CreateFragmentShaderWithMarkedResource(
            $"[Unfilterable] Texture2D<{texelType}> depth : register(t1, space2);\nSamplerState depthSampler : register(s1, space2);",
            "depth.Sample(depthSampler, float2(0.5, 0.5)).x"));

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");
        List<string> directives = Regex.Matches(wgsl, @"SDLGPU_ForceAllowSamplingForTexture\(\d+, \d+\)").Select(match => match.Value).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(wgsl, Does.Match(@"@group\(2\) @binding\(2\) var depth_\d+ : texture_2d<f32>"));
            Assert.That(directives, Is.EqualTo(new[] { "SDLGPU_ForceAllowSamplingForTexture(2, 2)" }));
        });
    }

    [Test]
    public void CompileShader_UnfilterableTextureInComputeShader_AddsWebGpuDirectiveForGroupZero()
    {
        string shaderPath = CreateTemporaryShaderFile("""
                                                      #include "pixely.slang"

                                                      Texture2D<float4> source : register(t0, space0);
                                                      SamplerState sourceSampler : register(s0, space0);
                                                      [Unfilterable] Texture2D<float> depths : register(t1, space0);
                                                      SamplerState depthSampler : register(s1, space0);
                                                      RWTexture2D<float4> outputTexture : register(u0, space1);

                                                      [numthreads(8, 8, 1)]
                                                      [shader("compute")]
                                                      void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                      {
                                                          float2 uv = float2(dispatchThreadID.xy) / 8.0;
                                                          outputTexture[dispatchThreadID.xy] = source.SampleLevel(sourceSampler, uv, 0.0) * depths.SampleLevel(depthSampler, uv, 0.0);
                                                      }
                                                      """);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, null);
        List<string> directives = Regex.Matches(wgsl, @"SDLGPU_ForceAllowSamplingForTexture\(\d+, \d+\)").Select(match => match.Value).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(wgsl, Does.Match(@"@group\(0\) @binding\(2\) var depths_\d+ : texture_2d<f32>"));
            Assert.That(directives, Is.EqualTo(new[] { "SDLGPU_ForceAllowSamplingForTexture(0, 2)" }));
        });
    }

    [Test]
    public void CalculateCompilerConfigurationHash_BuiltInIncludeChanges_ChangesHash()
    {
        string includeDirectory = Path.Combine(_testDir, "include");
        Directory.CreateDirectory(includeDirectory);
        string includePath = Path.Combine(includeDirectory, "pixely.slang");
        File.WriteAllText(includePath, "struct UnfilterableAttribute {};");
        byte[] original = SdlangCompiler.CalculateCompilerConfigurationHash(includeDirectory);

        File.WriteAllText(includePath, "struct UnfilterableAttribute { int unused; };");

        Assert.That(SdlangCompiler.CalculateCompilerConfigurationHash(includeDirectory), Is.Not.EqualTo(original));
    }

    [Test]
    public void CompileShader_WithoutUnfilterableTexture_AddsNoWebGpuDirective()
    {
        string shaderPath = CreateTemporaryShaderFile(ValidFragmentShaderWithBindings);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        Assert.That(ReadGeneratedWgsl(shaderPath, "fragment"), Does.Not.Contain("SDLGPU_ForceAllowSamplingForTexture"));
    }

    [Test]
    public void CompileShader_IncludesPixelySlang_RecordsOnlyTheShaderAsSourceDependency()
    {
        string shaderPath = CreateTemporaryShaderFile(CreateFragmentShaderWithMarkedResource(
            "[Unfilterable] Texture2D<float> depth : register(t1, space2);\nSamplerState depthSampler : register(s1, space2);",
            "depth.Sample(depthSampler, float2(0.5, 0.5))"));

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.Combine(_testDir, ".generated", $"{Path.GetFileNameWithoutExtension(shaderPath)}.metadata.json");
        Assert.That(ReadGraphicsMetadata(metadataPath).SourceDependencies, Is.EqualTo(new[] { Path.GetFileName(shaderPath) }));
    }

    [TestCase("[Unfilterable] SamplerState depthSampler : register(s1, space2);\nTexture2D<float> depth : register(t1, space2);", "depth.Sample(depthSampler, float2(0.5, 0.5))", "depthSampler")]
    [TestCase("[Unfilterable] StructuredBuffer<float> depths : register(t1, space2);", "depths[0]", "depths")]
    [TestCase("[Unfilterable] Texture2D<uint> ids : register(t1, space2);\nSamplerState idSampler : register(s1, space2);", "float(ids.Load(int3(0, 0, 0)))", "ids")]
    public void CompileShader_UnfilterableOnOtherThanFloatTexture_ThrowsValidationException(string declarations, string read, string parameter)
    {
        string shaderPath = CreateTemporaryShaderFile(CreateFragmentShaderWithMarkedResource(declarations, read));

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));
        Assert.That(ex.Message, Does.Contain($"'{parameter}'").And.Contain("[Unfilterable]"));
    }

    [Test]
    public void CompileShader_UnfilterableOnReadWriteTexture_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile("""
                                                      #include "pixely.slang"

                                                      [Unfilterable] RWTexture2D<float> depths : register(u0, space1);

                                                      [numthreads(8, 8, 1)]
                                                      [shader("compute")]
                                                      void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                      {
                                                          depths[dispatchThreadID.xy] = 1.0;
                                                      }
                                                      """);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));
        Assert.That(ex.Message, Does.Contain("'depths'").And.Contain("[Unfilterable]"));
    }

    // A graphics shader that includes pixely.slang, samples a float4 texture at slot 0 and adds the given read of the declared resources.
    private static string CreateFragmentShaderWithMarkedResource(string declarations, string read) => $$"""
        #include "pixely.slang"

        struct VertexInput {
            float3 position : POSITION;
        };

        struct FragmentInput {
            float4 position : SV_Position;
        };

        Texture2D<float4> albedo : register(t0, space2);
        SamplerState albedoSampler : register(s0, space2);
        {{declarations}}

        [shader("vertex")]
        FragmentInput vertexMain(VertexInput input) {
            FragmentInput output;
            output.position = float4(input.position, 1.0);
            return output;
        }

        [shader("fragment")]
        float4 fragmentMain(FragmentInput input) : SV_Target {
            return albedo.Sample(albedoSampler, float2(0.5, 0.5)) * {{read}};
        }
        """;

    [Test]
    public void CompileShader_WgslDeclaresEveryBindingOnce()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithTwoTextureSamplerPairsAndStorageBuffer);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");
        List<string> bindings = System.Text.RegularExpressions.Regex.Matches(wgsl, @"@group\(\d+\) @binding\(\d+\)")
            .Select(match => match.Value)
            .ToList();

        Assert.That(bindings, Is.Unique);
        Assert.That(wgsl, Does.Not.Match(@"@binding\(\d+\) @group"), "every declaration was rewritten");
    }

    [Test]
    public void CompileShader_FlatInputStructPassedToHelper_KeepsInterpolateOnlyWithLocationInWgsl()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderPassingFlatInputToHelper);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");

        List<string> interpolated = wgsl.Split('\n').Where(line => line.Contains("@interpolate", StringComparison.Ordinal)).ToList();

        Assert.That(interpolated, Is.Not.Empty.And.All.Contain("@location("));
    }

    [Test]
    public void CompileShader_TargetsStructReturnedByHelper_KeepsLocationOnlyOnStageOutputInWgsl()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderCopyingTargetsFromHelper);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "fragment");

        List<string> locations = Regex.Matches(wgsl, @"@location\(\d+\)").Select(location => location.Value).ToList();

        Assert.That(locations, Is.EquivalentTo(new[] { "@location(0)", "@location(1)" }));
    }

    [Test]
    public void CompileShader_VertexOutputStructReturnedByHelper_KeepsLocationOnStageInputAndOutputInWgsl()
    {
        string shaderPath = CreateTemporaryShaderFile(VertexShaderReturningHelperStruct);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string wgsl = ReadGeneratedWgsl(shaderPath, "vertex");

        List<string> locations = Regex.Matches(wgsl, @"@location\(\d+\)").Select(location => location.Value).ToList();

        Assert.That(locations, Is.EquivalentTo(new[] { "@location(0)", "@location(0)", "@location(1)" }));
    }

    private string ReadGeneratedWgsl(string shaderPath, string? stage)
    {
        string shaderName = Path.GetFileNameWithoutExtension(shaderPath);
        string filename = stage == null ? $"{shaderName}.wgsl" : $"{shaderName}.{stage}.wgsl";
        return File.ReadAllText(Path.Combine(_testDir, ".generated", filename));
    }

    private const string FragmentShaderWithStructStorageBuffer = """
                                                                 struct FragmentInput {
                                                                     float4 position : SV_Position;
                                                                 };

                                                                 struct VertexInput {
                                                                     float3 position : POSITION;
                                                                 };

                                                                 struct MyData {
                                                                     float4 position;
                                                                     float2 texCoord;
                                                                     float intensity;
                                                                 };

                                                                 StructuredBuffer<MyData> dataBuffer : register(t0, space2);

                                                                 [shader("vertex")]
                                                                 FragmentInput vertexMain(VertexInput input) {
                                                                     FragmentInput output;
                                                                     output.position = float4(input.position, 1.0);
                                                                     return output;
                                                                 }

                                                                 [shader("fragment")]
                                                                 float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                     MyData d = dataBuffer[0];
                                                                     return d.position * d.intensity;
                                                                 }
                                                                 """;

    private const string FragmentShaderWithPrimitiveStorageBuffer = """
                                                                     struct FragmentInput {
                                                                         float4 position : SV_Position;
                                                                     };

                                                                     struct VertexInput {
                                                                         float3 position : POSITION;
                                                                     };

                                                                     StructuredBuffer<float4> colorBuffer : register(t0, space2);

                                                                     [shader("vertex")]
                                                                     FragmentInput vertexMain(VertexInput input) {
                                                                         FragmentInput output;
                                                                         output.position = float4(input.position, 1.0);
                                                                         return output;
                                                                     }

                                                                     [shader("fragment")]
                                                                     float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                         return colorBuffer[0];
                                                                     }
                                                                     """;

    [Test]
    public void CompileShader_FragmentShaderWithStructStorageBuffer_StoresElementSize()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithStructStorageBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.ChangeExtension(
            Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)),
            ".metadata.json");
        string json = File.ReadAllText(metadataPath);

        GraphicsShaderProgramMetadataDto? metadata = JsonSerializer.Deserialize(
            json,
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        // MyData: float4 (16) + float2 (8) + float (4) = 28 bytes at slot 0
        Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(28u));
        Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes.Slot1, Is.EqualTo(0u));
    }

    [Test]
    public void CompileShader_FragmentShaderWithPrimitiveStorageBuffer_StoresElementSize()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithPrimitiveStorageBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metadataPath = Path.ChangeExtension(
            Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)),
            ".metadata.json");
        string json = File.ReadAllText(metadataPath);

        GraphicsShaderProgramMetadataDto? metadata = JsonSerializer.Deserialize(
            json,
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        // float4: 4 floats * 4 bytes = 16 bytes at slot 0
        Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(16u));
    }

    [Test]
    public void CompileShader_FragmentStorageBufferAfterTextures_StoresElementSizeAtSdlSlot()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithTwoTextureSamplerPairsAndStorageBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        GraphicsShaderProgramMetadataDto metadata = ReadGraphicsMetadata(Path.ChangeExtension(Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)), ".metadata.json"));

        // 'palette' is register t2 behind two sampled textures, so SDL binds it at storage buffer slot 0.
        Assert.Multiple(() =>
        {
            Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(16u));
            Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes.Slot2, Is.EqualTo(0u));
            Assert.That(metadata.Fragment.BindingLayout.StructuredStorageBuffers, Is.EqualTo((byte)0b1));
        });
    }

    private const string VertexShaderWithTwoStorageBuffersAfterTexture = """
                                                                         Texture2D<float4> heightMap : register(t0, space0);
                                                                         SamplerState heightMapSampler : register(s0, space0);
                                                                         StructuredBuffer<float4> offsets : register(t1, space0);
                                                                         StructuredBuffer<float2> scales : register(t2, space0);

                                                                         struct VertexInput {
                                                                             float3 position : POSITION;
                                                                             uint instanceId : SV_InstanceID;
                                                                         };

                                                                         struct VertexToFragment {
                                                                             float4 position : SV_Position;
                                                                         };

                                                                         [shader("vertex")]
                                                                         VertexToFragment vertexMain(VertexInput input) {
                                                                             float height = heightMap.SampleLevel(heightMapSampler, float2(0.0, 0.0), 0.0).x;
                                                                             float2 scale = scales[input.instanceId];
                                                                             VertexToFragment output;
                                                                             output.position = float4(input.position * float3(scale, height), 1.0) + offsets[input.instanceId];
                                                                             return output;
                                                                         }

                                                                         [shader("fragment")]
                                                                         float4 fragmentMain(VertexToFragment input) : SV_Target {
                                                                             return float4(1.0, 1.0, 1.0, 1.0);
                                                                         }
                                                                         """;

    [Test]
    public void CompileShader_VertexStorageBuffersAfterTexture_StoresEachElementSizeAtItsSdlSlot()
    {
        string shaderPath = CreateTemporaryShaderFile(VertexShaderWithTwoStorageBuffersAfterTexture);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        GraphicsShaderProgramMetadataDto metadata = ReadGraphicsMetadata(Path.ChangeExtension(Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)), ".metadata.json"));

        // 'offsets' (float4) is t1 and 'scales' (float2) is t2 behind one sampled texture, so SDL binds them at slots 0 and 1.
        Assert.Multiple(() =>
        {
            Assert.That(metadata.Vertex.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(16u));
            Assert.That(metadata.Vertex.BindingLayout.StorageBufferElementSizes.Slot1, Is.EqualTo(8u));
            Assert.That(metadata.Vertex.BindingLayout.StorageBufferElementSizes.Slot2, Is.EqualTo(0u));
        });
    }

    // The read-only and read-write spaces have a different number of textures in front of their buffers, and every
    // buffer has its own element size, so a buffer recorded under the wrong slot or with the other space's offset fails.
    private const string ComputeShaderWithStorageBuffersAfterTextures = """
                                                                        Texture2D<float4> source : register(t0, space0);
                                                                        SamplerState sourceSampler : register(s0, space0);
                                                                        Texture2D<float4> mask : register(t1, space0);
                                                                        SamplerState maskSampler : register(s1, space0);
                                                                        StructuredBuffer<float4> weights : register(t2, space0);
                                                                        StructuredBuffer<float> biases : register(t3, space0);
                                                                        RWTexture2D<float4> outputTexture : register(u0, space1);
                                                                        RWStructuredBuffer<float2> totals : register(u1, space1);
                                                                        RWStructuredBuffer<uint> counts : register(u2, space1);

                                                                        [numthreads(8, 8, 1)]
                                                                        [shader("compute")]
                                                                        void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                                        {
                                                                            float2 uv = float2(dispatchThreadID.xy) / 8.0;
                                                                            float4 sample = source.SampleLevel(sourceSampler, uv, 0.0) * mask.SampleLevel(maskSampler, uv, 0.0);
                                                                            outputTexture[dispatchThreadID.xy] = sample * weights[0] + biases[0];
                                                                            totals[0] += sample.xy;
                                                                            counts[0] += 1;
                                                                        }
                                                                        """;

    [Test]
    public void CompileShader_ComputeStorageBuffersAfterTextures_StoresEachElementSizeAtItsSdlSlot()
    {
        string shaderPath = CreateTemporaryShaderFile(ComputeShaderWithStorageBuffersAfterTextures);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string json = File.ReadAllText(Path.ChangeExtension(Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)), ".metadata.json"));
        ComputeShaderMetadataDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.ComputeShaderMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(metadata.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(16u));
            Assert.That(metadata.BindingLayout.StorageBufferElementSizes.Slot1, Is.EqualTo(4u));
            Assert.That(metadata.BindingLayout.StorageBufferElementSizes.Slot2, Is.EqualTo(0u));
            Assert.That(metadata.BindingLayout.ReadWriteStorageBufferElementSizes.Slot0, Is.EqualTo(8u));
            Assert.That(metadata.BindingLayout.ReadWriteStorageBufferElementSizes.Slot1, Is.EqualTo(4u));
            Assert.That(metadata.BindingLayout.ReadWriteStorageBufferElementSizes.Slot2, Is.EqualTo(0u));
        });
    }

    private const string ComputeShaderWithByteAddressBuffers = """
                                                               ByteAddressBuffer source : register(t0, space0);
                                                               RWByteAddressBuffer destination : register(u0, space1);

                                                               [numthreads(64, 1, 1)]
                                                               [shader("compute")]
                                                               void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                               {
                                                                   destination.Store(dispatchThreadID.x * 4, source.Load(dispatchThreadID.x * 4) + 1);
                                                               }
                                                               """;

    [Test]
    public void CompileShader_ComputeShaderWithByteAddressBuffers_ClassifiesStorageBuffersWithoutElementSize()
    {
        string shaderPath = Path.Combine(_testDir, "byte_address.slang");
        File.WriteAllText(shaderPath, ComputeShaderWithByteAddressBuffers);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string json = File.ReadAllText(Path.Combine(_testDir, ".generated", "byte_address.metadata.json"));
        ComputeShaderMetadataDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.ComputeShaderMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(metadata.BindingLayout.BindingCounts.NumStorageBuffers, Is.EqualTo(1));
            Assert.That(metadata.BindingLayout.BindingCounts.NumReadWriteStorageBuffers, Is.EqualTo(1));
            Assert.That(metadata.BindingLayout.BindingCounts.NumStorageTextures, Is.EqualTo(0));
            Assert.That(metadata.BindingLayout.BindingCounts.NumReadWriteStorageTextures, Is.EqualTo(0));
            Assert.That(metadata.BindingLayout.StorageBufferElementSizes.Slot0, Is.EqualTo(0u));
            Assert.That(metadata.BindingLayout.ReadWriteStorageBufferElementSizes.Slot0, Is.EqualTo(0u));
            Assert.That(metadata.BindingLayout.StructuredStorageBuffers, Is.EqualTo((byte)0));
            Assert.That(metadata.BindingLayout.ReadWriteStructuredStorageBuffers, Is.EqualTo((byte)0));
        });
        AssertGeneratedTargets(metadata.Shaders, "byte_address", "computeMain");
    }

    // Structured and byte address buffers alternate behind textures in both spaces. 'weights' has a matrix element, whose
    // size the reflection cannot tell, so only its shape can mark its slot structured.
    private const string ComputeShaderWithStructuredAndByteAddressBuffers = """
                                                                            Texture2D<float4> source : register(t0, space0);
                                                                            SamplerState sourceSampler : register(s0, space0);
                                                                            StructuredBuffer<float4x4> weights : register(t1, space0);
                                                                            ByteAddressBuffer raw : register(t2, space0);
                                                                            StructuredBuffer<float> biases : register(t3, space0);
                                                                            RWTexture2D<float4> outputTexture : register(u0, space1);
                                                                            RWByteAddressBuffer rawTotals : register(u1, space1);
                                                                            RWStructuredBuffer<uint> counts : register(u2, space1);

                                                                            [numthreads(8, 8, 1)]
                                                                            [shader("compute")]
                                                                            void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                                            {
                                                                                float4 sample = source.SampleLevel(sourceSampler, float2(dispatchThreadID.xy) / 8.0, 0.0);
                                                                                outputTexture[dispatchThreadID.xy] = mul(weights[0], sample) + biases[0] + asfloat(raw.Load(0));
                                                                                rawTotals.Store(0, asuint(sample.x));
                                                                                counts[0] += 1;
                                                                            }
                                                                            """;

    [Test]
    public void CompileShader_ComputeStructuredAndByteAddressBuffers_MarksStructuredSlots()
    {
        string shaderPath = CreateTemporaryShaderFile(ComputeShaderWithStructuredAndByteAddressBuffers);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string json = File.ReadAllText(Path.ChangeExtension(Path.Combine(_testDir, ".generated", Path.GetFileName(shaderPath)), ".metadata.json"));
        ComputeShaderMetadataDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.ComputeShaderMetadataDto);

        // Read-only slots 0 and 2 are structured and slot 1 is raw; read-write slot 0 is raw and slot 1 structured.
        Assert.That(metadata, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(metadata.BindingLayout.StructuredStorageBuffers, Is.EqualTo((byte)0b101));
            Assert.That(metadata.BindingLayout.ReadWriteStructuredStorageBuffers, Is.EqualTo((byte)0b10));
        });
    }

    private const string FragmentShaderWithTextureArray = """
                                                          struct FragmentInput {
                                                              float4 position : SV_Position;
                                                          };

                                                          struct VertexInput {
                                                              float3 position : POSITION;
                                                          };

                                                          Texture2D textures[2] : register(t0, space2);
                                                          SamplerState textureSampler : register(s0, space2);

                                                          [shader("vertex")]
                                                          FragmentInput vertexMain(VertexInput input) {
                                                              FragmentInput output;
                                                              output.position = float4(input.position, 1.0);
                                                              return output;
                                                          }

                                                          [shader("fragment")]
                                                          float4 fragmentMain(FragmentInput input) : SV_Target {
                                                              return textures[0].Sample(textureSampler, input.position.xy) + textures[1].Sample(textureSampler, input.position.xy);
                                                          }
                                                          """;

    [Test]
    public void CompileShader_FragmentShaderWithTextureArray_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithTextureArray);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("'textures' in the fragment shader is an array of Texture2D"));
    }

    private const string FragmentShaderWithConstantBufferArray = """
                                                                 struct FragmentInput {
                                                                     float4 position : SV_Position;
                                                                 };

                                                                 struct VertexInput {
                                                                     float3 position : POSITION;
                                                                 };

                                                                 ConstantBuffer<float4> tints[2] : register(b0, space3);

                                                                 [shader("vertex")]
                                                                 FragmentInput vertexMain(VertexInput input) {
                                                                     FragmentInput output;
                                                                     output.position = float4(input.position, 1.0);
                                                                     return output;
                                                                 }

                                                                 [shader("fragment")]
                                                                 float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                     return tints[0] + tints[1];
                                                                 }
                                                                 """;

    [Test]
    public void CompileShader_FragmentShaderWithConstantBufferArray_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithConstantBufferArray);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("'tints' in the fragment shader is an array of ConstantBuffer<T>"));
    }

    private const string FragmentShaderWithTypedBuffer = """
                                                         struct FragmentInput {
                                                             float4 position : SV_Position;
                                                         };

                                                         struct VertexInput {
                                                             float3 position : POSITION;
                                                         };

                                                         Buffer<float4> colors : register(t0, space2);

                                                         [shader("vertex")]
                                                         FragmentInput vertexMain(VertexInput input) {
                                                             FragmentInput output;
                                                             output.position = float4(input.position, 1.0);
                                                             return output;
                                                         }

                                                         [shader("fragment")]
                                                         float4 fragmentMain(FragmentInput input) : SV_Target {
                                                             return colors[0];
                                                         }
                                                         """;

    [Test]
    public void CompileShader_FragmentShaderWithTypedBuffer_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile(FragmentShaderWithTypedBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("'colors' in the fragment shader is a Buffer<T>"));
    }

    private const string ComputeShaderWithReadWriteTypedBuffer = """
                                                                 RWBuffer<float4> colors : register(u0, space1);

                                                                 [numthreads(64, 1, 1)]
                                                                 [shader("compute")]
                                                                 void computeMain(uint3 dispatchThreadID : SV_DispatchThreadID)
                                                                 {
                                                                     colors[dispatchThreadID.x] = float4(1.0, 0.0, 0.0, 1.0);
                                                                 }
                                                                 """;

    [Test]
    public void CompileShader_ComputeShaderWithReadWriteTypedBuffer_ThrowsValidationException()
    {
        string shaderPath = CreateTemporaryShaderFile(ComputeShaderWithReadWriteTypedBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();

        ShaderBindingValidationException? ex = Assert.Throws<ShaderBindingValidationException>(() => compiler.Compile([shaderPath], force: true));

        Assert.That(ex.Message, Does.Contain("'colors' in the compute shader is a RWBuffer<T>"));
        Assert.That(ex.Message, Does.Contain("RWStructuredBuffer<T>"));
    }

    private const string FragmentShaderWithByteAddressBuffer = """
                                                               struct FragmentInput {
                                                                   float4 position : SV_Position;
                                                               };

                                                               struct VertexInput {
                                                                   float3 position : POSITION;
                                                               };

                                                               Texture2D albedo : register(t0, space2);
                                                               SamplerState albedoSampler : register(s0, space2);
                                                               ByteAddressBuffer palette : register(t1, space2);

                                                               [shader("vertex")]
                                                               FragmentInput vertexMain(VertexInput input) {
                                                                   FragmentInput output;
                                                                   output.position = float4(input.position, 1.0);
                                                                   return output;
                                                               }

                                                               [shader("fragment")]
                                                               float4 fragmentMain(FragmentInput input) : SV_Target {
                                                                   return albedo.Sample(albedoSampler, input.position.xy) * asfloat(palette.Load(0));
                                                               }
                                                               """;

    [Test]
    public void CompileShader_FragmentShaderWithByteAddressBuffer_ClassifiesStorageBufferBehindTexture()
    {
        string shaderPath = Path.Combine(_testDir, "fragment_byte_address.slang");
        File.WriteAllText(shaderPath, FragmentShaderWithByteAddressBuffer);
        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string json = File.ReadAllText(Path.Combine(_testDir, ".generated", "fragment_byte_address.metadata.json"));
        GraphicsShaderProgramMetadataDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);

        Assert.That(metadata, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(metadata.Fragment.BindingLayout.BindingCounts.NumSamplers, Is.EqualTo(1));
            Assert.That(metadata.Fragment.BindingLayout.BindingCounts.NumStorageBuffers, Is.EqualTo(1));
            Assert.That(metadata.Fragment.BindingLayout.BindingCounts.NumStorageTextures, Is.EqualTo(0));
            Assert.That(metadata.Fragment.BindingLayout.StorageBufferElementSizes, Is.EqualTo(default(StorageBufferElementSizes)));
        });
        AssertGeneratedTargets(metadata.Fragment.Shaders, "fragment_byte_address.fragment", "fragmentMain");
    }

    private const string VertexShaderWithStorageAndUniformBuffers = """
                                                                    struct VoxelData {
                                                                        float positionX;
                                                                        float positionY;
                                                                        float positionZ;
                                                                    };

                                                                    StructuredBuffer<VoxelData> voxelData : register(t0, space0);
                                                                    StructuredBuffer<uint> visibleIndices : register(t1, space0);

                                                                    ConstantBuffer<float4x4> viewProjection : register(b0, space1);
                                                                    ConstantBuffer<float3> offset : register(b1, space1);

                                                                    struct Input {
                                                                        float3 Position : TEXCOORD0;
                                                                        uint InstanceID : SV_InstanceID;
                                                                    };

                                                                    struct VertexToFragment {
                                                                        float4 position : SV_Position;
                                                                    };

                                                                    [shader("vertex")]
                                                                    VertexToFragment vertexMain(Input input) {
                                                                        uint idx = visibleIndices[input.InstanceID];
                                                                        VoxelData v = voxelData[idx];
                                                                        float3 worldPos = input.Position + float3(v.positionX, v.positionY, v.positionZ) + offset;
                                                                        VertexToFragment output;
                                                                        output.position = mul(viewProjection, float4(worldPos, 1.0));
                                                                        return output;
                                                                    }

                                                                    [shader("fragment")]
                                                                    float4 fragmentMain(VertexToFragment input) : SV_Target0 {
                                                                        return input.position;
                                                                    }
                                                                    """;

    [Test]
    public void CompileShader_VertexWithStorageAndUniformBuffers_MetalHasNonConflictingBufferIndices()
    {
        string shaderPath = CreateTemporaryShaderFile(VertexShaderWithStorageAndUniformBuffers);

        SdlangCompiler compiler = SdlangCompilerTestFactory.Create();
        compiler.Compile([shaderPath], force: true);

        string metalPath = Path.Combine(
            _testDir, ".generated",
            Path.GetFileNameWithoutExtension(shaderPath) + ".vertex.metal");

        Assert.That(File.Exists(metalPath), Is.True, "Metal file should be created");

        string metalContent = File.ReadAllText(metalPath);

        // Extract all [[buffer(N)]] indices from the function signature
        var bufferIndices = System.Text.RegularExpressions.Regex.Matches(metalContent, @"\[\[buffer\((\d+)\)\]\]")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(m => int.Parse(m.Groups[1].Value))
            .ToList();

        // All buffer indices must be unique (no conflicts)
        Assert.That(bufferIndices, Is.Unique,
            $"Metal buffer indices must be unique but found: [{string.Join(", ", bufferIndices)}]");

        // SDL GPU's MSL binding order is uniform buffers first, then storage buffers.
        Assert.That(bufferIndices, Does.Contain(0), "First uniform buffer should be at index 0");
        Assert.That(bufferIndices, Does.Contain(1), "Second uniform buffer should be at index 1");
        Assert.That(bufferIndices, Does.Contain(2), "First storage buffer should be at index 2");
        Assert.That(bufferIndices, Does.Contain(3), "Second storage buffer should be at index 3");
        Assert.That(metalContent, Does.Match(@"viewProjection_\d+\s+\[\[buffer\(0\)\]\]"));
        Assert.That(metalContent, Does.Match(@"offset_\d+\s+\[\[buffer\(1\)\]\]"));
        Assert.That(metalContent, Does.Match(@"voxelData_\d+\s+\[\[buffer\(2\)\]\]"));
        Assert.That(metalContent, Does.Match(@"visibleIndices_\d+\s+\[\[buffer\(3\)\]\]"));
    }

    private string CreateTemporaryShaderFile(string shaderContent)
    {
        string filename = Path.ChangeExtension(Path.GetRandomFileName(), ".slang");
        string shaderPath = Path.Combine(_testDir, filename);
        File.WriteAllText(shaderPath, shaderContent);
        return shaderPath;
    }

    private static Dictionary<string, string> HashGeneratedFiles(string generatedDirectory) =>
        Directory.GetFiles(generatedDirectory).ToDictionary(path => Path.GetFileName(path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));

    private static GraphicsShaderProgramMetadataDto ReadGraphicsMetadata(string metadataPath)
    {
        string json = File.ReadAllText(metadataPath);
        GraphicsShaderProgramMetadataDto? metadata = JsonSerializer.Deserialize(
            json,
            ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);
        return metadata ?? throw new InvalidOperationException($"Unable to read shader metadata from {metadataPath}");
    }

    private void AssertGraphicsGeneratedTargets(GraphicsShaderProgramMetadataDto metadata, string filename)
    {
        AssertGeneratedTargets(metadata.Vertex.Shaders, $"{filename}.vertex", "vertexMain");
        AssertGeneratedTargets(metadata.Fragment.Shaders, $"{filename}.fragment", "fragmentMain");
    }

    private void AssertGeneratedTargets(IReadOnlyCollection<ShaderInstanceDto> shaders, string filename, string sourceEntryPoint)
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                shaders.Select(shader => shader.Format),
                Is.EqualTo(new[] { ShaderFormatDto.SpirV, ShaderFormatDto.Dxil, ShaderFormatDto.Msl, ShaderFormatDto.Wgsl }));
            Assert.That(shaders.Select(shader => shader.EntryPoint), Is.All.EqualTo(sourceEntryPoint));
            Assert.That(File.Exists(Path.Combine(_testDir, ".generated", $"{filename}.spv")), Is.True);
            Assert.That(File.Exists(Path.Combine(_testDir, ".generated", $"{filename}.dxil")), Is.True);
            Assert.That(File.Exists(Path.Combine(_testDir, ".generated", $"{filename}.metal")), Is.True);
            Assert.That(File.Exists(Path.Combine(_testDir, ".generated", $"{filename}.wgsl")), Is.True);
        });
    }
}
