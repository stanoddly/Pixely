namespace Pixely.Ui;

/// <summary>Which horizontal part of its text a <see cref="Label"/> aligns.</summary>
public enum HorizontalTextExtent
{
    /// <summary>
    /// The line box: the width the text is measured at, from its first advance or ink to its last. The text is drawn at the left of
    /// the label's content box: its bounds less its padding.
    /// </summary>
    LineBox,

    /// <summary>
    /// The pixels the text draws. The label keeps the line box's width in layout, because the ink is known only once the text is
    /// rasterised, and draws the text shifted so that the middle of its ink lands on the middle of the label's content box, whatever
    /// its width. For a label alone in its box, such as a count in a disc or an icon glyph in a square button, whose ink sits off
    /// centre in its advance. Not for text in a row with other text, whose spacing depends on the advances.
    /// </summary>
    Ink
}
