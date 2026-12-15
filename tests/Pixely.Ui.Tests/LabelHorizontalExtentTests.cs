using Pixely.Text;

namespace Pixely.Ui.Tests;

/// <summary>
/// A one-character label 8 pixels wide whose ink runs from column 0 to 5, left of the middle of its line box, centred in a parent
/// 30 pixels wide. What matters is that the chosen extent, not the line box, lands on the parent's middle, to within a pixel.
/// </summary>
public class LabelHorizontalExtentTests
{
    private const int ParentWidth = 30;
    private const double ParentMiddle = ParentWidth / 2.0;

    // No gap left of the ink and 3 columns right of it, so the ink runs from column 0 to 5 of an 8 pixel sprite.
    private static readonly (int Left, int Right) InkColumns = (0, 3);
    private const double InkMiddle = 2.5;

    [Test]
    public void LineBox_DrawsAtTheBoundsLeft()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1") { HorizontalAlignment = Alignment.Center };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Width, Is.EqualTo(RasterisingFont.CharacterWidth));
            Assert.That(text.Area.X, Is.EqualTo(label.Bounds.X));
            Assert.That(text.Area.X + InkMiddle, Is.Not.EqualTo(ParentMiddle).Within(1), "the test needs ink off the line box's middle");
        });
    }

    [Test]
    public void Ink_KeepsTheLineBoxWidth_AndCentresTheInk()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1") { HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Width, Is.EqualTo(RasterisingFont.CharacterWidth));
            Assert.That(text.Area.X + InkMiddle, Is.EqualTo(ParentMiddle).Within(1));
        });
    }

    // Measured in the font at twice its size, ink 0 to 10, and drawn one to one in it; or measured and drawn in the font at its own
    // size, stretched to twice it.
    [TestCase(true)]
    [TestCase(false)]
    public void UnderASmoothScale_TheInkComesFromTheFontDrawn(bool scalable)
    {
        Label label = new(new RasterisingFont(scalable: scalable, inkColumns: InkColumns), "1")
        {
            HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink
        };

        PaintInstruction text = Run(label, 2f).Instructions.Single();

        Assert.That(text.Area.X + (InkMiddle * 2), Is.EqualTo(ParentMiddle * 2).Within(1));
    }

    // At 1.5 the scaled font is 12 pixels wide with ink from column 0 to 7, and the bounds run from logical 11 to 19, raster 17 to 29.
    // The 12 raster pixels less the ink's start and end leave 5, so the text is drawn 2.5 pixels in, rounded away from zero to 3.
    [Test]
    public void UnderAFractionalScale_TheShiftIsRoundedOnce()
    {
        Label label = new(new RasterisingFont(scalable: true, inkColumns: InkColumns), "1")
        {
            HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink
        };

        PaintInstruction text = Run(label, 1.5f).Instructions.Single();

        Assert.That(text.Area.X, Is.EqualTo(20));
    }

    // A font that cannot scale is stretched to 12 pixels, with ink from 1.5 to 7.5 for ink columns 1 to 5. The bounds run from raster
    // 17 to 29, so the 12 pixels less the ink's start and end leave 3, and the text is drawn 1.5 pixels in, rounded to 2. Rounding the
    // ink's edges first, to 2 and 8, would leave 2 and draw it 1 pixel in.
    [Test]
    public void UnderAFractionalScale_AStretchedFontsInkIsNotRoundedBeforeTheShift()
    {
        Label label = new(new RasterisingFont(inkColumns: (1, 3)), "1") { HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink };

        PaintInstruction text = Run(label, 1.5f).Instructions.Single();

        Assert.That(text.Area.X, Is.EqualTo(19));
    }

    [Test]
    public void ASpriteWithoutInk_DrawsAtTheBoundsLeft()
    {
        Label label = new(new RasterisingFont(), "1") { HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.That(text.Area.X, Is.EqualTo(label.Bounds.X));
    }

    // A label as wide as the box it is centred in: the ink lands on the box's middle, so the parent's integer centring adds nothing.
    [Test]
    public void Ink_InBoundsWiderThanTheLineBox_CentresTheInkOnTheBounds()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1") { HorizontalExtent = HorizontalTextExtent.Ink, Width = Sizing.Fixed(ParentWidth) };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Width, Is.EqualTo(ParentWidth));
            Assert.That(text.Area.X + InkMiddle, Is.EqualTo(label.Bounds.X + (ParentWidth / 2.0)).Within(1));
        });
    }

    [Test]
    public void Ink_InAParentNarrowerThanTheLineBox_CentresTheInkOnTheBounds()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1") { HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink };

        PaintInstruction text = Run(label, 1f, parentWidth: 6).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Width, Is.EqualTo(6), "the parent clamps the label");
            Assert.That(text.Area.X + InkMiddle, Is.EqualTo(label.Bounds.X + 3.0).Within(1));
        });
    }

    // Padding of 2 on the left and 6 on the right puts the content box's middle 2 pixels left of the bounds' middle.
    [Test]
    public void Ink_WithUnevenPadding_CentresTheInkOnTheContentBox()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1")
        {
            HorizontalAlignment = Alignment.Center, HorizontalExtent = HorizontalTextExtent.Ink, Padding = new Thickness(2, 0, 6, 0)
        };

        PaintInstruction text = Run(label, 1f).Instructions.Single();
        double contentMiddle = label.Bounds.X + 2 + (RasterisingFont.CharacterWidth / 2.0);

        Assert.That(text.Area.X + InkMiddle, Is.EqualTo(contentMiddle).Within(1));
    }

    [Test]
    public void ChangingTheExtent_InvalidatesPaintOnly()
    {
        Label label = new(new RasterisingFont(inkColumns: InkColumns), "1");
        Layout.Run(label, 100, 100);

        label.HorizontalExtent = HorizontalTextExtent.Ink;

        Assert.Multiple(() =>
        {
            Assert.That(label.IsMeasureDirty, Is.False);
            Assert.That(label.IsPaintDirty, Is.True);
        });
    }

    // Laid out just beside the viewport, the label's text is drawn into it, so it is not culled. Ink in the sprite's last 2 columns
    // shifts the text left, and ink in its first 2 shifts it right.
    [TestCase(21, 6, 0)]
    [TestCase(-9, 0, 6)]
    public void ALabelBesideTheClip_WhoseTextReachesIntoIt_IsRasterised(int left, int inkGapLeft, int inkGapRight)
    {
        RasterisingFont font = new(inkColumns: (inkGapLeft, inkGapRight));
        Label label = new(font, "1") { HorizontalExtent = HorizontalTextExtent.Ink, Margin = new Thickness(left, 0, 0, 0) };

        UpdateInViewport(label, 20);

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.X + label.Bounds.Width <= 0 || label.Bounds.X >= 20, Is.True, "the bounds are wholly beside the viewport");
            Assert.That(font.SpriteCount, Is.EqualTo(1));
        });
    }

    // A label 60 pixels wide starting 30 left of the viewport has its ink centred on the viewport's left edge, more than the line
    // box's width from its own left.
    [Test]
    public void AWideLabelStartingLeftOfTheClip_WhoseCentredTextIsInIt_IsRasterised()
    {
        RasterisingFont font = new(inkColumns: InkColumns);
        Label label = new(font, "1") { HorizontalExtent = HorizontalTextExtent.Ink, Width = Sizing.Fixed(60), Margin = new Thickness(-30, 0, 0, 0) };

        UpdateInViewport(label, 20);

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.X, Is.EqualTo(-30));
            Assert.That(font.SpriteCount, Is.EqualTo(1));
        });
    }

    private static void UpdateInViewport(Label label, int viewportWidth)
    {
        UiRoot root = new();
        root.AddLayer(new Row { Children = { label } });
        root.SetTargetSize(new Vector2Int(viewportWidth, 100));
        root.Update();
    }

    private static UiRoot Run(Label label, float smoothScale, int parentWidth = ParentWidth)
    {
        UiRoot root = smoothScale == 1f ? new UiRoot() : new UiRoot(UiScaleMode.Smooth) { Scale = smoothScale };
        // A layer fills the viewport, so the parent is a child of one.
        root.AddLayer(new Column { Children = { new Overlay { Width = Sizing.Fixed(parentWidth), Height = Sizing.Fixed(20), Children = { label } } } });
        root.SetTargetSize(new Vector2Int((int)(100 * smoothScale), (int)(100 * smoothScale)));
        root.Update();
        return root;
    }
}
