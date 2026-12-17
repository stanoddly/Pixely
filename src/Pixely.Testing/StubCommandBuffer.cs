using Pixely.Gpu;
using Pixely.ShaderCommon;
using XdlSharp;
using static XdlSharp.Xdl;

namespace Pixely.Testing;

/// <summary>
/// A command buffer of a <see cref="StubGpuDevice"/>: it keeps the passes, blits and mipmap generations recorded into it, in
/// order. Uploads into it reach the device's contents when it is submitted, and are dropped when it is cancelled.
/// </summary>
public sealed class StubCommandBuffer : CommandBuffer
{
    private readonly StubGpuDevice _gpuDevice;
    private readonly List<StubRenderPass> _renderPasses = new();
    private readonly List<StubComputePass> _computePasses = new();
    private readonly List<StubBlit> _blits = new();
    private readonly List<StubUpload> _uploads = new();
    private readonly List<Texture> _mipmapGenerations = new();
    private bool _isCopyPassOpen;

    internal StubCommandBuffer(StubGpuDevice gpuDevice)
    {
        _gpuDevice = gpuDevice;
    }

    public IReadOnlyList<StubRenderPass> RenderPasses => _renderPasses;

    public IReadOnlyList<StubComputePass> ComputePasses => _computePasses;

    public IReadOnlyList<StubBlit> Blits => _blits;

    /// <summary>
    /// The textures whose mipmaps were generated, in order: <see cref="GpuMemorySystem.Submit"/> records one for each texture
    /// it created with mipmaps since the last submit. The stub fills no level: <see cref="StubGpuDevice.ReadTexture"/> reads
    /// the first.
    /// </summary>
    public IReadOnlyList<Texture> MipmapGenerations => _mipmapGenerations;

    public bool IsSubmitted { get; private set; }

    public bool IsCancelled { get; private set; }

    // The uniforms pushed so far, per stage and slot; a draw or dispatch keeps the ones current when it is recorded.
    internal StubUniforms VertexUniforms { get; private set; } = StubUniforms.Empty;

    internal StubUniforms FragmentUniforms { get; private set; } = StubUniforms.Empty;

    internal StubUniforms ComputeUniforms { get; private set; } = StubUniforms.Empty;

    internal IReadOnlyList<StubUpload> Uploads => _uploads;

    internal void AddUpload(StubUpload upload) => _uploads.Add(upload);

    internal override void SubmitCore()
    {
        IsSubmitted = true;
        _gpuDevice.OnSubmitted(this);
    }

    internal override GpuFence SubmitAndAcquireFenceCore()
    {
        SubmitCore();
        return new GpuFence(_gpuDevice, _gpuDevice.NextHandle<SDL_GPUFence>());
    }

    // The stub fills no level but the first, so a download of another would read zeros that a GPU would not.
    internal override void SubmitAndDownloadTextureCore(Texture texture, uint level, ShortSize levelSize, byte[] pixels)
    {
        if (level != 0)
        {
            CancelCore();
            throw new NotSupportedException("The stub device does not generate mipmaps, so it can download only the first level.");
        }

        SubmitCore();
        _gpuDevice.ReadTexture(texture).CopyTo(pixels.AsSpan());
    }

    internal override void PushVertexUniformDataCore(uint slot, ReadOnlySpan<byte> data) => VertexUniforms = VertexUniforms.With(slot, data);

    internal override void PushFragmentUniformDataCore(uint slot, ReadOnlySpan<byte> data) => FragmentUniforms = FragmentUniforms.With(slot, data);

    internal override void PushComputeUniformDataCore(uint slot, ReadOnlySpan<byte> data) => ComputeUniforms = ComputeUniforms.With(slot, data);

    // A pass begun while another is still recording is not refused. SDL refuses it only in debug mode (CHECK_ANY_PASS_IN_PROGRESS
    // in SDL_BeginGPURenderPass and SDL_BeginGPUComputePass), which is SDL's validation, and the stub has none of it.
    internal override RenderPass CreateRenderPassCore(in RenderPassTargets targets, DepthBufferFormat depthBufferFormat, SampleCount sampleCount, ShortSize targetSize)
    {
        StubRenderPass renderPass = new(this, targets, depthBufferFormat, sampleCount, targetSize);
        _renderPasses.Add(renderPass);
        return renderPass;
    }

    internal override ComputePass CreateComputePassCore(
        ReadOnlySpan<StorageTextureReadWriteBinding> readWriteStorageTextures,
        ReadOnlySpan<StorageBufferReadWriteBinding> readWriteStorageBuffers,
        StorageBufferElementSizes readWriteStorageBufferElementSizes)
    {
        StubComputePass computePass = new(this, readWriteStorageTextures, readWriteStorageBuffers, readWriteStorageBufferElementSizes);
        _computePasses.Add(computePass);
        return computePass;
    }

    internal override CopyPass BeginCopyPassCore(UploadTransferBuffer transferBuffer)
    {
        _isCopyPassOpen = true;
        return new StubCopyPass(_gpuDevice, this);
    }

    internal void OnCopyPassEnded() => _isCopyPassOpen = false;

    // Unlike a pass begun inside another, this is refused: only GpuMemorySystem generates mipmaps, so it checks Pixely's own
    // order, which SDL would otherwise catch only in debug mode (CHECK_ANY_PASS_IN_PROGRESS in SDL_GenerateMipmapsForGPUTexture).
    internal override void GenerateMipmapsCore(Texture texture)
    {
        if (_isCopyPassOpen)
        {
            throw new InvalidOperationException("Mipmaps cannot be generated while a copy pass is open.");
        }

        _mipmapGenerations.Add(texture);
    }

    internal override void BlitTexturesCore(Texture source, Texture destination) => _blits.Add(new StubBlit(source, destination));

    internal override void CancelCore()
    {
        IsCancelled = true;
        _uploads.Clear();
    }
}

/// <summary>A blit from one texture to another, whole source onto whole destination.</summary>
public readonly record struct StubBlit(Texture Source, Texture Destination);

// An upload recorded into a stub copy pass: the whole contents of a buffer from its start, or one layer of a texture.
internal readonly record struct StubUpload(bool IsTexture, nint Handle, uint Layer, byte[] Data);
