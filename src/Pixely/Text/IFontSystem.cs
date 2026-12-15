using Pixely.Gpu;

namespace Pixely.Text;

public interface IFontSystem: IDisposable
{
    Font Load(string path, float size, FontRasterizationMode rasterizationMode = FontRasterizationMode.Blended, FontHintingMode hintingMode = FontHintingMode.Normal,
        FontStyle style = FontStyle.Normal, IReadOnlyList<FontVariation>? variations = null, IReadOnlyList<FontFeature>? features = null, float letterSpacing = 0);
    TextSpriteAsset CreateTextSprite(string text, Font font);
    ShortSize MeasureTextSprite(string text, Font font);

    /// <summary>
    /// <paramref name="font"/> at <paramref name="factor"/> times its size, see <see cref="Font.GetScaled"/>. Null when this
    /// font system cannot rasterise the font at another size. Internal, because only Pixely creates a <see cref="Font"/>.
    /// </summary>
    internal Font? GetScaled(Font font, float factor) => null;

    /// <summary>
    /// The cap band of <paramref name="text"/> in <paramref name="font"/>, see <see cref="IFont.MeasureCapBand"/>. Null when this font
    /// system cannot tell. Internal with a default, so an outside implementation of this interface keeps compiling.
    /// </summary>
    internal TextBand? MeasureCapBand(string text, Font font) => null;

    void ReleaseFont(Font font);
}
