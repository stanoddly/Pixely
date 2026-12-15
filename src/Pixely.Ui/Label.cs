using Pixely.Gpu;
using Pixely.Text;

namespace Pixely.Ui;

/// <summary>Which font of the <see cref="UiStyle"/> a label uses when it was not given one.</summary>
public enum TextRole
{
    Body,
    Title,
    Small
}

/// <summary>
/// A run of text. The rasterised sprite is kept until the content or font changes, so updating a
/// label costs a measure of one element rather than a rebuild of everything around it.
/// </summary>
/// <remarks>
/// Named Label rather than Text so that consumers can use <c>Pixely.Text</c> — which is where
/// <see cref="IFont"/> lives — without the two colliding.
/// </remarks>
public sealed class Label : Element
{
    private string _content;
    private IFont? _font;
    private TextRole _role = TextRole.Body;
    private TextEmphasis _emphasis = TextEmphasis.Normal;
    private TextExtent _verticalExtent = TextExtent.LineBox;
    private HorizontalTextExtent _horizontalExtent = HorizontalTextExtent.LineBox;
    private TextSpriteAsset? _sprite;
    private IFont? _spriteFont;
    private TextBand? _capBand;
    private IFont? _capBandFont;
    private Vector2Int _lineBoxSize;
    private IFont? _measuredFont;

