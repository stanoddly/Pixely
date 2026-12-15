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
/// A cap band and ink rows, when given, are the same for every text unless <see cref="CapBandsByText"/> names the text. Ink columns,
/// when given, are the gaps left and right of the ink, so the ink spans the rest of each sprite's width. Without them the ink spans
/// the whole width, and without either the sprite has no ink. A scalable font scales the band, the rows, the gaps, its character
/// width and its line height by the factor, rounded half away from zero, as a real font's metrics follow its size.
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
    private readonly (int Left, int Right)? _inkColumns;
    private readonly bool _scalable;
    private readonly Dictionary<float, RasterisingFont> _scaledFonts = new();

    public RasterisingFont(TextBand? capBand = null, TextBand? inkRows = null, bool scalable = false, (int Left, int Right)? inkColumns = null)
        : this(StubGpuDevice.Create().CreateTexture(new ShortSize(256, 256), TextureFormat.R8G8B8A8Unorm, TextureUsage.Sampler), CharacterWidth, LineHeight,
            capBand, inkRows, inkColumns, scalable)
    {
    }

    private RasterisingFont(Texture texture, int characterWidth, int lineHeight, TextBand? capBand, TextBand? inkRows, (int Left, int Right)? inkColumns,
        bool scalable)
    {
        _texture = texture;
        _characterWidth = characterWidth;
        _lineHeight = lineHeight;
        _capBand = capBand;
        _inkRows = inkRows;
        _inkColumns = inkColumns;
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
        return new TextSpriteAsset(_texture, new ShortRectangle(0, 0, size.Width, size.Height)) { InkBounds = InkBounds(size) };
    }

    private ShortRectangle? InkBounds(ShortSize size)
    {
        if (_inkRows == null && _inkColumns == null)
        {
            return null;
        }

        TextBand rows = _inkRows ?? new TextBand(0, size.Height);
        (int left, int right) = _inkColumns ?? (0, 0);
        int width = size.Width - left - right;

        // Gaps scaled apart can together exceed a narrow sprite, which then draws nothing.
        if (width <= 0 || rows.Height <= 0)
        {
            return null;
        }

        return new ShortRectangle((short)left, (short)rows.Top, (ushort)width, (ushort)rows.Height);
    }

    public IFont? GetScaled(float factor)
    {
        if (!_scalable)
        {
            return null;
        }

        if (!_scaledFonts.TryGetValue(factor, out RasterisingFont? scaled))
        {
            scaled = new RasterisingFont(_texture, Scale(_characterWidth, factor), Scale(_lineHeight, factor), Scale(_capBand, factor), Scale(_inkRows, factor),
                _inkColumns is (int left, int right) ? (Scale(left, factor), Scale(right, factor)) : null, false);
            _scaledFonts[factor] = scaled;
        }

        return scaled;
    }

    private static int Scale(int length, float factor) => (int)Math.Round(length * (double)factor, MidpointRounding.AwayFromZero);

    private static TextBand? Scale(TextBand? band, float factor) =>
        band is TextBand value ? new TextBand(Scale(value.Top, factor), Scale(value.Bottom, factor)) : null;
}
