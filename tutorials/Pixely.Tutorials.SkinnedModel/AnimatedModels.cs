using Pixely.Models;

namespace Pixely.Tutorials.SkinnedModel;

// Plays each model's first animation on one instance. The renderer draws the instances several times, at different placements.
public sealed class AnimatedModels : IUpdatable, IDisposable
{
    private readonly FrameClock _frameClock;

    private AnimatedModels(ModelInstance man, ModelInstance column, FrameClock frameClock)
    {
        Man = man;
        Column = column;
        _frameClock = frameClock;
    }

    public ModelInstance Man { get; }

    // A column on a base, both with a normal map.
    public ModelInstance Column { get; }

    public void Update()
    {
        Animate(Man);
        Animate(Column);
    }

    public void Dispose()
    {
        Dispose(Man);
        Dispose(Column);
    }

    public static AnimatedModels Create(IModelLoader modelLoader, ModelInstanceFactory modelInstanceFactory, FrameClock frameClock)
    {
        ModelInstance man = Load("models/CesiumMan.glb", modelLoader, modelInstanceFactory);
        try
        {
            return new AnimatedModels(man, Load("models/Column.glb", modelLoader, modelInstanceFactory), frameClock);
        }
        catch
        {
            Dispose(man);
            throw;
        }
    }

    private void Animate(ModelInstance instance)
    {
        if (!instance.Model.Animations.IsEmpty)
        {
            instance.Animate(instance.Model.Animations[0], _frameClock.ElapsedTime);
        }
    }

    private static ModelInstance Load(string path, IModelLoader modelLoader, ModelInstanceFactory modelInstanceFactory)
    {
        Model model = modelLoader.Load(path);
        try
        {
            return modelInstanceFactory.Create(model);
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    private static void Dispose(ModelInstance instance)
    {
        instance.Dispose();
        instance.Model.Dispose();
    }
}
