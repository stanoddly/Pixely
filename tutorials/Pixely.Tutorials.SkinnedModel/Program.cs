using Pixely.App;
using Pixely.Models;
using Pixely.RenderOrchestration;

namespace Pixely.Tutorials.SkinnedModel;

static partial class Program
{
    static void Configure(PixelyAppBuilder builder)
    {
        builder
            .UseDefaultContent()
            .UseDefaultRendering(new WindowConfig(Size: (800, 600), Title: "Skinned model"));

        builder.RegisterModelLoading();
        builder.AddSingleton<AnimatedModels>(AnimatedModels.Create);
        builder.AddAlias<IUpdatable, AnimatedModels>();
        builder.AddSingleton<IRenderer<BasicRenderContext>>(ModelRenderer.Create);
    }
}
