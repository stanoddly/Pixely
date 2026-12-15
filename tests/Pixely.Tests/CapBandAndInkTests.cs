using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Testing;
using Pixely.Text;

namespace Pixely.Tests;

// SDL_ttf opens and closes fonts on one FreeType library without a lock around closing.
[NonParallelizable]
public sealed class CapBandAndInkTests
{
    private const string BitmapFontPath = "fonts/GohuFont-Medium.ttf";
    private const float BitmapFontSize = 14;
    private const string ScalableFontPath = "fonts/Cantarell-VF.otf";

    // SDL_ttf rounds Cantarell's ascent, descent and height separately at 18 px, so a baseline taken from height minus descent
    // would be a pixel off.
    private const float ScalableFontSize = 18;

    private GpuDevice _gpuDevice = null!;
    private FontSystem _fontSystem = null!;

    [SetUp]
    public void SetUp()
    {
        string fontDirectory = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fonts");
        byte[] bitmapFontData = File.ReadAllBytes(Path.Combine(fontDirectory, "GohuFont-Medium.ttf"));
        byte[] scalableFontData = File.ReadAllBytes(Path.Combine(fontDirectory, "Cantarell-VF.otf"));
        Dictionary<string, ImmutableArray<ContentFile>> files = new()
        {
            ["fonts"] = [new ByteContentFile(BitmapFontPath, bitmapFontData), new ByteContentFile(ScalableFontPath, scalableFontData)]
        };
        Dictionary<string, ImmutableArray<string>> directories = new() { [""] = ["fonts"] };
        DictionaryContentSource contentSource = new(files.ToFrozenDictionary(), directories.ToFrozenDictionary());

        _gpuDevice = StubGpuDevice.Create();
        _fontSystem = FontSystem.Create(new GpuMemorySystem(_gpuDevice), contentSource);
    }

    [TearDown]
    public void TearDown()
    {
        _fontSystem.Dispose();
        _gpuDevice.Dispose();
    }