    /// <summary>Takes its font from the root's <see cref="UiStyle"/> according to <see cref="Role"/>.</summary>
    public Label(string content = "")
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
    }

    /// <summary>Uses <paramref name="font"/> regardless of the style.</summary>
    public Label(IFont font, string content = "")
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(content);

        _font = font;
        _content = content;
    }

    protected override int MaxChildCount => 0;

    public string Content
    {
        get => _content;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (_content == value)
            {
                return;
            }

            _content = value;
            _sprite = null;
            _capBandFont = null;
            _measuredFont = null;
            InvalidateMeasure();
        }
    }

    /// <summary>An explicit font, or null to take one from the style.</summary>
    public IFont? Font
    {
        get => _font;
        set
        {
            if (ReferenceEquals(_font, value))
            {
                return;
            }

            _font = value;
            _sprite = null;
            InvalidateMeasure();
        }
    }

    /// <summary>Which style font to use. Ignored when <see cref="Font"/> is set.</summary>
    public TextRole Role
    {
        get => _role;
        set
        {
            if (_role == value)
            {
                return;
            }

            _role = value;
            _sprite = null;
            InvalidateMeasure();
        }
    }

    /// <summary>
    /// Which vertical part of the text the label lays out and aligns: its line box, by default, its cap band, for words side by side,
    /// or its ink, for a label alone in its row. See <see cref="TextExtent"/>.
    /// </summary>
    public TextExtent VerticalExtent
    {
        get => _verticalExtent;
        set => SetMeasureProperty(ref _verticalExtent, value);
    }

    /// <summary>
    /// Which horizontal part of the text the label aligns: its line box, by default, or its ink, for a label alone in its box. Layout
    /// keeps the line box's width either way. See <see cref="HorizontalTextExtent"/>.
    /// </summary>
    public HorizontalTextExtent HorizontalExtent
    {
        get => _horizontalExtent;
        set => SetPaintProperty(ref _horizontalExtent, value);
    }

    /// <summary>
    /// How much this text stands out, resolved against the style. Ignored inside a control that
    /// colours its own content — a <see cref="Button"/> — since what a button's text looks like is
    /// the button's answer to give.
    /// </summary>
    public TextEmphasis Emphasis
    {
        get => _emphasis;
        set => SetPaintProperty(ref _emphasis, value);
    }

    /// <summary>
    /// The colour of the control this label sits in, or the style's plain text colour when it sits
    /// in none. A label has no colour of its own: what text looks like is the theme's to decide,
    /// and which control it belongs to is what selects between the theme's answers.
    /// </summary>
    private SrgbColor ResolvedColor
    {
        get
        {
            IVisualStateSource? source = FindStateSource();

            // Effective enablement rather than the source's own answer: a disabled element between
            // an enabled button and this label leaves that button reporting Normal.
            VisualState state = !IsEffectivelyEnabled ? VisualState.Disabled : source?.VisualState ?? VisualState.Normal;

            if (source != null)
            {
                return source.ContentForeground.Resolve(state);
            }

            return Style.Text.Resolve(_emphasis, state != VisualState.Disabled);
        }
    }

    protected override Vector2Int MeasureContent(Constraints constraints)
    {
        if (_content.Length == 0)
        {
            return default;
        }

        IFont font = ResolveFont();
        float scale = OwnerRoot?.TextScale ?? 1f;
        _lineBoxSize = TextRaster.MeasureLogical(font, _content, scale);
        _measuredFont = font;

        if (_verticalExtent == TextExtent.CapToBaseline && TextRaster.MeasureLogicalCapBandHeight(font, _content, scale) is int capBandHeight)
        {
            return new Vector2Int(_lineBoxSize.X, capBandHeight);
        }

        return _lineBoxSize;
    }

    protected override void PaintContent(PaintContext context)
    {
        if (_content.Length == 0)
        {
            return;
        }

        // The font is resolved every time rather than only on a cache miss, because a style
        // replaced on the root — or a subtree moved to a root with a different one — changes it
        // without anything reaching this label. The walk is an ancestor chain and no allocation.
        IFont font = ResolveFont();

        // Text is rasterised on first paint, so a label scrolled out of view is culled before the
        // sprite exists rather than after the renderer would have dropped the quad. The sprite sits
        // at the content box's origin, or near it, and may overflow it, so the test is against the text's own size.
        if (IsCulled(font, context.CurrentClip))
        {
            return;
        }

        // Rasterised in the font at the paint's scale, so under a smooth scale the glyphs are drawn
        // at the size they are shown at rather than stretched from the logical one.
        TextRaster text = TextRaster.Resolve(context, font);
        TextSpriteAsset sprite = ResolveSprite(text.Font);
        // The text is drawn in the content box, the bounds less the padding, as a child is laid out in it.
        Rectangle box = Padding.Deflate(Bounds);
        int x = context.ToRasterX(box.X);
        int y = context.ToRasterY(box.Y);

        if (_verticalExtent == TextExtent.CapToBaseline)
        {
            // The box was trimmed to the band, so the band's top goes on the content box's top.
            y += text.ToRaster(-(ResolveCapBand(text.Font)?.Top ?? 0));
        }

        // The ink's middle goes on the middle of the content box, whatever its size: a parent smaller than the line box clamps the
        // bounds, and a fixed, growing, percent or stretched size is how a label fills the box it is centred in, such as a count
        // filling its disc.
        if (sprite.InkBounds is ShortRectangle ink)
        {
            // The ink's edges where the sprite is drawn, unrounded: a sprite stretched to a fractional scale puts them between raster
            // pixels, and rounding them before the shift could round the shift a pixel the wrong way.
            double stretchX = text.ToRaster(sprite.Size.X) / (double)sprite.Size.X;
            double stretchY = text.ToRaster(sprite.Size.Y) / (double)sprite.Size.Y;

            if (_horizontalExtent == HorizontalTextExtent.Ink)
            {
                int left = context.ToRasterX(box.X);
                x = left + CentringOffset(context.ToRasterX(box.X + box.Width) - left, ink.X * stretchX, (ink.X + ink.Width) * stretchX);
            }

            if (_verticalExtent == TextExtent.Ink)
            {
                int top = context.ToRasterY(box.Y);
                y = top + CentringOffset(context.ToRasterY(box.Y + box.Height) - top, ink.Y * stretchY, (ink.Y + ink.Height) * stretchY);
            }
        }

        text.Draw(context, sprite, x, y, ResolvedColor);
    }

    // How far from the box's start the sprite is drawn, in raster pixels, so that the ink running from inkStart to inkEnd in the
    // sprite is centred in a box of the given length. Rounded once, half away from zero, so a shift one way rounds as the same shift
    // the other way.
    private static int CentringOffset(int boxLength, double inkStart, double inkEnd)
    {
        return (int)Math.Round((boxLength - inkStart - inkEnd) / 2.0, MidpointRounding.AwayFromZero);
    }

    // Kept per font, so a repaint does not shape the text again.
    private TextBand? ResolveCapBand(IFont font)
    {
        if (!ReferenceEquals(font, _capBandFont))
        {
            _capBand = font.MeasureCapBand(_content);
            _capBandFont = font;
        }

        return _capBand;
    }

    private bool IsCulled(IFont font, Rectangle clip)
    {
        // The font changed underneath the last measure, so the text's size is unknown here.
        if (_measuredFont == null || !ReferenceEquals(font, _measuredFont))
        {
            return false;
        }

        int width = _lineBoxSize.X;
        int height = _lineBoxSize.Y;
        Rectangle box = Padding.Deflate(Bounds);
        Rectangle drawn = new(box.X, box.Y, width, height);

        // Centred by its ink, the sprite starts between half the content box's length less the line box's and half the content box's
        // length from the content box's start, as the ink lies inside the sprite. Trimmed to its cap band, it starts less than its
        // own height above the content box. So the sprite stays within the content box, or the line box when larger, grown by the
        // line box on each side. Grown rather than computed, because the ink is not known before rasterising.
        if (_horizontalExtent == HorizontalTextExtent.Ink)
        {
            drawn = drawn with { X = box.X - width, Width = Math.Max(box.Width, width) + (2 * width) };
        }

        if (_verticalExtent != TextExtent.LineBox)
        {
            drawn = drawn with { Y = box.Y - height, Height = Math.Max(box.Height, height) + (2 * height) };
        }

        Rectangle visible = clip.Intersect(drawn);
        return visible.Width <= 0 || visible.Height <= 0;
    }

    private IVisualStateSource? FindStateSource()
    {
        for (Element? element = Parent; element != null; element = element.Parent)
        {
            if (element is IVisualStateSource source)
            {
                return source;
            }
        }

        return null;
    }

    private TextSpriteAsset ResolveSprite(IFont font)
    {
        if (_sprite == null || !ReferenceEquals(font, _spriteFont))
        {
            _sprite = font.CreateTextSprite(_content);
            _spriteFont = font;
        }

        return _sprite;
    }

    private IFont ResolveFont()
    {
        if (_font != null)
        {
            return _font;
        }

        UiStyle style = Style;

        IFont? font = _role switch
        {
            TextRole.Title => style.Title,
            TextRole.Small => style.Small,
            _ => style.Body
        };

        return font ?? throw new InvalidOperationException(
            $"A {nameof(Label)} without an explicit Font needs a UiStyle with a {_role} font on the UiRoot it belongs to. " +
            "Set UiRoot.Style, or construct the label with a font.");
    }
}
