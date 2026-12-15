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

    // Bounds taller than the line box keep the text at their top, as with the line box, so the ink is centred on the line box.
    [Test]
    public void Ink_InBoundsTallerThanTheLineBox_CentresTheInkOnTheLineBox()
    {
        Label label = new(new RasterisingFont(CapBand, InkRows), "›") { VerticalExtent = TextExtent.Ink, Height = Sizing.Fixed(ParentHeight) };

        PaintInstruction text = Run(label, 1f).Instructions.Single();

        Assert.Multiple(() =>
        {
            Assert.That(label.Bounds.Height, Is.EqualTo(ParentHeight));
            Assert.That(text.Area.Y + ((InkRows.Top + InkRows.Bottom) / 2.0), Is.EqualTo(label.Bounds.Y + (RasterisingFont.LineHeight / 2.0)).Within(1));
        });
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
