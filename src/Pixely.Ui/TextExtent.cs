namespace Pixely.Ui;

/// <summary>Which vertical part of its text a <see cref="Label"/> lays out and aligns.</summary>
public enum TextExtent
{
    /// <summary>The line box: each line's ascent and descent, as the font reserves it. Glyphs stay inside it.</summary>
    LineBox,

    /// <summary>
    /// From the first line's cap height, the top of its capital letters, to the last line's baseline, as CSS
    /// <c>text-box-trim</c> with <c>text-box-edge: cap alphabetic</c>. The label's box is trimmed to it, so a label centred in a
    /// button centres its capitals, and neighbouring labels in one font keep their baselines in line. Accents, ascenders and
    /// descenders reach outside the box. For words in Latin, Cyrillic or Greek, whose capitals the font's cap height measures.
    /// </summary>
    CapToBaseline,

    /// <summary>
    /// The pixels the text draws. The label keeps its line box in layout, because the ink is known only once the text is
    /// rasterised, and draws the text shifted so that the middle of its ink lands on the middle of the line box, or of the bounds
    /// when a parent shorter than the line box clamps them. For a label alone in its row, such as a menu item or a pager arrow
    /// "›", which shares no baseline with its neighbours, and for text in any script.
    /// </summary>
    Ink
}
