# Decisions

Design decisions with the constraints that decided them and their known costs, newest first.

## 2026-12-29: The model loader generates missing tangents with its own port of MikkTSpace

A primitive whose material has a normal texture gets a `TangentVertex` buffer, from the file's `TANGENT` or generated (`docs/models.md`).

- A normal map looks right only with the tangents it was baked for. glTF recommends MikkTSpace for files without `TANGENT`, and common tools bake for it, so another algorithm would show seams.
- The port is managed code, as the rest of the reader is, so the desktop, NativeAOT and the browser share it. The C original would need a native archive for every platform. It also recurses through the triangles around a vertex, and a model file is untrusted data: enough of them overflow the stack, which ends the process.
- The tangents are in a vertex buffer of their own, like `SkinVertex`, and only for primitives that need them. Pipelines and shaders without normal maps stay as they are.
- A generated tangent belongs to a corner of a triangle, so the primitive is rebuilt with only the vertices its triangles use. Appending the split vertices to a copy of the shared ones would copy all of them for every primitive that shares them.
- What is left of the original's quadratic work has a fixed limit per file instead of one relative to the file's size, because its cost depends on the triangles around one vertex, not on their total.

Cost: a file with a normal texture that Pixely cannot read, such as an external one, used to load without it and now fails. Generation takes about half a second for a million triangles in a Release build on a desktop. The vertices and indices of such a primitive differ from the file's. The port finds neighbors that the original misses at its last vertex, because the original leaves the last edges unsorted, so a few tangents there can differ from a bake.

## 2026-12-28: BC7 textures load from KTX 2.0 files, which Pixely reads itself

`ITextureLoader.Load` and `LoadArray` read a KTX 2.0 file and upload its BC7 blocks as they are (`docs/textures.md`).

- `Ktx2File` reads the header, the metadata and the one level itself. Khronos's libktx would add a native library for every platform and the browser, and its work is in what Pixely refuses: supercompression and transcoding from Basis Universal.
- `Load` takes a `.ktx2` path like that of an image, so a caller does not choose a method by file format. The extension decides, not the content, because the files are the game's own, and looking at the content would open every file twice. An array has a method of its own because it has another return type. A format or `generateMipmaps` that a KTX 2.0 file cannot honor throws instead of being ignored: the file fixes the format, and a GPU cannot render into BC7 to generate levels.
- A side that is not a multiple of 4 is refused on every backend. Direct3D 12 requires it without `UnalignedBlockTexturesSupported`, and XDL's WebGPU backend rounds the texture up, so texture coordinates would point elsewhere than on the desktop.
- A file with more than one level is refused. SDL's Direct3D 12 backend passes the size of a level smaller than a block as it is, where Microsoft's `D3DX12GetCopyableFootprints` rounds it up to the block, and this is untested.

Cost: a KTX 2.0 file with another extension fails as a broken image. A game that implements `ITextureLoader` must add a method. A game must bake its files itself and ship a second format for devices without BC7. A BC7 texture drawn much smaller than it is aliases.

## 2026-12-26: An app names a target frame rate, and a timer in the frame loop keeps it

`AppControl.TargetFrameRate` makes `PixelyApp.RunFrame` sleep before a frame until it is due (`docs/window-rendering.md`). `FramePacer` rounds the target to a whole number of refreshes of the slowest display. In the browser, `AnimationFrameFilter` skips animation frames.

