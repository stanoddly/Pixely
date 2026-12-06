namespace Pixely.SdlangCompiler.Tests;

public class WebGpuLocationRewriteTests
{
    [Test]
    public void RemovesLocationFromStructOnlyAHelperReturns()
    {
        string wgsl = """
            struct Targets_0
            {
                @location(0) Color_0 : vec4<f32>,
                @location(0) Depth_0 : f32,
            };

            fn targetsOf_0( color_0 : vec4<f32>,  depth_0 : f32) -> Targets_0
            {
                var targets_0 : Targets_0;
                return targets_0;
            }

            struct TargetsWithDepth_0
            {
                @location(0) Color_1 : vec4<f32>,
                @location(1) Depth_1 : f32,
                @builtin(frag_depth) FragmentDepth_0 : f32,
            };

            @fragment
            fn fragmentMain(@builtin(position) position_0 : vec4<f32>) -> TargetsWithDepth_0
            {
            """.ReplaceLineEndings("\n");

        string rewritten = SdlangCompiler.RemoveWebGpuLocationOutsideStageInterface(wgsl);

        Assert.Multiple(() =>
        {
            Assert.That(rewritten, Does.Contain("\n    Color_0 : vec4<f32>,\n    Depth_0 : f32,"));
            Assert.That(rewritten, Does.Contain("@location(0) Color_1 : vec4<f32>,\n    @location(1) Depth_1 : f32,"));
            Assert.That(rewritten, Does.Contain("@builtin(frag_depth) FragmentDepth_0 : f32,"));
        });
    }

    [Test]
    public void KeepsLocationOfStructsAnEntryPointTakes()
    {
        string wgsl = """
            struct vertexInput_0
            {
                @location(0) position_0 : vec3<f32>,
            };

            struct pixelInput_0
            {
                @interpolate(flat) @location(1) color_0 : vec4<f32>,
            };

            @vertex
            fn vertexMain( _S1 : vertexInput_0, @builtin(vertex_index) id_0 : u32, other_0 : pixelInput_0) -> @location(0) vec4<f32>
            {
            """;

        Assert.That(SdlangCompiler.RemoveWebGpuLocationOutsideStageInterface(wgsl), Is.EqualTo(wgsl));
    }

    // slangc emits the same duplicate locations when a compute shader calls the helper.
    [Test]
    public void RemovesLocationFromStructInComputeShader()
    {
        string wgsl = """
            struct Targets_0
            {
                @location(0) color_0 : vec4<f32>,
                @location(0) depth_0 : f32,
            };

            @compute
            @workgroup_size(8, 8, 1)
            fn computeMain(@builtin(global_invocation_id) id_0 : vec3<u32>)
            {
            """;

        string rewritten = SdlangCompiler.RemoveWebGpuLocationOutsideStageInterface(wgsl);

        Assert.That(rewritten, Does.Not.Contain("@location"));
    }

    [Test]
    public void RemovingLocationBeforeInterpolationRemovesBoth()
    {
        string wgsl = """
            struct Helper_0
            {
                @interpolate(flat) @location(0) color_0 : vec4<f32>,
            };

            @fragment
            fn fragmentMain(@builtin(position) position_0 : vec4<f32>) -> @location(0) vec4<f32>
            {
            """.ReplaceLineEndings("\n");

        string rewritten = SdlangCompiler.RemoveWebGpuInterpolationWithoutLocation(SdlangCompiler.RemoveWebGpuLocationOutsideStageInterface(wgsl));

        Assert.That(rewritten, Does.Contain("{\n     color_0 : vec4<f32>,\n}"));
    }
}