    // "H" ends flat on the baseline, so its ink ends where the band does, exactly: a tolerance would let a baseline a pixel off through.
    // The top is the font's sCapHeight, which can differ by a pixel from the hinted "H" the renderer draws.
    [TestCase("H", FontRasterizationMode.Solid)]
    [TestCase("H", FontRasterizationMode.Blended)]
    [TestCase("H", FontRasterizationMode.Lcd)]
    [TestCase("H\nH", FontRasterizationMode.Blended)]
    [TestCase("H\n\nH", FontRasterizationMode.Blended)]
    public void MeasureCapBand_ScalableFont_EndsWhereTheInkOfHEnds(string text, FontRasterizationMode mode)
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize, mode);

        AssertBandMatchesInk(font, text, topTolerance: 1);
    }

    [Test]
    public void MeasureCapBand_ScaledFont_IsAtTheScaledSize()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);
        Font scaled = font.GetScaled(1.5f)!;

        Assert.Multiple(() =>
        {
            AssertBandMatchesInk(scaled, "H\nH", topTolerance: 1);
            Assert.That(scaled.MeasureCapBand("H")!.Value.Height, Is.GreaterThan(font.MeasureCapBand("H")!.Value.Height));
        });
    }

    // GohuFont has only bitmaps and an sCapHeight of 0, so it has no cap height, and a top guessed from its "H" would be the top
    // of the glyph's cell rather than of its ink.
    [Test]
    public void MeasureCapBand_BitmapFontWithoutCapHeight_IsNull()
    {
        Font font = _fontSystem.Load(BitmapFontPath, BitmapFontSize);

        Assert.That(font.MeasureCapBand("H"), Is.Null);
    }

    [Test]
    public void MeasureCapBand_Underline_IsTheBandWithoutIt()
    {
        Font plain = _fontSystem.Load(ScalableFontPath, ScalableFontSize);
        Font underlined = _fontSystem.Load(ScalableFontPath, ScalableFontSize, style: FontStyle.Underline);

        Assert.That(underlined.MeasureCapBand("H\nH"), Is.EqualTo(plain.MeasureCapBand("H\nH")));
    }

    // "Ǻ", a ring and an acute over "A", rises above Cantarell's ascent at 18 px, which moves its line down, and the band moves with it.
    [Test]
    public void MeasureCapBand_GlyphAboveTheAscent_FollowsTheLine()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);
        Assert.That(font.Measure("Ǻ").Height, Is.GreaterThan(font.Measure("A").Height), "the test needs a glyph above the ascent");

        TextBand band = font.MeasureCapBand("Ǻ")!.Value;
        ShortRectangle ink = font.CreateTextSprite("Ǻ").InkBounds!.Value;

        Assert.Multiple(() =>
        {
            Assert.That(band.Bottom, Is.EqualTo(ink.Y + ink.Height), "\"Ǻ\" sits on the baseline");
            Assert.That(band.Height, Is.EqualTo(font.MeasureCapBand("A")!.Value.Height));
            Assert.That(band.Bottom, Is.GreaterThan(font.MeasureCapBand("A")!.Value.Bottom));
        });
    }

    [Test]
    public void MeasureCapBand_EmptyText_IsNull()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);

        Assert.That(font.MeasureCapBand(""), Is.Null);
    }

    // SDL_ttf drops a trailing line break rather than starting an empty line.
    [Test]
    public void MeasureCapBand_TrailingLineBreak_IsTheBandWithout()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);

        Assert.That(font.MeasureCapBand("H\n"), Is.EqualTo(font.MeasureCapBand("H")));
    }

    [TestCase(FontRasterizationMode.Solid)]
    [TestCase(FontRasterizationMode.Blended)]
    [TestCase(FontRasterizationMode.Lcd)]
    public void CreateTextSprite_InkBounds_AreInsideTheSprite(FontRasterizationMode mode)
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize, mode);

        TextSpriteAsset sprite = font.CreateTextSprite("H");
        ShortRectangle ink = sprite.InkBounds!.Value;

        Assert.Multiple(() =>
        {
            Assert.That(ink.Y, Is.GreaterThan(0), "the line box reserves room above a capital");
            Assert.That(ink.Y + ink.Height, Is.LessThan(sprite.ImageRegion.Height), "and below the baseline");
            Assert.That(ink.X, Is.GreaterThanOrEqualTo(0));
            Assert.That(ink.X + ink.Width, Is.LessThanOrEqualTo(sprite.ImageRegion.Width));
            Assert.That(ink.Width, Is.GreaterThan(0));
        });
    }

    [Test]
    public void CreateTextSprite_OnlySpaces_HasNoInk()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);

        Assert.That(font.CreateTextSprite("  ").InkBounds, Is.Null);
    }

    [Test]
    public void CreateTextSprite_AssetRebuiltFromTheCache_KeepsTheInkBounds()
    {
        Font font = _fontSystem.Load(ScalableFontPath, ScalableFontSize);
        (WeakReference<TextSpriteAsset> first, ShortRectangle? firstInk) = CreateAndForget(font, "H");

        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        Assert.That(first.TryGetTarget(out _), Is.False, "the cache must rebuild the asset for this test");

        Assert.That(font.CreateTextSprite("H").InkBounds, Is.EqualTo(firstInk).And.Not.Null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<TextSpriteAsset> Sprite, ShortRectangle? Ink) CreateAndForget(Font font, string text)
    {
        TextSpriteAsset sprite = font.CreateTextSprite(text);
        return (new WeakReference<TextSpriteAsset>(sprite), sprite.InkBounds);
    }

    private static void AssertBandMatchesInk(Font font, string text, int topTolerance)
    {
        TextBand band = font.MeasureCapBand(text)!.Value;
        ShortRectangle ink = font.CreateTextSprite(text).InkBounds!.Value;

        Assert.Multiple(() =>
        {
            Assert.That(band.Bottom, Is.EqualTo(ink.Y + ink.Height), "the band ends on the last baseline");
            Assert.That(band.Top, Is.EqualTo((int)ink.Y).Within(topTolerance), "the band starts at the first line's cap height");
        });
    }
}
