using Pixely.Gpu;
using Pixely.Testing;
using Pixely.Text;

namespace Pixely.Ui.Tests;

/// <summary>
/// A <see cref="FixedWidthFont"/> that also rasterises, for the tests that have to paint text
/// rather than only lay it out. Kept apart from <see cref="FixedWidthFont"/> so that the tests
/// which must not rasterise still fail loudly when they do.
/// </summary>
/// <remarks>
/// A cap band and ink rows, when given, are the same for every text unless <see cref="CapBandsByText"/> names the text. A scalable
/// font scales them, its character width and its line height by the factor, rounded half away from zero, as a real font's metrics
/// follow its size.
/// </remarks>
internal sealed class RasterisingFont : IFont
{
    public const int CharacterWidth = FixedWidthFont.CharacterWidth;
    public const int LineHeight = FixedWidthFont.LineHeight;

    // A stub device's texture: a paint pass records it without dereferencing anything.
    private readonly Texture _texture;
    private readonly int _characterWidth;
    private readonly int _lineHeight;
    private readonly TextBand? _capBand;
    private readonly TextBand? _inkRows;
    private readonly bool _scalable;
    private readonly Dictionary<float, RasterisingFont> _scaledFonts = new();

    public RasterisingFont(TextBand? capBand = null, TextBand? inkRows = null, bool scalable = false)
        : this(StubGpuDevice.Create().CreateTexture(new ShortSize(256, 256), TextureFormat.R8G8B8A8Unorm, TextureUsage.Sampler), CharacterWidth, LineHeight,
            capBand, inkRows, scalable)
    {
    }

    private RasterisingFont(Texture texture, int characterWidth, int lineHeight, TextBand? capBand, TextBand? inkRows, bool scalable)
    {
        _texture = texture;
        _characterWidth = characterWidth;
        _lineHeight = lineHeight;
        _capBand = capBand;
        _inkRows = inkRows;
        _scalable = scalable;
    }

    public int SpriteCount { get; private set; }

    /// <summary>Cap bands of particular texts, which a scaled font does not keep.</summary>
    public IReadOnlyDictionary<string, TextBand> CapBandsByText { get; init; } = new Dictionary<string, TextBand>();

    public ShortSize Measure(string text) => new((ushort)(text.Length * _characterWidth), (ushort)_lineHeight);

    public TextBand? MeasureCapBand(string text) => CapBandsByText.TryGetValue(text, out TextBand band) ? band : _capBand;

    public TextSpriteAsset CreateTextSprite(string text)
    {
        SpriteCount++;
        ShortSize size = Measure(text);
        ShortRectangle? inkBounds = _inkRows is TextBand rows ? new ShortRectangle(0, (short)rows.Top, size.Width, (ushort)rows.Height) : null;
        return new TextSpriteAsset(_texture, new ShortRectangle(0, 0, size.Width, size.Height)) { InkBounds = inkBounds };
    }

    public IFont? GetScaled(float factor)
    {
        if (!_scalable)
        {
            return null;
        }

        if (!_scaledFonts.TryGetValue(factor, out RasterisingFont? scaled))
        {
            scaled = new RasterisingFont(_texture, Scale(_characterWidth, factor), Scale(_lineHeight, factor), Scale(_capBand, factor), Scale(_inkRows, factor), false);
            _scaledFonts[factor] = scaled;
        }

        return scaled;
    }

    private static int Scale(int length, float factor) => (int)Math.Round(length * (double)factor, MidpointRounding.AwayFromZero);

    private static TextBand? Scale(TextBand? band, float factor) =>
        band is TextBand value ? new TextBand(Scale(value.Top, factor), Scale(value.Bottom, factor)) : null;
}
