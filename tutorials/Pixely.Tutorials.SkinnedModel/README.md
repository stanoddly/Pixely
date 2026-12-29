# Skinned model

This tutorial loads `Content/models/CesiumMan.glb` and `Content/models/Column.glb`, which has normal maps, with `IModelLoader`, plays their animations on a `ModelInstance` each, and draws them with its own shaders. Pixely loads the model; drawing it is up to the game, so the shaders here are an example, not part of Pixely. See [docs/models.md](../../docs/models.md) for the API.

```shell
dotnet run --project tutorials/Pixely.Tutorials.SkinnedModel
```

The man is drawn three times, side by side:

| Copy | What it shows | What it should look like |
| --- | --- | --- |
| Left | Mirrored on X | The middle copy's mirror image, including the logo on the head, with the same lighting. No faces are missing, because its placement has a negative determinant and it draws with clockwise front faces. |
| Middle | As loaded | The man walking in place, facing the camera, lit from the upper right. |
| Right | Drawn as if double-sided | Identical to the middle copy. The mesh is closed, so turning culling off shows nothing new; the copy only exercises that path. |

Between the men, a swaying eight-sided column on a base is drawn twice. Its studs are only in the normal map, so they look round but never stand out from the outline:

| Copy | What it shows | What it should look like |
| --- | --- | --- |
| Left | Mirrored on X and drawn as if double-sided | The right copy's mirror image in shape, but lit from the same side. |
| Right | As loaded | Every stud is brightest toward the upper right. The texture is mirrored between the left and right half of the column, and the studs of both halves are lit alike. |

`create_column.py` writes the model. Its base has `TANGENT`, and its column has none, so the loader generates the column's tangents.

The close camera shows the side copies from 18 degrees off their axis, so they look turned compared to the middle one; a distant camera shows them identical.

## How it draws

- `AnimatedModels` calls `ModelInstance.Animate` every frame with `FrameClock.ElapsedTime`, which updates the pose, the world and joint matrices, and the joint storage buffer. The copies of a model share one instance.
- `ModelRenderer` draws every node with a mesh in the default scene. A node with a skin uses `model_skinned.slang`, which takes the vertex's four joints and weights from vertex buffer slot 1 and blends their matrices. A node without one uses `model_static.slang` with the node's world matrix. Each copy's placement applies after the node's world matrix or the joints.
- A primitive with tangents uses `model_skinned_normal.slang` or `model_static_normal.slang`, with the tangents in the last vertex buffer slot, 2 or 1. The sign of the bitangent is negated for mirrored transforms, and the side of a double-sided face comes from the triangle's plane ([models.md](../../docs/models.md#normal-maps)).
- Each program has three pipelines: back-face culling with counter-clockwise front faces, the same with clockwise front faces for mirrored transforms, and no culling for double-sided materials. `ModelInstance.GetWinding` picks a static draw's winding from the sign of its world matrix's determinant. A skinned draw has no single world matrix, so `GetSkinWinding` uses the signs of its joint matrices' determinants times its placement's, and the draw turns culling off when they differ. The signs are a heuristic that fits a typical rig ([models.md](../../docs/models.md#coordinates-and-winding)).
- glTF is right-handed with +Y up, so the camera uses `Matrix4x4.CreateLookAt` and `CreatePerspectiveFieldOfView`. `Pixely.Utils.PerspectiveCamera` is left-handed and would mirror the model.
- Base color textures are sRGB, so sampling returns linear values, and `BaseColorFactor` is a `LinearColor`. The fragment shader lights in linear light and writes the result as it is: the swapchain is an sRGB format, so the GPU encodes it on write.
- Skinned normals use the cofactor matrix of the blended joint matrix, which keeps them correct under non-uniform scale and mirroring. The fragment shader turns each normal toward the camera before lighting, so the back of a double-sided face is lit too.

## Not covered

- Alpha blending: `AlphaMode.Blend` materials are drawn opaque. `AlphaMode.Mask` discards below the cutoff.
- Metallic-roughness, occlusion and emissive maps, which the loader does not read.

## Credits

Cesium Man is © 2017, Cesium, under CC-BY 4.0. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
