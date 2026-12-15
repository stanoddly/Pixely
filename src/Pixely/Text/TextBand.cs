namespace Pixely.Text;

/// <summary>
/// A vertical range of a run of text in pixels, counted down from the top of its line box, which is the top of the sprite
/// <see cref="IFont.CreateTextSprite"/> draws. Half-open: <see cref="Top"/> is the first row in the band and <see cref="Bottom"/>
/// the first row below it.
/// </summary>
public readonly record struct TextBand(int Top, int Bottom)
{
    public int Height => Bottom - Top;
}
