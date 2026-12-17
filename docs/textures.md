# Textures

`ITextureLoader` loads a texture from an image file or an `Image`, and `GpuMemorySystem.CreateTexture` creates one from an `Image`. Both upload 4-byte R, G, B, A pixels.

```csharp
Texture photo = textureLoader.Load("textures/leaves.png");
Texture normals = textureLoader.Load("textures/leaves-normal.png", TextureFormat.R8G8B8A8Unorm);
```

- Without a format, the texture is `R8G8B8A8UnormSrgb`: the image holds sRGB-encoded color, and sampling returns linear light.
- `R8G8B8A8Unorm` is for data such as normal maps, which sampling returns as stored.
- The upload runs when `GpuMemorySystem.Submit()` submits it. Window rendering does that before each drawn frame (`docs/window-rendering.md`). In the browser, a frame that gets no swapchain texture leaves the uploads for the next drawn frame, and an app without window rendering calls `Submit()` itself.

## Mipmaps

A texture drawn smaller than it is aliases. Example: a 1024 x 1024 leaf photo tiled once per 120 screen pixels puts about 8 x 8 texels under each pixel. A linear sampler reads 4 of those 64, so each frame shows a different subset and the surface speckles as the view moves. Mipmaps fix this: each level halves the one above, and the GPU samples the level whose texels are about a pixel apart.

```csharp
Texture leaves = textureLoader.Load("textures/leaves.png", generateMipmaps: true);

Sampler sampler = gpuDevice.CreateSampler(SamplerConfig.Trilinear with
{
    AddressModeU = SamplerAddressMode.Repeat,
    AddressModeV = SamplerAddressMode.Repeat
});
```

- `generateMipmaps: true` gives the texture the full chain down to 1 x 1: a 1024 x 256 image gets 11 levels, `Texture.LevelCount`. Each side is floored at 1, so the levels of 1024 x 256 end with 4 x 1, 2 x 1 and 1 x 1. A 1 x 1 image has one level.
- The image fills the first level. The GPU generates the others from it when `GpuMemorySystem.Submit()` submits the upload. Vulkan, Direct3D 12 and WebGPU average an `R8G8B8A8UnormSrgb` texture in linear light, so the smaller levels do not darken: two black and two white texels average to 188, linear 0.5, not 128. Metal's documentation does not say how it averages one.
- A texture of more than one level is also a color target, `TextureUsage.Sampler | TextureUsage.ColorTarget`, because the GPU renders or blits each level from the one above. A 1 x 1 one stays `TextureUsage.Sampler`.
- `ITextureLoader.Load` and `GpuMemorySystem.CreateTexture` both take `generateMipmaps`, with or without a format.

The tutorial `tutorials/Pixely.Tutorials.Mipmaps` draws a checkerboard ground plane twice at a grazing angle: without mipmaps on the left, where it shows moiré towards the horizon, and with mipmaps and anisotropic filtering on the right.

### The sampler

A sampler reads levels only up to its `MaxLod`. `SamplerConfig` defaults it to 0, and so do `SamplerConfig.Linear` and `SamplerConfig.PixelArt`, so a texture sampled with them never leaves its first level. `SamplerConfig.Trilinear` is `Linear` with `MaxLod` at 1000, Vulkan's `VK_LOD_CLAMP_NONE`, past the last level of any texture. Like `Linear`, it clamps to the edge, so a tiled texture sets `Repeat`.

- `MipmapMode` chooses how a sample between two levels is read: `Linear` blends the two, which is trilinear filtering with linear `MinFilter` and `MagFilter`, and `Nearest` takes the closer one.
- `MinLod` clamps the level from below: with `MaxLod` at 1 or more, `MinLod = 1` keeps a texture of several levels from reading its first. Vulkan requires `MaxLod` to be at least `MinLod`. `MipLodBias` shifts which levels are read: a positive bias picks smaller levels, which blurs, and a negative one picks larger levels, which sharpens and aliases sooner. Only Vulkan and Direct3D 12 apply the bias; Metal and WebGPU samplers have none, so it is ignored there.
- `EnableAnisotropy` with `MaxAnisotropy` sharpens surfaces seen at a grazing angle, such as a ground plane, by taking up to that many samples along the direction the texture is squeezed. Set `MaxAnisotropy` from 1 to 16: Vulkan requires a value from 1 to the device's limit, which is usually 16. WebGPU allows anisotropy only when `MinFilter`, `MagFilter` and `MipmapMode` are all `Linear`, so use `Linear` for all three on every backend.

### Memory

The chain adds the size of every level. A square texture takes about 4/3 of its first level. A narrow one takes more, because its narrow side stops halving at 1: a 1024 x 1 texture takes 2047 texels, nearly twice its first level. `Texture.SizeInBytes` and `GpuDevice.MemoryStats` count the whole chain.

### What is unsupported

- Texture arrays: `CreateTextureArray` has no `generateMipmaps`, because the WebGPU backend generates mipmaps only for 2D textures.
- Sprites: the loaders in `docs/sprites.md` create textures without mipmaps. A sprite is usually a region of an atlas, and a mipmap of an atlas blends neighbouring sprites. A smooth UI averages the footprint instead (`docs/ui.md`).
- glTF textures: `docs/models.md`.
- Mipmaps of a texture a game renders to, or of a texture created with `GpuDevice.CreateTexture`.
