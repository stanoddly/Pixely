using System.Collections.Frozen;
using System.Collections.Immutable;
using Pixely.Content;
using Pixely.Gpu;
using Pixely.Testing;
using Pixely.Text;

namespace Pixely.Ui.Tests;

/// <summary>
/// Labels in Playwrite CZ, whose lowercase letters are short and whose descenders are long, so its ink sits below the middle of its
/// line box, and whose "1" sits right of the middle of its advance. Centred by their ink, they leave equal space on either side of
/// the glyphs, to within a pixel.
/// </summary>
// SDL_ttf opens and closes fonts on one FreeType library without a lock around closing.
[NonParallelizable]
public sealed class LabelInkCentringTests
{
    private const string FontPath = "fonts/PlaywriteCZ-VF.ttf";

    private GpuDevice _gpuDevice = null!;
    private FontSystem _fontSystem = null!;

    [SetUp]
    public void SetUp()
    {
        byte[] fontData = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fonts", "PlaywriteCZ-VF.ttf"));
        Dictionary<string, ImmutableArray<ContentFile>> files = new() { ["fonts"] = [new ByteContentFile(FontPath, fontData)] };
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

    // The two cases of issue 748: a menu item 32 px tall, whose line box of 36 px pushes "y" and "p" past the item's bottom, and a
    // pager arrow in a 24 px button, which sits low in it.
    [TestCase("Vylepšení", 18f, 400f, 32)]
    [TestCase("›", 16f, 300f, 24)]
    public void ALabelCentredByItsInk_LeavesEqualSpaceAboveAndBelowTheGlyphs(string content, float size, float weight, int parentHeight)
    {
        Font font = _fontSystem.Load(FontPath, size, variations: [new FontVariation("wght", weight)]);

        (int lineBoxAbove, int lineBoxBelow) = SpaceAroundInk(font, content, parentHeight, TextExtent.LineBox);
        (int inkAbove, int inkBelow) = SpaceAroundInk(font, content, parentHeight, TextExtent.Ink);

        Assert.Multiple(() =>
        {
            Assert.That(lineBoxAbove - lineBoxBelow, Is.GreaterThan(1), "the test needs ink below the middle of the line box");
            Assert.That(Math.Abs(inkAbove - inkBelow), Is.LessThanOrEqualTo(1));
        });
    }

    // The case of issue 751: a count in a disc 20 px wide.
    [Test]
    public void ALabelCentredHorizontallyByItsInk_LeavesEqualSpaceLeftAndRightOfTheGlyphs()
    {
        Font font = _fontSystem.Load(FontPath, 14f, variations: [new FontVariation("wght", 400f)]);

        (int lineBoxLeft, int lineBoxRight) = SpaceBesideInk(font, "1", 20, HorizontalTextExtent.LineBox);
        (int inkLeft, int inkRight) = SpaceBesideInk(font, "1", 20, HorizontalTextExtent.Ink);

        Assert.Multiple(() =>
        {
            Assert.That(Math.Abs(lineBoxLeft - lineBoxRight), Is.GreaterThan(1), "the test needs ink off the middle of the line box");
            Assert.That(Math.Abs(inkLeft - inkRight), Is.LessThanOrEqualTo(1));
        });
    }

    // The columns between the parent's edges and the label's ink, with the label centred in the parent.
    private static (int Left, int Right) SpaceBesideInk(Font font, string content, int parentWidth, HorizontalTextExtent extent)
    {
        Label label = new(font, content) { HorizontalAlignment = Alignment.Center, HorizontalExtent = extent };
        Overlay parent = new() { Width = Sizing.Fixed(parentWidth), Height = Sizing.Fixed(40), Children = { label } };
        UiRoot root = new();
        // A layer fills the viewport, so the parent is a child of one.
        root.AddLayer(new Column { Children = { parent } });
        root.SetTargetSize(new Vector2Int(100, 100));
        root.Update();

        PaintInstruction text = root.Instructions.Single();
        ShortRectangle ink = font.CreateTextSprite(content).InkBounds!.Value;
        int inkLeft = text.Area.X + ink.X - parent.Bounds.X;
        return (inkLeft, parentWidth - (inkLeft + ink.Width));
    }

    // The rows between the parent's edges and the label's ink, with the label centred in the parent.
    private static (int Above, int Below) SpaceAroundInk(Font font, string content, int parentHeight, TextExtent extent)
    {
        Label label = new(font, content) { VerticalAlignment = Alignment.Center, VerticalExtent = extent };
        Overlay parent = new() { Height = Sizing.Fixed(parentHeight), Width = Sizing.Fixed(100), Children = { label } };
        UiRoot root = new();
        // A layer fills the viewport, so the parent is a child of one.
        root.AddLayer(new Column { Children = { parent } });
        root.SetTargetSize(new Vector2Int(100, 100));
        root.Update();

        PaintInstruction text = root.Instructions.Single();
        ShortRectangle ink = font.CreateTextSprite(content).InkBounds!.Value;
        int inkTop = text.Area.Y + ink.Y - parent.Bounds.Y;
        return (inkTop, parentHeight - (inkTop + ink.Height));
    }
}