- The goal is about 30 frames a second to save power, so the app names a rate, as with Unity's `Application.targetFrameRate`, not a swap interval. With an interval, the app would have to read the refresh rate and work out a value for each display.
- The timer is in Pixely, not next to the present call in XDL. Only code there could follow the display exactly, by waiting until a frame is on screen, but each backend needs its own way, and an approximate rate does not need it (stanoddly/XDL#59).
- Presenting a copy of the last frame on the skipped refreshes would also follow the display, but it wakes the CPU, the GPU and the compositor on every refresh, which costs power.
- The sleep comes before the events, because a sleep after them makes input older.

Cost: a refresh rate that is reported slightly wrong makes the timer drift against the display, so now and then a frame shows for one refresh too many or too few. A target that rounds to every refresh leaves the pace to vsync, so an app with a claimed window that never draws into it still spins the loop then. Input waits for the sleep to end.

## 2026-12-17: A texture gets mipmaps when its creator asks, generated on the GPU at the next submit

`ITextureLoader.Load` and `GpuMemorySystem.CreateTexture` take `generateMipmaps`, which gives the texture the full chain down to 1 x 1 and has SDL's `SDL_GenerateMipmapsForGPUTexture` fill it from the image (`docs/textures.md`).

- Mipmaps are opt-in, not the default. A sprite is usually a region of an atlas, and a mipmap of an atlas blends neighbouring sprites (see 2026-11-10), and pixel art sampled with `Nearest` never needs one. A default would also cost every texture more memory: a third more for a square texture, and nearly twice for a narrow one such as 1024 x 1.
- The GPU generates the levels, as SDL offers on every backend, instead of the CPU downscaling the image: it needs no resampling code in Pixely, and Vulkan's blits and the sRGB views of Direct3D 12 and WebGPU average an sRGB texture in linear light.
- SDL refuses to generate mipmaps inside a pass, and `GpuMemorySystem` keeps its copy pass open from the update phase until `Submit()`. So `Submit()` ends the copy pass, generates the mipmaps of the textures created since the last submit, and submits. Ending the copy pass at each creation and beginning another would break `SdlCopyPass`'s rule that the shared transfer buffer cycles only on the first write of a submission, at offset 0.
- SDL computed each level's size as `size >> level` without flooring it at 1, so the last levels of a non-square texture stayed undefined on Vulkan and WebGPU and read NaN coordinates on Direct3D 12. XDL fixed it (stanoddly/XDL#54) rather than Pixely stopping the chain at the narrow side, which would drop the smallest levels.

Cost: the texture is also a color target, which SDL requires to generate mipmaps. `SamplerConfig.MaxLod` defaults to 0, and the `Linear` and `PixelArt` presets keep it there, so a game must raise it, for example with `SamplerConfig.Trilinear`, or the levels are never read. Raising it in `Linear` would change what existing games sample. Texture arrays get no mipmaps, because the WebGPU backend generates them only for 2D textures. Metal's `generateMipmapsForTexture` does not document whether it averages an sRGB texture in linear light, and it is untested. The stub device records which textures got mipmaps but fills no level beyond the first.

## 2026-12-14: A label can trim its box to the cap band or centre its ink

`Label.VerticalExtent` chooses what a label lays out (`docs/ui.md`). `CapToBaseline` trims the measured height to the band from the first line's cap height to the last line's baseline, and `Ink` keeps the line box and shifts the drawn text so that the ink's middle lands on the middle of the label's content box (`docs/fonts.md`). `Label.HorizontalExtent` does the same across with `Ink`.

- Centring each text by its own ink would misalign labels side by side: "Apply" has descenders and "Save" none, so their baselines would differ. The cap band depends only on the font and the line positions, as CSS `text-box-trim` with `text-box-edge: cap alphabetic` and Figma's vertical trim do, so it keeps their baselines in line. A label alone in its row, such as a menu item, has no baseline to share, so its ink can be centred.
- The cap band is known without rasterising, so it trims the box during layout, as CSS does. The ink is known only once the text is rasterised, and `IFont` forbids rasterising during layout, so `Ink` shifts the text at paint time.
- CSS Inline Layout 3 defines the cap height from OpenType `sCapHeight`, a value of the whole font, so a feature such as `c2sc` does not change it.
- A font without `sCapHeight` has no band, and the label lays out its line box. Synthesizing a cap height by measuring a capital, as CSS allows, gives a wrong band: a bitmap font's "H" reaches to the top of its glyph cell, and a font for a script without capitals, such as Noto Naskh Arabic, has no "H".
- SDL_ttf moves a line down when a glyph rises above the ascent and reports neither that move nor the cap height, so `XDL_GetStringCapBandWrapped` computes the band with the code SDL_ttf renders with.
- `Ink` centres on the content box on both axes, whatever its size, not on the line box. A parent smaller than the line box clamps the label, and the line box would then hang past the bounds: in Playwrite CZ at 18 px, a 32 px menu item and a 36 px line box would put the ink 2 px low. A label given a size fills the box it is centred in, such as a count filling its 20 px disc, and so avoids the half pixel the parent's integer centring leaves. Centring on the line box in taller bounds, as `Ink` first did, kept such a count at the disc's top.
- Across, `HorizontalTextExtent` is its own enum, because `CapToBaseline` has no horizontal meaning. Its default is `LineBox` rather than `Advance`, because SDL_ttf's measured width runs to the last glyph's ink where that reaches past its advance.
- The ink is scanned from the rasterised surface, not taken from per-character glyph metrics, because shaping and synthesized styles change which pixels are drawn.

Cost: glyphs reach outside the label's bounds, so a clipping parent can cut them, and culling tests a rectangle grown by the line box's size on each side. Text is drawn on whole pixels, so an ink whose width differs in parity from its box's lands half a pixel off, and a label narrower than its parent can be half a pixel further off from the parent's centring. The cap height can differ by 1 px from the hinted "H" the renderer draws. The band centres capitals, so in a font with short lowercase letters and long descenders, such as Playwrite CZ, a word such as "Vylepšení" still looks low: for "Vylepšení" at 18 px the band's middle is row 17 and the ink's 21.5. Old fonts without `sCapHeight` and bitmap fonts get no band. `sCapHeight` measures Latin capitals, so the band suits only Latin, Cyrillic and Greek text, even in a font for another script that sets it. Every rasterised text is scanned for its ink once.

## 2026-12-05: Headless support is left out of a publish, not out of a Release build

The generated `Main` calls `AddHeadlessSupport()` unless the build defines `PIXELY_PUBLISH`, which the Pixely SDK adds when `PixelyPublish` is `true` (`docs/sdk.md`). `PixelyPublish` defaults to `_IsPublishing`. So an agent can run a Release build headless, for example to measure performance, and `PIXELY_HEADLESS` cannot turn a published game headless. A Debug publish loses headless support too.

- A Release build and a publish compile the same unless a property tells them apart. `dotnet publish` sets `_IsPublishing` as a global property, which reaches the projects it references.
- A symbol in `DefineConstants` lets a game tell a publish apart in its own code, as with `DEBUG`. The .NET SDK recompiles when the symbols change, so a publish after a build of the same configuration does not reuse the build's assembly.
- A `DefineConstants` given on the command line is a global property, which an evaluation-time assignment cannot extend. So the symbol is appended in a target, as the .NET SDK appends `NET11_0` and its other implicit symbols.

Cost: Visual Studio's Publish and a build of the `Publish` target do not set `_IsPublishing`, so they must set `PixelyPublish`, and only on the command line does it reach referenced libraries: a publish profile's value is a local property, and passing it on through `AdditionalProperties` would give a library a second set of global properties, which a solution build builds twice into the same `obj` folder. `dotnet publish --no-build` ships whatever the preceding build compiled, so that build needs `-p:PixelyPublish=true`. `Pixely.Headless.dll` stays in an untrimmed publish.

## 2026-11-19: An installable browser app gets a generated manifest and no service worker

`PixelyBrowserInstallable` generates a web app manifest (`docs/hosting.md`). A publish has no service worker, so an installed game still needs the network to start.

- Chrome installs an app from its menu without a worker.
- WriteLinesToFile turns backslashes into slashes on Unix, and a quote in a path ends a property function's argument, so an inline task resolves the icons and writes the manifest and the page.

Cost: the inline task compiles with Roslyn on its first use in a build.

## 2026-11-14: A test app never starts SDL, so tests run in parallel

`TestApp.CreateBuilder()` builds an app without SDL (`docs/testing.md`). Its windows are `StubWindow`s without a platform, its display, cursors, clipboard and platform settings are stubs, its text uses `StubFontSystem`, and its sound `StubAudioSystem`. `Window` became platform-neutral, and `NativeWindow` holds the SDL window under `SwapchainWindow` and `OffscreenWindow`. `AudioSystem` became an abstract base with internal `*Core` methods, as `GpuDevice` is, with `SdlAudioSystem` on SDL_mixer. `PixelyAppBuilder.Build()`, `AddGpuServices` and `RegisterAudio` register a default only when nothing has registered the service, and a frame reads the platform through an internal `IEventSource`.

- SDL's state belongs to the whole process: one event queue, which an app drains of other apps' events, `SDL_Quit` for every subsystem, global hints and the main-thread rule of its video. So no way of sharing SDL lets apps run on several threads at once.
- A stub records what the game asks for, and the test decides the outcome, as `StubGpuDevice` renders nothing. So the audio stub reads no file and a sound plays until the game stops it, its clip is cleared or disposed, or the test calls `Finish`, rather than running SDL_mixer on a mixer without a device.
- Headless mode keeps real SDL and a real GPU, so a test that needs to see a window, real fonts or real sound runs headless and stays serial.
- SDL_ttf closes fonts without its lock and SDL_mixer counts its initialization in a plain `int`, so neither could run in parallel tests without a lock of Pixely's.

Cost: a stub window approximates SDL's dummy driver, so behavior SDL adds later does not reach it without a matching change, and it differs where the dummy driver lacks a feature: always-on-top, dragging, the hit test and system cursors work, and the file dialogs fail. A test app's text measures with fixed metrics, its text sprites skip `GpuMemorySystem`, and neither a font nor an audio path is read, so a test does not catch a missing one. `Window` has about 25 abstract members that every window implements, and every SDL_mixer call goes through a virtual call. A test app has an audio system even when the game registers none, so a game that needs audio without registering it passes its tests. A game's test project needs `[assembly: Parallelizable(ParallelScope.Fixtures)]` to gain anything, and a fixture that starts real SDL, uses Pixely's font system or sets an environment variable an app reads must be `[NonParallelizable]`.

## 2026-11-10: A window that is not renderable gets no frame

`RenderCoordinator` skips a window whose `Window.IsRenderable` is false on the desktop as it already did in the browser: it acquires no command buffer or swapchain texture, calls neither the provider nor the renderers, and submits only the pending uploads of `GpuMemorySystem` (`docs/window-rendering.md`). This supersedes the desktop acquire of a window that is not renderable in the 2026-09-30 entry, with its first three reasons, the #597 sentence of its fourth, and its costs for hidden windows and for apps without window rendering, and the Vulkan note of the 2026-09-29 entry. The rest of both entries stands. So does the 16 ms wait of `PixelyApp.RunFrame` when no window draws, which paces the loop.

- Since XDL v3.4.20-7, SDL's Vulkan backend frees finished work on every submit, as Metal, D3D12 and the WebGPU fork already did. Each submit of the uploads frees the copies of earlier submissions that have finished, so a buffer updated every frame while its window is hidden is not cycled into a new copy each time. Measured on RADV with a hidden window and a 768 KiB vertex buffer updated every frame for 600 frames: with XDL v3.4.20-12, GTT grew by 1.3 MiB in the first 100 frames and then stayed flat, and VRAM did not grow. With XDL v3.4.20-4, GTT grew by about 1.1 MiB and VRAM by about 0.75 MiB per frame, one copy of the buffer.
- On Metal and D3D12, a hidden or minimized window no longer presents an undrawn texture every frame. A minimized window no longer reaches the Vulkan acquire that waits for the device to go idle on a driver reporting a zero extent (#597).
- An app without window rendering no longer has to wait on a `GpuFence` regularly. It still submits `GpuMemorySystem` itself.
- The headless window stays unclaimed (2026-09-26), but its first reason there no longer holds. It stays unclaimed because it never presents, and because with no window claimed Vulkan can defragment memory and free empty allocations on any submit.
- When no texture comes back for a renderable window, the desktop still submits the command buffer, because with a claimed window Vulkan defragments memory and frees empty allocations only on a submit that requested a swapchain texture.

Cost: on Vulkan, while no window is renderable, nothing requests a swapchain texture, so memory is not defragmented and empty allocations are not freed until a window draws again. An app with a claimed window and no window rendering never gets either. A hidden window with no pending uploads submits nothing, and Vulkan destroys released resources only on a submit or a wait on the GPU, so a resource released while no window draws can stay until something submits. Pixely now needs XDL v3.4.20-7 or later on Vulkan. Metal and D3D12 were not measured for this change.

## 2026-11-10: Variations, OpenType features and letter spacing are settings of a font, from XDL's additions to SDL_ttf

`IFontSystem.Load` takes a `float` size, `variations`, `features` and `letterSpacing`, and caches a font by all of them (`docs/fonts.md`). XDL patches SDL_ttf with `XDL_SetFontVariations`, `XDL_SetFontFeatures` and `XDL_SetFontCharSpacing`, which Pixely calls once when it opens the font.

- SDL_ttf 3.2 keeps all such state on the `TTF_Font`, so a setting per label is a font per combination, which the label takes like any other font. A label property would need the same fonts behind it.
- Stock SDL_ttf 3.2 passes HarfBuzz only `kern` and has no variation axes or spacing. Laying out digits in cells or glyphs one by one in Pixely would lose kerning and shaping; the patch keeps HarfBuzz shaping the whole run with the font's own tabular figures and its own interpolated weights.
- A scaled font from `Font.GetScaled` is a `TTF_CopyFont`, which takes XDL's settings since XDL v3.4.20-12, so Pixely only sets the copy's letter spacing to the loaded font's times the scale.
- The variations and features reach XDL in HarfBuzz's comma-separated syntax. `FontKey` keeps them in that form, so equal lists compare equal and Pixely's font system and `StubFontSystem` validate them the same way.

Cost: each combination opens the font file again and keeps its own copy of the font data, so five weights of one variable font hold five copies. `Font.Size` is a `float` instead of a `ushort`. The settings need XDL v3.4.20-11 or later, and scaled fonts keep them from v3.4.20-12, the first whose `TTF_CopyFont` copies them.

## 2026-11-10: A UI scales pixelated or smooth, and smooth sampling averages the footprint instead of using mipmaps

`UiRoot` takes a `UiScaleMode` at construction (`docs/ui.md`, Scale modes). `Pixelated`, the default, keeps painting the tree at its logical size and presenting it with nearest sampling. `Smooth` lays the tree out at its logical size and paints it at the target's: `PaintContext` takes logical pixels from every caller and rounds them to target pixels, text is measured and drawn in `IFont.GetScaled`, and sprites are sampled linearly unless `Image.Filter` or the `filter` of `SpriteDrawable` and `NinePatchDrawable` says otherwise.

- Layout, hit testing and every callback stay in logical pixels in both modes. Under `Smooth` a text's logical size is its size in the scaled font divided by the scale and rounded up, so its bounds hold what is drawn; it can differ from the pixelated size by a pixel. The conversion sits in `PaintContext`, the one place every quad passes through, so a custom `Drawable` gets it without a change.
- Edges are rounded rather than positions and sizes, so rectangles that meet in logical pixels meet in target pixels. A border's thicknesses and a nine-patch's insets are rounded on their own, so a 1 px edge has one thickness wherever it sits; the inside a border leaves is then not where rounding the logical inside would land, so the border snaps its fill's edges to its own for the fill's paint.
- A scaled font is a `TTF_CopyFont` of the loaded one at a fractional size, so 16 px at 1.33 is 21.28 px rather than 21, and it shares the loaded font's data. It belongs to the loaded font and is released with it. `IFont.GetScaled` is a default interface member that returns null, so a font implemented outside Pixely still compiles and its text is stretched. `IFontSystem.GetScaled` is internal, because only Pixely creates a `Font`.
- Linear sampling averages up to 8 x 8 bilinear taps across the texels one pixel covers, in the quad shader, instead of sampling a mipmap chain. A sprite is usually a region of an atlas, and a mipmap of an atlas blends neighbouring sprites; the taps stay inside the sprite's region. It also needs no change to how textures are loaded or uploaded, and it works on text sprites and any texture a game hands a drawable.

Cost: a texture shown more than 8 times smaller than it is starts to alias again, and a linearly sampled pixel costs up to 64 bilinear samples where a trilinear mipmap lookup costs 2. Each size a smooth root paints text at keeps one more FreeType face per scalable font until the font is released. Sizes are cached by the 64th of a point FreeType rounds them to, which bounds the set, but a zoom through many sizes still keeps one face for each. The retained texture of a smooth root is the target's size rather than the viewport's. A pixelated root's scale must still be at least 1.

## 2026-11-10: Windows have high pixel density by default

`WindowConfig.HighPixelDensity` is on unless an app turns it off, so on a scaled display a window on macOS, Wayland and in the browser renders at the screen's pixels instead of its window size (`docs/window-rendering.md`).

- Without it the compositor stretches the window to the screen with a filter the app does not pick, so text and sprites come out soft whatever the app draws. A fractional scale such as 150 % can never be pixel perfect that way.
- Godot 4 (`display/window/dpi/allow_hidpi`) and Unity ("Mac Retina Support") are on by default too, so a game ported to Pixely gets the render size it expects.
- Windows and X11 always size windows in pixels, so the default changes nothing there.

Cost: on a scaled display an app that draws in render pixels gets twice as many on macOS, Wayland and in the browser, so content drawn at a fixed pixel size, such as `Pixely.Ui` at scale 1, looks half as big there as before. The app scales by `Window.DisplayScale` or turns the option off.

## 2026-11-09: Pixely binds XDL through XdlSharp, and the SDK picks XDL's native package by RID

Pixely calls [XDL](https://github.com/stanoddly/XDL), a patched SDL 3.4, through the [XdlSharp](https://github.com/stanoddly/XDLSharp) bindings instead of ppy.SDL3-CS. The bindings are one package; XDL's runtime is one `XdlSharp.Native.<rid>` package per platform, and the SDK references the one for `RuntimeIdentifier`, or for the build host's portable RID when none is set (`docs/sdk.md`).

- XDL carries the fixes Pixely needs and SDL does not take: transparent GPU windows, window shapes and mouse events that pass through, a Vulkan defragmentation fix, and the WebGPU backend in its own browser archive. The browser no longer needs an SDL archive built by hand, a WebGPU archive linked ahead of it, or the `PixelyBrowserWebGpu` opt-in, and PIXELY0005 and PIXELY0013 are gone. XDL ships emdawnwebgpu, the WebGPU binding its backend calls, prebuilt since its release v3.4.20-9, so a browser build needs no writable Emscripten cache either, and PIXELY0006 is gone too.
- XdlSharp passes `bool` and function pointers as integers, which Mono's wasm interpreter needs, so Pixely's own declarations for boolean arguments are gone. It mirrors the C API: strings go in as null-terminated UTF-8 spans and come back as pointers, which Pixely encodes and decodes itself.
- A local run or debugging session downloads one platform's libraries instead of every platform's, and the repository's projects no longer pin a RID to keep `bin/` small. The package is referenced by every project on the SDK, libraries included, because the restore of a test project does not yet see the `OutputType` that `Microsoft.NET.Test.Sdk` sets; `PrivateAssets` keeps it out of a library's nuspec.
- `Pointer<T>` is XdlSharp's, and Pixely's public API no longer exposes it.

Cost: a RID without an XDL package, such as musl, fails with PIXELY0014. A restore that missed the RID of a later `--no-restore` build fails with PIXELY0015 instead of shipping without XDL. XDL's satellites decode fewer formats: no animated PNG, TIFF, WebP or AVIF, and no Opus, WavPack, tracker, MIDI or GME audio. Every browser app build needs the `wasm-tools` workload, because XDL's archives relink the runtime; the SDK sets `WasmBuildNative` so that a missing workload fails the build. XdlSharp's own CI does not run Mono AOT in the browser.

## 2026-10-30: A game's tests build the game's app from a test builder

`TestApp.CreateBuilder()` in `Pixely.Testing` returns a `PixelyAppBuilder` with the test environment registered, and a test passes it to the game's own `Configure`, which the game makes public (`docs/testing.md`). The app runs on the stub GPU device and SDL's dummy video and audio drivers, is isolated from the machine's gamepads and theme, steps game time by 1/30 s per frame, and takes synthetic input through `TestInput`.

- A hosted game registers everything in `Configure`, so a test that runs `Configure` tests the app the game runs, instead of a registration copied into the test.
- A static factory returns a plain `PixelyAppBuilder` instead of a derived builder. The test environment has to be registered before `Configure`: the DI container creates every singleton at build, also one that a later registration hides, so a stub registered after `UseDefaultRendering` would still leave the SDL GPU device created. Registered first, the stub is kept by `UseGpu`, and `Build()` keeps the fixed-step clock.
- `AddHeadlessSupport()` adds nothing when synthetic input is already registered, so a `Configure` that calls it does not put a console on standard input into a test, even with `PIXELY_HEADLESS` set.
- `TestInput` queues its calls and replays them at `UpdateOrders.Input` of the next frame. Input sent at once between frames would reach the stage that the next frame replaces.
- An isolated app, headless or under test, does not wait 16 ms after a frame that no window drew: its game time does not follow the real clock, so nothing needs pacing.

Cost: a game that tests its app makes `Program` and `Configure` public. `Pixely.Testing` now depends on `Pixely.Headless` and uses its internals through `InternalsVisibleTo`, like the seams in core.

## 2026-10-30: Headless mode is its own assembly that an app adds

Headless mode moved from Pixely into `Pixely.Headless`: the synthetic input, its standard-input console and command interpreter, the offscreen window, the fixed-step clock and the image writer. An app adds it with `AddHeadlessSupport()`, and `PIXELY_HEADLESS` then turns it on. The generated `Main` of a hosted app calls it in Debug builds on the desktop. `PixelyConfig.Headless` is removed (`docs/headless.md`).

- An agent turns headless mode on with the variable, never through the config, so the variable is the one switch. An explicit call keeps that working for every hosted app without a module initializer or reflection, which a trimmed publish would break.
- A game decides whether its Release builds carry headless mode: a hosted game opts in by calling `AddHeadlessSupport()` in `Configure`, which in a Debug build does nothing, and a hand-written `Main` calls it where it wants.
- Core keeps three internal seams that `Pixely.Headless` uses through `InternalsVisibleTo`: a frame clock registered before `Build()` replaces the real one, an `IWindowFactory` creates the windows instead of the SDL device's swapchain windows, and `PixelyConfig.IsIsolated` leaves out real gamepads and the OS theme. The stub GPU device of `Pixely.Testing` creates its windows through `IWindowFactory` as well, and an app with two window factories fails when it creates a window.
- `IImageWriter` and `OffscreenWindow` moved with it into the `Pixely.Headless` namespace.

Cost: a hosted app's Release build and an app with its own `Main` that does not call `AddHeadlessSupport()` ignore `PIXELY_HEADLESS`. `Pixely.Headless` is built for the desktop and copied into the browser folder of the package, where it cannot load; the browser's generated `Main` does not call it, and the assembly is marked unsupported in the browser.

## 2026-10-29: The GPU types are abstract, and a stub device backs a game's renderer tests

`GpuDevice`, `CommandBuffer`, `RenderPass`, `ComputePass` and the internal `CopyPass` are abstract. Their public methods stay non-virtual and keep the validation; each calls an internal abstract core. `SdlGpuDevice`, `SdlCommandBuffer`, `SdlRenderPass`, `SdlComputePass` and `SdlCopyPass` hold the SDL GPU calls. `StubGpuDevice` and its command buffer and passes in the new `Pixely.Testing` record what reaches them instead, for a game's tests (`docs/testing.md`).

- The use is a game's own unit tests, so the stub is at the level of the types a renderer touches, not behind them, and a test asserts against the game's own pipelines, buffers and textures.
- Resources stay one type for every backend. A texture, buffer, sampler, pipeline, shader or fence holds a handle that only the device that created it reads, typed as the SDL object it is on the SDL device and an identifier on the stub. A backend therefore never downcasts what is bound to it, and `UserTexture`, `BorrowedTexture` and `SwapchainTexture` do not multiply by backend.
- Abstract classes rather than interfaces keep the public names and signatures. The generic methods (`PushVertexUniformData<T>`, `BindVertexBuffer<T>`, `CreateVertexBuffer<T>` and the others) stay non-virtual and pass bytes or the non-generic buffer to the core, so no generic virtual method is dispatched per call, which Mono AOT in the browser handles poorly.
- The constructors and cores are internal, so only Pixely and `Pixely.Testing`, through `InternalsVisibleTo`, derive from the types.
- The stub ships as its own assembly in the Pixely package, like `Pixely.Fitness`. A game that never references it has it trimmed away at publish, so NativeAOT sees no second subclass to dispatch between.
- `GpuMemorySystem` records into a `CommandBuffer` instead of holding SDL's command buffer, so its uploads go through whichever device it was given. The stub applies an upload when its command buffer is submitted and drops it when it is cancelled.
- Only SDL has swapchains, so a window over another device is that device's own, which an internal `IWindowFactory` of that device creates around an SDL window the factory created unclaimed. The stub's `StubWindow` hands out a swapchain texture at once; the headless `OffscreenWindow` would wait on the GPU each frame and keep a color target that nothing renders into. Headless mode on another device throws, because it exists to read frames back from the GPU.
- `UseGpu` keeps its rule that a registered device means the block is present; the stub is registered before it, with the same services, through the internal `GpuExtensions.AddGpuServices`. SDL's dummy video driver is picked through the internal `PixelyConfig.SdlVideoDriver`, which the factory sets just before `SDL_Init` and `SDL_Quit` clears, so the choice lasts as long as the app.

Cost: each GPU call goes through one virtual call, which the JIT's dynamic PGO turns into a guarded direct call where only the SDL subclass is seen; Mono AOT keeps the virtual call. Code outside the SDL subclasses that needs an SDL object, the swapchain window and window creation, casts to the SDL type. `SDL_BeginGPURenderPass` and `SDL_BeginGPUComputePass` returning no pass now throw instead of handing out a pass that throws `ObjectDisposedException` on first use, so `RenderPass.IsDefault()`, which reported such a pass, is removed. The stub runs no shader and has no SDL validation, so GPU behavior still has no automated tests. `Pixely.Testing` is built for the desktop and copied into the browser folder of the package, where it cannot load; the assembly is marked unsupported in the browser.

## 2026-10-20: Color is sRGB in images and windows and linear in shaders, with no opt-in

Textures created from images default to `R8G8B8A8UnormSrgb`, every window claimed for the GPU device has an `SDR_LINEAR` swapchain, and shaders work in linear light. `Color` and `FColor` became `SrgbColor` (bytes, as authored) and `LinearColor` (floats, what the GPU works with); `SrgbColor` converts to `LinearColor` implicitly. The palette `Colors` became `SrgbColors`, and `LinearColors` replaces `FColors` with the same palette converted to linear light. This reverses the closing of #647 and supersedes #648.

- An opt-in mixes formats, and every problem found in #647 and #648 came from that: Pixely.Ui writing sRGB values that an sRGB swapchain would encode twice, a sprite cache keyed by path that cannot hold one image in two formats, offscreen windows needing their own check, and a fallback that keeps the shader encode anyway. With one pipeline none of these exist.
- There is no fallback to the SDR swapchain, because it would need every shader to encode. Window creation fails without `SDR_LINEAR`. The browser gets it from XDL_wgpu `v20261020.072236`, which renders through an sRGB view of the canvas.
- The offscreen window of headless mode picks `B8G8R8A8UnormSrgb` or `R8G8B8A8UnormSrgb` by device support before its SDL window exists. This supersedes the fixed `B8G8R8A8Unorm` of the 2026-09-26 headless windows entry and the `CreateTexture(Image)` default of the 2026-10-12 models entry.
- Vertex colors stay `SrgbColor` bytes and shaders decode them per vertex, because linear light in 8 bits bands in dark tones.
- Textures an app creates itself keep explicit formats: a compute shader cannot write sRGB, so its target is UNORM or float, and a blit to the window encodes it.

Cost: `Color`, `FColor`, `Colors` and `FColors` are gone, a breaking change across the public API. Data textures created through `ITextureLoader`, `ICopyPass` or `GpuMemorySystem` (`CreateTexture`, `CreateTextureArray`) without a format are now sRGB and need `R8G8B8A8Unorm` passed explicitly. Translucent fills and anti-aliased text blend in linear light, so the UI looks slightly different. A uniform pushed as `SrgbColor` without a cast reaches the shader as bytes, because the push methods are generic. GPU behavior has no automated tests, since CI has no GPU. `FontRasterizationMode.Lcd` and color glyphs remain wrong, as before.

## 2026-10-12: The shader toolchain is imported as a project SDK

`Pixely.SdlangCompiler.props` and `.targets` import the `SlangDxcBundle.Toolchain` project SDK with an explicit `Version` instead of referencing the package. The SDK references only the build host's `SlangDxcBundle.Toolchain.<rid>` package and exposes its directory as `SlangDxcToolchainDirectory`.

- From `2026.19.0.1` the toolchain ships as an MSBuild project SDK plus one package per build host, and a `PackageReference` to the SDK package fails the build. The earlier single package carried all five platforms.
- Importing it from the shader props covers package consumers and source builds with one pin, because the Pixely SDK imports the same file.
- The toolchain SDK owns host detection, so Pixely no longer maps the host to a Slang platform, and macOS x64 hosts gain the compiler.
- The pin moves from `SlangVersion` to `SlangDxcToolchainVersion`, because the fourth component is a packaging revision, not part of the Slang version. The shader cache compares this version, so a new packaging revision recompiles shaders.

Cost: MSBuild resolves a named SDK once per build, so another project SDK in the same build that pins a different toolchain version silently wins, with only warning MSB4240.

## 2026-10-12: 3D models are binary glTF read in managed code

`Pixely.Models` loads binary glTF 2.0 (`.glb`) at runtime with its own reader: `System.Text.Json` with a source-generated context for the JSON chunk, and bounds-checked accessor reads for the binary chunk. Images inside the file are decoded through the new `IImageDecoder`. Pixely ships no model shader.

- glTF defines skins and keyframe animation, and its binary buffers need little conversion before upload.
- A managed reader adds no native library, so the desktop, NativeAOT and the browser share one code path. Assimp or another native importer would need its own archive for the browser.
- A primitive has two vertex buffers: the existing `PositionTextureNormalVertex` in slot 0, and `SkinVertex` (joints and weights) in slot 1 only for skinned primitives. Static and skinned primitives share one type, and static ones carry no unused joint data. A pipeline declares its slots, so static and skinned primitives need different pipelines.
- `IImageDecoder` is a separate interface instead of a new member of `IImageLoader`, so apps that implement `IImageLoader` keep compiling. `SdlImageDecoder` checks the decoded size and row pitch, and `CreateTexture(Image, TextureFormat)` checks the image before upload, so a malformed image fails instead of being truncated.
- Base color textures are uploaded as `R8G8B8A8UnormSrgb`, as glTF requires. `CreateTexture(Image)` keeps `R8G8B8A8Unorm`.
- The loader checks what it uses for memory safety and correct output, and repairs faults that exporters commonly write and that leave the data usable: weights that do not sum to 1, a joint repeated in one vertex, normals and rotations that are not unit length. Rejecting them would fail models from common tools. It is not a conformance validator.
- Matrices stay `System.Numerics` row-vector matrices, consistent with the rest of Pixely; reading glTF's column-major numbers in order gives them directly.
- Allocations are bounded before they happen. Accessor conversions and the vertex, skin and index arrays built from them are cached, and together with the skins' inverse bind matrices and the scenes' mesh nodes they are limited to 16 times the file's size, because accessors can alias the same bytes and scenes can share one hierarchy. Images are limited to 16,384 pixels a side and 16,384 × 16,384 pixels together, read from the PNG or JPEG header before decoding, because a small compressed image can declare gigabytes of pixels. The image limit is fixed rather than relative to the file, because valid textures compress far better than 16 to 1.
- A `ModelInstance` owns a pose, its matrices and its joint buffers, and a registered `ModelInstanceFactory` creates it, so a game never handles `GpuMemorySystem` for animation. The game calls `Animate` from its own update instead of Pixely updating every instance: the game decides time and which animation plays, and `GpuMemorySystem` already puts every upload of a frame into one copy pass, so a central update would batch nothing more. An instance does not own its `Model`, because several instances share one.

Cost: no `.gltf` files, morph targets, sparse accessors or extensions that a file requires. A game writes its own model shaders and picks the front face per draw, because glTF is right-handed and counter-clockwise while Pixely's pipeline default is clockwise and `PerspectiveCamera` is left-handed. Images decode through SDL3_image, so the browser decodes only the formats its `SDL3_image.a` was built with. The loader keeps no cache across loads. A file whose converted data exceeds 16 times its size fails, and so does one whose images exceed 1 GiB decoded, even if it is valid glTF. A small file can still make the loader use about 3 GiB while it uploads its largest image.

## 2026-10-06: Uploads are waited for on V3DV

With `PixelyConfig.UploadWait` on, `GpuMemorySystem.Submit()` submits the uploads with `SDL_SubmitGPUCommandBufferAndAcquireFence` and waits on the fence, so a render coordinator submits the frame only after its uploads have finished. `Automatic`, the default, turns it on when the device's driver name (`SDL_PROP_GPU_DEVICE_DRIVER_NAME_STRING`) starts with `V3DV`, and off everywhere else. `PIXELY_UPLOAD_WAIT` overrides it.

- On the Raspberry Pi 5 (V3DV, Mesa 25.0.7 and 26.1.6), geometry read from a storage buffer updated every frame had holes on the 64 px tile grid: binning ran before the upload finished. SDL ends the copy with the transfer write to shader read barrier, so it is a driver bug, but Pixely still has to draw correctly there.
- Of the measured workarounds, only waiting before the frame's command buffer fixed both Mesa versions (0 of 30 damaged frames, against 6 to 30 without it). Waiting at the start of each frame left 24 of 30 on Mesa 25.0.7. Turning binning off with `V3D_DEBUG=cl_nobin` dropped from about 50 to 20 fps. The wait cost no measurable frame rate on the Pi.
- The measurement waited for the whole GPU to go idle. The fence covers the upload submission, which is what the frame needs, so it does not wait for the whole GPU to go idle.
- Elsewhere the wait only stops the uploads from overlapping with the work before them, so it is not on by default for every driver.
- Mesa reports `V3DV Mesa` as the driver name and the version separately, so the match covers every Mesa version until the bug is fixed. The variable lets a newer Mesa be checked without a rebuild.
- The browser cannot wait on a fence, and V3DV is never its driver, so `On` fails there and `Automatic` is off.

Cost: on V3DV the CPU waits for the frame's copies every frame. A V3DV driver that reports another name is not matched. Buffer cycling still needs no fences (2026-09-29 and 2026-09-26): this fence works around the driver, not the tracking of copies in use.

## 2026-10-05: Draws have no base vertex or first instance

`RenderPass` has no first instance or vertex offset, and the compiler maps `SV_InstanceID` and `SV_VertexID` to Slang's Vulkan semantics for SPIR-V and Metal. Pixely no longer requests Vulkan's `shaderDrawParameters`.

- Slang compiles `SV_InstanceID` and `SV_VertexID` as Direct3D defines them. For SPIR-V it subtracts `BaseInstance` and `BaseVertex`, which needs `shaderDrawParameters`, and Slang has no option to turn that off.
- SDL skips every Vulkan device that lacks a requested feature. The Raspberry Pi 5's V3D driver lacks this one, so SDL picked llvmpipe, Mesa's CPU renderer.
- WGSL never subtracts, so a non-zero start already gave different IDs in the browser.
- The Vulkan semantics read the plain index, so with every draw starting at 0 they equal the Direct3D ones. DXC rejects them, so the Direct3D 12 and WGSL compiles keep the original semantics.
- The slangc options are part of the source hash, so outputs compiled before this change are compiled again.
- The defines match only the exact spelling, while Slang reads semantics in any case. A SPIR-V output that still declares the `DrawParameters` capability fails the build, which also catches the base vertex, base instance and draw index semantics.

Cost: a shader that needs a start reads it from a uniform, and a draw over a later vertex range needs its own indices. The shader metadata no longer records whether a vertex shader reads either ID.

## 2026-10-05: Performance diagnostics are logged, measured at three points, and count no draws

With `PIXELY_DIAGNOSTICS`, `PixelyApp.RunFrame` and `RenderCoordinator<T>` record the update, the render and the swapchain wait of every frame in `FrameTimings`, through `IFrameTimingRecorder`. `PerformanceReport`, an updatable, logs the average, 95th percentile and maximum of each every 5 seconds, together with gen0 collections and GPU memory, and the GPU device at startup and each window's swapchain. Without diagnostics the recorder is `NullFrameTimingRecorder` and no report is created. `Build()` registers them last, and the report resolves the logger factory and the GPU device only while diagnostics are on, so diagnostics change neither when the app's services are created nor when they are disposed. This replaces `PerformanceTracker`, which Pixely never registered and which read the frame clock, so in headless mode it reported the fixed step.

- The numbers must be readable on a kiosk compositor, where the screen is the game, so they go to the log instead of an overlay.
- .NET metrics with `dotnet-counters` would give percentiles and gen0 collections for free, but a NativeAOT app needs `EventSourceSupport` at build time. Diagnostics must turn on in the shipped build with an environment variable.
- SDL GPU has no timestamp queries, so the swapchain wait stands in for GPU time, and timing each renderer would measure only command recording.
- Recording and reporting are separate, so the callers depend on a recorder that does nothing while diagnostics are off instead of checking for null, and another reader, such as an overlay, can use the same timings.
- Counting draws, binds, render passes and uploaded bytes needs hooks in `RenderPass`, `CommandBuffer` and `CopyPass`. The time split already tells a CPU-bound frame from a GPU-bound one, so they are left out.

Cost: the swapchain wait of a custom render coordinator, or of a `RenderCoordinator<T>` the app creates itself, counts as render time. Only the root provider's GPU device is reported. Reports end after 4096 frames at most, so a loop faster than about 800 frames per second reports more often than every 5 seconds. The report is written during the next frame's update, so that update also counts writing it.

## 2026-10-02: Brotli decompression in the page is opt-in

With `PixelyBrowserBrotli=true`, the default `main.js` installs a resource loader that fetches the `.br` copy of `dotnet.native.wasm`, of each assembly and of the ICU data and decompresses it in the page. The page uses `DecompressionStream` where it decodes Brotli and google/brotli's JavaScript decoder from jsDelivr elsewhere. Without the property nothing changes.

- GitHub Pages sets no custom headers. It compresses `.wasm` with gzip on the fly and serves `.br` files as opaque files, so the browser never uses the Brotli copies a publish writes.
- Brotli makes the ManyWorlds `_framework/` download 22% smaller than gzip (2.1 MB against 2.6 MB), and 30% smaller with `RunAOTCompilation` (3.6 MB against 5.1 MB).
- Chrome's `DecompressionStream` has no Brotli, so a decoder in JavaScript is the only way there. It costs 67 KB gzipped, loaded only where it is needed.
- On a host that sends `Content-Encoding: br` itself, the loader saves nothing and makes Chrome slower, so it is off by default.
- `main.js` is a static file and cannot read MSBuild properties. A publish puts the property in its boot config as `extensions.pixely`, which the runtime hands to `onConfigLoaded` before any download, with `disableIntegrityCheck` and `disableNoCacheFetch` for the fallback. A build writes no `.br` files and gets no extension, so the loader stays off there.
- Anything that keeps a `.br` file from being used falls back to the original: a missing file, a failed request, or a decoder that did not load. A streamed file that fails partway continues from the original, because the runtime does not refetch `dotnet.native.wasm`. A file from another origin is left to the runtime, because CORS hides its `Content-Encoding`.
- The decoder comes from jsDelivr, pinned to the v1.2.0 tag and its SHA-256, so neither the repository nor the package carries a 150 KB minified file. `import()` checks no integrity, so the page fetches it with one and imports it from a data URL.

Cost: streamed files skip the runtime's integrity check, and only a truncated one recovers: a corrupt one can decode to wrong bytes before it fails, since Brotli has no checksum. Files the JavaScript decoder decodes are checked against their hash. The fallback never sees a file's own cache or credentials setting. `onConfigLoaded` belongs to the loader, so a page that sets its own calls `configureCompressedResources` from it. Where the decoder is needed, each player's browser contacts jsDelivr, and a page whose Content-Security-Policy blocks it, or blocks `data:` scripts, downloads the originals. On Chrome, `dotnet.native.wasm` compiles only after it has fully arrived and been decoded, about 220 ms for a 13 MB AOT runtime. A publish whose `.br` files were removed costs one failed request per file before the original, and the browser logs each one as a console error.

## 2026-10-02: Browser content is a project-owned archive in the wasm file system

A browser app ships `Content.pk3` as a `PixelyBrowserVfsFile`: a static web asset that the runtime downloads and writes to its in-memory file system below `/` before `Main`. `AddDefaultContent` and `AddZip` load it unchanged, so `UseDefaultContent()` works on both hosts.

- The WebAssembly SDK's `WasmFilesToIncludeInFileSystem` only tags files that are already static web assets, and only in the build. The nested publish of a relinked runtime and a publish without build skip that step and reload the build manifest. So Pixely defines the asset and tags it itself, and also lists it in that item, because only the SDK's step reaches the build boot config.
- Static web assets are resolved before `CopyFilesToOutputDirectory`, so the archive is zipped from the project's content tree. The Pixely target depends on `Compile`, so generated shaders exist however the target is reached.
- The project packages the archive, as on the desktop: content producers do not choose a distribution, and the consuming project does.

Cost: the whole archive downloads into memory before `Main` starts, so its size is startup time and memory, and nothing streams. A browser build zips and copies the archive on every build, because incremental inputs cannot see a deleted file. Two target paths cannot differ only in case, although the file system tells them apart: MSBuild batches item metadata ignoring case, and both the SDK's step and Pixely's tagging batch on the target path.

## 2026-09-30: Every frame requests a swapchain texture, and a frame no window draws waits

On the desktop, `RenderCoordinator` acquires a command buffer and a swapchain texture every frame, even for a hidden or minimized window, and runs renderers only while `Window.IsRenderable` is true. In the browser it skips a window that is not renderable. The WebGPU fork frees finished work on every submit, so the browser needs no swapchain request to free it. When no texture comes back, it submits the command buffer instead of cancelling it, except in the browser, where the WebGPU fork returns no texture while its submissions in flight reach the frame limit and a submission would only hold a slot. The coordinator also submits the command buffer after disposing the context, so no provider or context has to request the texture or submit; providers, contexts and renderers must not submit or cancel the command buffer, and a different acquire needs a custom `IRenderCoordinator`. Providers are called only for a frame that is drawn, so a frame nobody sees is submitted without a context. When no window draws a frame, `PixelyApp.RunFrame` waits up to 16 ms for an SDL event, except in the browser.

- SDL's Vulkan backend frees finished GPU work only on a submit that requested a swapchain texture, or on a fence wait. Skipping the request kept every uploaded buffer in use, so each update cycled it into a new copy. Metal and D3D12 free finished work on every submit.
- Requesting is what SDL's own usage assumes, and its 2025-07-31 fix for hidden windows relies on it. The alternative was a fence wait in the frame loop whenever no window rendered, which blocked on the GPU on every backend.
- Apple documents that `nextDrawable`, which SDL's Metal acquire calls for hidden windows too, waits up to one second when no drawable is free. Measured on GitHub's macOS 14.8 and 26.6 runners, on the Apple Paravirtual device, with SDL 3.4.14 and 3.4.16: for a minimized and for a hidden window the acquire never blocked, always returned a texture, and memory stayed flat.
- A hidden or minimized window paces nothing. Vulkan returns no texture at once for a hidden window, and on macOS 14 Metal returned 300 textures in 0.02 s for a minimized one. Without the wait the loop spins and every update records uploads for frames nobody sees. A driver that reports a zero extent for a minimized window, such as NVIDIA on Win32, makes each Vulkan acquire wait for the device to go idle instead (#597).

Cost: on Metal and D3D12, a hidden or minimized window presents an undrawn texture every frame, and so does a minimized Vulkan window whose surface keeps a non-zero size. An app without window rendering must submit `GpuMemorySystem` itself, and with a claimed window it never requests a texture, so on Vulkan it keeps finished work until it waits on a fence. D3D12 was not measured. The wait is a fixed 16 ms, not the display's refresh rate.

## 2026-09-29: Buffer updates cycle the GPU buffer

`CopyPass.UpdateVertexBuffer`, `UpdateIndexBuffer` and `UpdateStorageBuffer` pass `cycle = true` to `SDL_UploadToGPUBuffer`, so an update never overwrites a buffer that an earlier submission still reads.

- SDL tracks which copies are in use, so Pixely needs no fences. On Vulkan this relies on every frame requesting a swapchain texture (2026-09-30).
- A pass keeps the copy it bound, so `RenderPass` takes vertex and index counts at bind time.

Cost: an update replaces the whole contents, not a prefix, and shows in a pass only after the next bind. Each copy is full size and uncounted by the GPU memory tracking. `CopyPass.UploadToBuffer` lists the details.

## 2026-09-28: Headless apps run in lockstep with their input, on a fixed step

In headless mode game time starts at 0 and advances by 1/30 second per frame. Frames run only through `wait N`, as fast as they can, and when no command is left the app blocks on standard input. The end of input quits the app.

- A scenario must give the same frames on every run. That needs the frame loop to advance on the script's text. With frames on the real clock, a command lands in whichever frame is running when it arrives.
- A time scale on the real clock stops working above about 3x, because `TimeDelta` is capped at 0.1 second. A fixed step gives the same frame times at any speed.
- Unpaced frames need a limit on GPU work in flight, so an offscreen window waits for earlier GPU work when its texture is acquired.

Cost: nothing happens without a `wait`. A blocked app processes no SDL events. Work that follows the real clock, such as loading on a background thread, can finish in different frames from run to run.

## 2026-09-27: Small objects that die within a frame are allocated, not pooled

`CommandBuffer`, `RenderPass`, `CopyPass` and `BasicRenderContext` are classes allocated every frame. Small managed objects that nothing references after the frame are allocated rather than pooled.

- A collection of the youngest generation costs time per surviving object, not per dead one. This holds for the .NET GC on desktop and for Mono's SGen in the browser.
- A collection frees dead objects instead of promoting them, so these objects reach an older generation only if a collection happens during their frame.
- A pooled object that a caller stores by mistake comes back in a later frame and acts on that frame's work, a bug far from its cause. A stored `RenderPass` or `CommandBuffer` throws `ObjectDisposedException` instead.
- Pooling render contexts would change the public `RenderContextProvider<TRenderContext>` API, which every custom render context goes through.
- A `ref struct` would make storing them a compile error, but it changes the API more than pooling does.
- Native allocations per frame, such as transfer buffers, stay a defect (#468).

Cost: each allocation still clears memory and brings the next collection closer, and every collection in the browser stops the app. Large objects are not covered: the browser puts objects over about 8 KB in a separate large object space.

Sources: [.NET GC fundamentals](https://learn.microsoft.com/dotnet/standard/garbage-collection/fundamentals), [Mono SGen](https://www.mono-project.com/docs/advanced/garbage-collector/sgen/), [Blazor WebAssembly GC pauses](https://github.com/dotnet/aspnetcore/issues/21085), [wasm large object space fragmentation](https://github.com/dotnet/runtime/issues/118044).

## 2026-09-26: Buffer uploads share one transfer buffer that SDL cycles

`CopyPass` writes a submission's buffer uploads at increasing offsets into one transfer buffer, growing up to 1 MiB. A map at offset 0, the first of each submission or the first into a grown buffer, passes `cycle = true`, and later maps pass `false`.

- A render path that allocates every frame is a defect on the Raspberry Pi 5 target (#468), and a buffer updated every frame created a native transfer buffer every frame.
- With `cycle = true`, SDL hands out a copy of the transfer buffer that no submission in flight still reads, and creates one only when all copies are in use. It tracks that itself: Pixely needs no fences and never waits.
- In the browser, the WebGPU fork checks fences without blocking on every submit, so cycling needs no ASYNCIFY or JSPI. Uploads from the main thread copy from CPU memory when they are recorded, so the browser does not depend on cycling at all.
- Only a map at offset 0 may cycle. The submission's own uploads mark the buffer as in use, so cycling on every map would create a copy per upload. A grown buffer is not in use yet, so SDL does not copy it.
- A Pixely ring of fenced slots did the same with more code: slots, fence queries, and state per submission.

Cost: SDL keeps a copy per submission in flight at the buffer's current size until the buffer is released, so after growing to 1 MiB each copy is 1 MiB. In the browser, every cycling map clears the whole CPU-side buffer, and each copy is a WebGPU buffer the GPU never reads. An upload over 1 MiB, one that does not fit the buffer at 1 MiB, and every texture upload still create their own transfer buffer.

## 2026-09-26: Headless windows are not claimed for the GPU device

`Window` is abstract. `SwapchainWindow` is claimed for the GPU device and presents through its swapchain. `OffscreenWindow`, the window of a headless run, is never claimed and renders into a texture.

- SDL's Vulkan backend frees finished work, released buffers included, only on a submit that requested a swapchain texture or when no window is claimed. A claimed offscreen window never requests one, so a headless run kept every released buffer until a screenshot waited on a fence.
- Each kind of window owns what differs: the swapchain window releases its claim on dispose, and the offscreen window has no claim to release.

Cost: an unclaimed window has no swapchain to report a format, so `OffscreenWindow.ColorTargetFormat` is the fixed `B8G8R8A8Unorm`, the SDR swapchain format of Vulkan and D3D12. A Vulkan driver without it gives a desktop run `R8G8B8A8Unorm` instead, so the two runs then render in different formats. Metal was not checked.

## 2026-09-24: Browser native archives come from a URL pinned by SHA-256, not from a NuGet package

A browser app links a prebuilt Emscripten archive, such as `libXDL_wgpu.a` from a GitHub release, with a `NativeUrlReference` that names the URL and the file's SHA-256. The SDK downloads it into a cache in the project's `obj` folder and makes it a `NativeFileReference`.

- The archives are published as release assets. A NuGet package that wraps them would be one more package to build, version and publish for every archive release.
- The hash pins the file as a package version would, and a cached file needs no network.
- The WebAssembly targets choose to relink from the count of `NativeFileReference` items in a target. A Pixely target that runs before it downloads the files and adds the items, so a `NativeUrlReference` from `Directory.Build.targets` or a package's targets counts too.
- The cache is per project. A cache shared across projects needs an atomic replace for builds that download at once, and MSBuild's `Move` deletes the destination first on Linux and macOS.
- URL references go first on the link line, so an archive such as `libXDL_wgpu.a` replaces the functions it defines in a `SDL3.a` that stays a file.

Cost: the first build of each project needs the network, and so does every build after `obj` is deleted, such as on a fresh clone or in CI. An asset of a private repository needs credentials, which the download does not send. A URL with a query string does not work, because `?` is an MSBuild wildcard. The cache path and the file name come from the URL, which is untested on Windows.

## 2026-09-23: The browser page's end tears down the WebGPU device and SDL

In the browser, disposing the app releases Pixely's own GPU resources and windows but calls neither `SDL_DestroyGPUDevice` nor `SDL_Quit`. The tab ends the app, and the browser frees the device, SDL and the wasm memory with the page.

- WebGPU requests and completes work only through promises, and SDL's WebGPU backend can wait for them only by suspending the wasm stack.
- Asyncify is ruled out: the .NET browser runtime is not built with it, and it slows the whole module.
- JSPI is too recent to require: Firefox 153 (July 2026) and Safari 27 (September 2026) were the last to ship it.
- A clean destroy has to wait for the last submissions, which a synchronous `Dispose` cannot do. Awaiting the queue before `Dispose` covered only the paths that awaited first.
- The device itself is still requested by the page and adopted by SDL through the WebGPU backend's custom create properties, before `Build()`.

Cost: GPU memory stays allocated after the app ends until the page is left, including while the default page shows its stop message and possibly while the page sits in the back/forward cache, which WebGPU does not block in Chromium. A second app in the same page is unsupported.

Sources: [Emscripten `EXIT_RUNTIME`](https://emscripten.org/docs/tools_reference/settings_reference.html), [WebGPU Explainer](https://gpuweb.github.io/gpuweb/explainer/), [JSPI support](https://caniuse.com/wf-wasm-jspi), [Chromium bfcache blocking features](https://chromium.googlesource.com/chromium/src/+/refs/heads/main/third_party/blink/public/mojom/scheduler/web_scheduler_tracked_feature.mojom).
