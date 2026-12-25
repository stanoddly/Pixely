using System.Numerics;
using Pixely;
using Tumble;

namespace Peachy.Game.State;

public sealed class World
{
    public Chore CurrentChore = new IdleChore();
    public Vector2 Position;
    public Rectangle Bounds;
    public Size<int> Extent;
    public Simulation? Simulation;
    private readonly Vector2[] path = [];

    public ReadOnlySpan<Vector2> Path => path;

    public Rectangle Area => Bounds;
}
