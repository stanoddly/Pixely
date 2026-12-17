using System.Numerics;
using System.Runtime.InteropServices;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.RenderOrchestration;

namespace Pixely.Tutorials.Mipmaps;

// Draws the same ground plane twice, seen at a grazing angle: the left half of the window samples a texture without mipmaps,
// which speckles and shows moiré towards the horizon, and the right half the same image with mipmaps and anisotropic filtering.
public sealed class MipmapsRenderer : IRenderer<BasicRenderContext>
{
    // The ground runs 200 units ahead of the camera and is tiled once per unit, so its far end packs many texels into each pixel.
    private static readonly PositionTextureVertex[] _ground =
    [
        new(new Vector3(-100, 0, 0), new Vector2(-100, 0)),
        new(new Vector3(100, 0, 0), new Vector2(100, 0)),
        new(new Vector3(-100, 0, -200), new Vector2(-100, 200)),
        new(new Vector3(100, 0, -200), new Vector2(100, 200))
    ];

    private static readonly ColorTargetSettings _clearSettings = new() { ClearColorValue = new SrgbColor(150, 190, 230, 255) };
    private static readonly Vector3 _cameraPosition = new(0, 1, 0);
    private static readonly Vector3 _cameraTarget = new(0, 0.2f, -4);

    private readonly GraphicsPipeline _pipeline;
    private readonly GpuVertexBuffer<PositionTextureVertex> _groundVertices;
    private readonly Texture _texture;
    private readonly Sampler _sampler;
    private readonly Texture _mipmappedTexture;
    private readonly Sampler _mipmapSampler;

    private MipmapsRenderer(GraphicsPipeline pipeline, GpuVertexBuffer<PositionTextureVertex> groundVertices, Texture texture, Sampler sampler, Texture mipmappedTexture, Sampler mipmapSampler)
    {
        _pipeline = pipeline;
        _groundVertices = groundVertices;
        _texture = texture;
        _sampler = sampler;
        _mipmappedTexture = mipmappedTexture;
        _mipmapSampler = mipmapSampler;
    }

    public void Render(BasicRenderContext renderContext)
    {
        SwapchainTexture swapchainTexture = renderContext.SwapchainTexture;
        (ushort width, ushort height) = swapchainTexture.Size;
        Matrix4x4 viewProjection = Matrix4x4.CreateLookAt(_cameraPosition, _cameraTarget, Vector3.UnitY)
                                   * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, (float)width / height, 0.1f, 500f);

        CommandBuffer commandBuffer = renderContext.CommandBuffer;
        commandBuffer.PushVertexUniformData(0, new VertexConstants(viewProjection));

        using RenderPass renderPass = new RenderPassBuilder(commandBuffer)
            .AddColorTarget(swapchainTexture, _clearSettings)
            .Build();

        renderPass.BindGraphicsPipeline(_pipeline);
        renderPass.BindVertexBuffer(_groundVertices);

        int half = width / 2;
        renderPass.SetScissor(new Rectangle(0, 0, half, height));
        renderPass.BindFragmentSampler(_texture, _sampler);
        renderPass.DrawPrimitive();

        renderPass.SetScissor(new Rectangle(half, 0, width - half, height));
        renderPass.BindFragmentSampler(_mipmappedTexture, _mipmapSampler);
        renderPass.DrawPrimitive();
    }

    public static MipmapsRenderer Create(GraphicsPipelineBuilder graphicsPipelineBuilder, GpuMemorySystem gpuMemorySystem, GpuDevice gpuDevice)
    {
        using RawImage image = CreateCheckerboard(512, 64);
        Texture texture = gpuMemorySystem.CreateTexture(image);
        Texture mipmappedTexture = gpuMemorySystem.CreateTexture(image, generateMipmaps: true);

        Sampler sampler = gpuDevice.CreateSampler(SamplerConfig.Linear with { AddressModeU = SamplerAddressMode.Repeat, AddressModeV = SamplerAddressMode.Repeat });
        // SamplerConfig.Linear leaves MaxLod at 0, which would keep sampling the first level only; Trilinear reads every level.
        Sampler mipmapSampler = gpuDevice.CreateSampler(SamplerConfig.Trilinear with
        {
            AddressModeU = SamplerAddressMode.Repeat,
            AddressModeV = SamplerAddressMode.Repeat,
            EnableAnisotropy = true,
            MaxAnisotropy = 16f
        });

        GraphicsPipeline pipeline = graphicsPipelineBuilder
            .SetPrimitiveType(PrimitiveType.TriangleStrip)
            .AddVertexBufferConfig<PositionTextureVertex>()
            .SetShaderProgram("shaders/ground")
            .SetCullMode(CullMode.None)
            .AddColorFormatFromDisplay()
            .Build();

        return new MipmapsRenderer(pipeline, gpuMemorySystem.CreateVertexBuffer<PositionTextureVertex>(_ground), texture, sampler, mipmappedTexture, mipmapSampler);
    }

    // Squares of two colors, which alias once a pixel covers more than one square.
    private static RawImage CreateCheckerboard(ushort size, int squareSize)
    {
        byte[] light = [230, 200, 60, 255];
        byte[] dark = [40, 60, 120, 255];
        byte[] pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                byte[] color = ((x / squareSize) + (y / squareSize)) % 2 == 0 ? light : dark;
                color.CopyTo(pixels, (y * size + x) * 4);
            }
        }

        // R, G, B, A bytes, which SDL names ABGR8888 on a little-endian machine.
        return new RawImage(pixels, new ShortSize(size, size), PixelFormat.Abgr8888);
    }

    // Matches VertexConstants in ground.slang.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct VertexConstants(Matrix4x4 ViewProjection);
}
