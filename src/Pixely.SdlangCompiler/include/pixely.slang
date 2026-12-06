#pragma once

// Marks a texture whose format WebGPU cannot filter on every device, such as R32Float, so the browser binds it as unfilterable.
// Its sampler must use nearest filtering. See docs/shaders.md.
[__AttributeUsage(_AttributeTargets.Var)]
struct UnfilterableAttribute
{
};
