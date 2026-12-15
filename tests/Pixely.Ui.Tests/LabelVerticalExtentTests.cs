using Pixely.Text;

namespace Pixely.Ui.Tests;

/// <summary>
/// A label in a font whose capitals and ink sit below the middle of its 10 pixel line box, centred in a parent 30 pixels tall.
/// What matters is that the chosen extent, not the line box, lands on the parent's middle, to within a pixel.
/// </summary>
public class LabelVerticalExtentTests
{
    private const int ParentHeight = 30;
    private const double ParentMiddle = ParentHeight / 2.0;

    // The capitals run from row 3 to the baseline above row 8, and a symbol's ink from row 4 to row 9.
    private static readonly TextBand CapBand = new(3, 8);
    private static readonly TextBand InkRows = new(4, 9);

    [Test]
    public void LineBox_LaysOutAndDrawsTheLineBox()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab") { VerticalAlignment = Alignment.Center };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(RasterisingFont.LineHeight));
            Assert.That(text.Area.Y, Is.EqualTo(label.Bounds.Y));
        });
    }

    [Test]
    public void CapToBaseline_TrimsTheBoxToTheBand_AndCentresTheBand()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab") { VerticalAlignment = Alignment.Center, VerticalExtent = TextExtent.CapToBaseline };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(CapBand.Height));
            Assert.That(text.Area.Y, Is.EqualTo(label.Bounds.Y - CapBand.Top), "the band's top on the bounds' top");
            Assert.That(text.Area.Y + ((CapBand.Top + CapBand.Bottom) / 2.0), Is.EqualTo(ParentMiddle).Within(1));
        });
    }

    [Test]
    public void Ink_KeepsTheLineBox_AndCentresTheInk()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "›") { VerticalAlignment = Alignment.Center, VerticalExtent = TextExtent.Ink };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(RasterisingFont.LineHeight));
            Assert.That(text.Area.Y + ((InkRows.Top + InkRows.Bottom) / 2.0), Is.EqualTo(ParentMiddle).Within(1));
        });
    }

    // Measured in the font at twice its size, band 6 to 16, and drawn one to one in it.
    [TestCase(TextExtent.CapToBaseline, 3, 8)]
    [TestCase(TextExtent.Ink, 4, 9)]
    public void UnderASmoothScale_TheExtentComesFromTheScaledFont(TextExtent extent, int top, int bottom)
    {
        Label label = new(new RasterisingFont(CapBand, InkRows, scalable: true), "Ab") { VerticalAlignment = Alignment.Center, VerticalExtent = extent };

        PaintInstruction text = Run(label, 2f).Instructions.Single();

        Assert.That(text.Area.Y + (top + bottom), Is.EqualTo(ParentMiddle * 2).Within(1));
    }

    // Measured and drawn in the font at its own size, stretched to twice it.
    [TestCase(TextExtent.CapToBaseline, 3, 8)]
    [TestCase(TextExtent.Ink, 4, 9)]
    public void UnderASmoothScale_AFontThatCannotScale_UsesItsOwnExtent(TextExtent extent, int top, int bottom)
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab") { VerticalAlignment = Alignment.Center, VerticalExtent = extent };

        PaintInstruction text = Run(label, 2f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(text.Area.Height, Is.EqualTo(RasterisingFont.LineHeight * 2), "stretched");
            Assert.That(text.Area.Y + (top + bottom), Is.EqualTo(ParentMiddle * 2).Within(1));
        });
    }

    // A font that cannot scale is stretched to 15 pixels, with ink rows 4 to 9 from 6 to 13.5. The bounds run from raster 15 to 30,
    // so the 15 pixels less the ink's top and bottom leave -4.5, and the text is drawn 2.25 pixels up, rounded to 2. Rounding the
    // ink's edges first, to 6 and 14, would leave -5 and draw it 3 pixels up.
    [Test]
    public void UnderAFractionalScale_AStretchedFontsInkIsNotRoundedBeforeTheShift()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab") { VerticalAlignment = Alignment.Center, VerticalExtent = TextExtent.Ink };

        PaintInstruction text = Run(label, 1.5f).Instructions.Single();

        Assert.That(text.Area.Y, Is.EqualTo(13));
    }

    [TestCase(TextExtent.CapToBaseline)]
    [TestCase(TextExtent.Ink)]
    public void AFontThatCannotTell_LaysOutAndDrawsTheLineBox(TextExtent extent)
    {
        Label label = new(new RasterisingFont(), "Ab") { VerticalAlignment = Alignment.Center, VerticalExtent = extent };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(RasterisingFont.LineHeight));
            Assert.That(text.Area.Y, Is.EqualTo(label.Bounds.Y));
        });
    }

    [Test]
    public void ChangingTheExtent_InvalidatesMeasure()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab");
        Layout.Run(label, 100, 100);

        label.VerticalExtent = TextExtent.CapToBaseline;

        Assert.That(label.IsMeasureDirty, Is.True);
    }

    // A label as tall as the box it is centred in: the ink lands on the box's middle, so the parent's integer centring adds nothing.
    [Test]
    public void Ink_InBoundsTallerThanTheLineBox_CentresTheInkOnTheBounds()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "›") { VerticalExtent = TextExtent.Ink, Height = Sizing.Fixed(ParentHeight) };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(ParentHeight));
            Assert.That(text.Area.Y + ((InkRows.Top + InkRows.Bottom) / 2.0), Is.EqualTo(label.Bounds.Y + (ParentHeight / 2.0)).Within(1));
        });
    }

    // Padding of 2 on top and 6 below puts the content box's middle 2 pixels above the bounds' middle.
    [Test]
    public void Ink_WithUnevenPadding_CentresTheInkOnTheContentBox()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "›")
        {
            VerticalAlignment = Alignment.Center, VerticalExtent = TextExtent.Ink, Padding = new Thickness(0, 2, 0, 6)
        };

        PaintInstruction text = Run(label, 1f).Instructions.Single();
        double contentMiddle = label.Bounds.Y + 2 + (RasterisingFont.LineHeight / 2.0);

        Assert.That(text.Area.Y + ((InkRows.Top + InkRows.Bottom) / 2.0), Is.EqualTo(contentMiddle).Within(1));
    }

    // A glyph above the ascent moves its line, and so the band, down: the label must not keep the old text's band.
    [Test]
    public void ChangingTheContent_TakesTheNewTextsBand()
    {
        TextBand lowered = new(5, 11);
        Label label = new(new RasterisingFont(CapBand, InkRows) { CapBandsByText = new Dictionary<string, TextBand> { ["Ǻ"] = lowered } }, "A")
        {
            VerticalAlignment = Alignment.Center, VerticalExtent = TextExtent.CapToBaseline
        };
        UiRoot root = Run(label, 1f);

        label.Content = "Ǻ";
        root.Update();
        PaintInstruction text = root.Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(lowered.Height));
            Assert.That(text.Area.Y, Is.EqualTo(label.Bounds.Y - lowered.Top));
        });
    }

    // Laid out just below the viewport, the label's text is drawn up into it, so it is not culled.
    [TestCase(TextExtent.CapToBaseline)]
    [TestCase(TextExtent.Ink)]
    public void ALabelBelowTheClip_WhoseTextReachesIntoIt_IsRasterised(TextExtent extent)
    {
        RasterisingFont font = new(CapBand, InkRows);
        Label label = new(font, "Ab") { VerticalExtent = extent, Margin = new Thickness(0, 21, 0, 0) };
        UiRoot root = new();
        root.AddLayer(new Column { Children = { label } });
        root.SetTargetSize(new Vector2Int(100, 20));

        root.Update();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Y, Is.EqualTo(21), "the bounds are wholly below the viewport");
            Assert.That(font.SpriteCount, Is.EqualTo(1));
        });
    }

    // The text is drawn in the content box, as a child is laid out in it: padding of 3 on the left and 2 on top move the line box,
    // and the cap band's top, by as much.
    [TestCase(TextExtent.LineBox, 0)]
    [TestCase(TextExtent.CapToBaseline, 3)]
    public void WithPadding_TheTextIsDrawnInTheContentBox(TextExtent extent, int bandTop)
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "Ab") { VerticalExtent = extent, Padding = new Thickness(3, 2, 0, 0) };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(text.Area.X, Is.EqualTo(label.Bounds.X + 3));
            Assert.That(text.Area.Y, Is.EqualTo(label.Bounds.Y + 2 - bandTop));
        });
    }

    // A label 60 pixels tall starting 30 above the viewport has its ink centred on the viewport's top edge, more than twice the line
    // box's height below its own top.
    [Test]
    public void ATallLabelStartingAboveTheClip_WhoseCentredTextIsInIt_IsRasterised()
    {
        RasterisingFont font = new(CapBand, InkRows);
        Label label = new(font, "Ab") { VerticalExtent = TextExtent.Ink, Height = Sizing.Fixed(60), Margin = new Thickness(0, -30, 0, 0) };
        UiRoot root = new();
        root.AddLayer(new Column { Children = { label } });
        root.SetTargetSize(new Vector2Int(100, 20));

        root.Update();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Y, Is.EqualTo(-30));
            Assert.That(font.SpriteCount, Is.EqualTo(1));
        });
    }

    private static UiRoot Run(Label label, float smoothScale)
    {
        UiRoot root = smoothScale == 1f ? new UiRoot() : new UiRoot(UiScaleMode.Smooth) { Scale = smoothScale };
        // A layer fills the viewport, so the parent is a child of one.
        root.AddLayer(new Column { Children = { new Overlay { Height = Sizing.Fixed(ParentHeight), Width = Sizing.Fixed(100), Children = { label } } } });
        root.SetTargetSize(new Vector2Int((int)(100 * smoothScale), (int)(100 * smoothScale)));
        root.Update();
        return root;
    }
}
