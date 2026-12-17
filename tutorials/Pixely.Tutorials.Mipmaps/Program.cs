using Pixely.App;
using Pixely.RenderOrchestration;

namespace Pixely.Tutorials.Mipmaps;

static partial class Program
{
    static void Configure(PixelyAppBuilder builder)
    {
        builder
            .UseDefaultContent()
            .UseDefaultRendering(new WindowConfig(Size: (960, 540), Title: "Mipmaps: without on the left, with on the right"));

        builder.AddSingleton<IRenderer<BasicRenderContext>>(MipmapsRenderer.Create);
    }
}
