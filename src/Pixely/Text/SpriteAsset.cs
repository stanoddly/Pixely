using Pixely.Gpu;
using Pixely.Sprites;

namespace Pixely.Text;

public record TextSpriteAsset(Texture Texture, ShortRectangle ImageRegion) : SpriteAsset(Texture, ImageRegion)
{
    /// <summary>
    /// The smallest rectangle holding every pixel the text draws, relative to the top left corner of <see cref="SpriteAsset.ImageRegion"/>.
    /// Null when the text draws no pixel, such as only spaces, or when the font system does not know.
    /// </summary>
    public ShortRectangle? InkBounds { get; init; }
}
