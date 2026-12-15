# Fonts

`IFontSystem.Load` opens a TrueType or OpenType font from virtual content at a pixel size:

```csharp
IFontSystem fonts = provider.GetRequiredService<IFontSystem>();
Font body = fonts.Load("fonts/Montserrat-Medium.ttf", 18);
Font link = fonts.Load("fonts/Montserrat-Medium.ttf", 18, style: FontStyle.Underline);
```

`Load` takes these optional settings after the size:

- `rasterizationMode`: `Blended` (antialiased, the default), `Solid` (no antialiasing) or `Lcd` (subpixel).
- `hintingMode`: how FreeType fits glyph outlines to the pixel grid.
- `style`: a combination of `FontStyle` flags.
- `variations`: values for the axes of a variable font, such as its weight. See [Weights and other axes](#weights-and-other-axes).
- `features`: OpenType features, such as tabular figures. See [OpenType features](#opentype-features).
- `letterSpacing`: extra pixels after each character. See [Letter spacing](#letter-spacing).

The font system caches fonts by path, size and all settings. Loading the same combination again returns the same `Font`, and a different style returns a separate `Font`. `Font.Dispose` releases the font, so the next `Load` opens it again. `Font` reports each setting it was loaded with. `Font.Variations` and `Font.Features` come back sorted by tag, with only the last of a repeated tag.

Each combination opens the font file again and keeps its own copy of the file's data. Five weights of one variable font hold five copies of it.

A bitmap font must contain a strike of the requested size. `Load` throws otherwise and lists the sizes the font has.

The settings are per font. A label takes the font it draws with, so a label with tabular figures or wider spacing gets a font loaded with them: `new Label { Font = fonts.Load("fonts/Inter.ttf", 14, letterSpacing: 1) }`.

## Fractional sizes

The size is a `float`, so a size computed from a scale needs no rounding. With a scale of 1.33, `fonts.Load("fonts/Inter.ttf", 11 * 1.33f)` loads Inter at 14.63 px, and its text measures narrower than at 15 px. FreeType keeps a size to 1/64 of a pixel.

A bitmap font has only whole strike sizes, so a fractional size throws, as any size without a strike does. A size must be from 1 to 65535 pixels, or `Load` throws `ArgumentOutOfRangeException`. FreeType would draw a smaller size at 1 px.

## Weights and other axes

A variable font holds a range of weights, widths or other styles in one file. Each range is an axis with a four-letter tag, such as `wght` for weight and `wdth` for width. `variations` sets a value on each axis:

```csharp
Font light = fonts.Load("fonts/Inter-Variable.ttf", 14, variations: [new FontVariation("wght", 200)]);
Font semibold = fonts.Load("fonts/Inter-Variable.ttf", 14, variations: [new FontVariation("wght", 600)]);
Font condensed = fonts.Load("fonts/Inter-Variable.ttf", 14, variations: [new FontVariation("wght", 600), new FontVariation("wdth", 87.5f)]);
```

- Any value within an axis's range works, not only the weights the font names. A value outside the range is clamped to it.
- An axis that `variations` leaves out keeps the font's default.
- An axis the font does not have throws `PixelyException`, and so does a variation for a font without axes, such as a static or bitmap font.

`FontStyle.Bold` is different: SDL_ttf synthesizes it by thickening glyphs. A real weight from a variable font looks better, and both together thicken that weight further.

## OpenType features

OpenType features switch on alternate glyphs or behavior that a font contains. Each feature has a four-letter tag. `features` sets them:

```csharp
Font score = fonts.Load("fonts/Inter.ttf", 14, features: [new FontFeature("tnum")]);
Font code = fonts.Load("fonts/Inter.ttf", 14, features: [new FontFeature("liga", 0), new FontFeature("zero")]);
```

With `tnum`, tabular figures, every digit has the same width. A number that counts up then keeps its width, and a column of numbers aligns: "1111.11" and "8888.88" measure the same. Without it, many fonts use proportional figures, where a 1 is narrower than an 8.

- A value of 1, the default, turns a feature on and 0 turns it off. A value above 1 selects an alternate, as in `new FontFeature("salt", 2)`.
- A feature the font does not have changes nothing.
- A later feature with the same tag wins over an earlier one. The order of different tags does not matter, so lists that differ only in order load the same `Font`. The same holds for variations.
- Kerning is on by default. `new FontFeature("kern", 0)` turns it off.
- Commonly used tags: `tnum` tabular figures, `pnum` proportional figures, `lnum` lining figures, `onum` oldstyle figures, `zero` slashed zero, `liga` standard ligatures, `smcp` small capitals, `ss01` to `ss20` stylistic sets.

## Letter spacing

`letterSpacing` adds pixels after each character, and a negative value moves characters closer:

```csharp
Font tracked = fonts.Load("fonts/Inter.ttf", 11, letterSpacing: 0.5f);
Font tight = fonts.Load("fonts/Inter.ttf", 24, letterSpacing: -0.5f);
```

The spacing follows every character, the last one too. With 2 px, "Hello" measures 10 px wider. A letter with its combining accents counts as one character, so the accents stay over it. A ligature such as "ffi" counts as one too; `new FontFeature("liga", 0)` turns standard ligatures off. The spacing can be a fraction of a pixel. A tracking given in em, as in a design tool, is the em value times the size: -0.02 em at 24 px is -0.48 px. The spacing must be from -32768 to 32767 pixels, or `Load` throws `ArgumentOutOfRangeException`.

## Tags

A tag in `FontVariation` or `FontFeature` must be four ASCII letters or digits, or `Load` throws `ArgumentException`. A variation value must be finite and a feature value must not be negative. The OpenType specification lists the registered [feature tags](https://learn.microsoft.com/typography/opentype/spec/featuretags) and [axis tags](https://learn.microsoft.com/typography/opentype/spec/dvaraxisreg). A font's own axes and features are listed by tools such as `hb-info` or FontDrop.

## Scaled fonts

`Font.GetScaled(factor)` returns the same font at `factor` times its size, which a UI that scales smoothly draws its text in (see [ui.md](ui.md), Scale modes):

```csharp
Font body = fonts.Load("fonts/Montserrat-Medium.ttf", 16);
Font large = body.GetScaled(1.5f)!;
```

- The scaled font rasterises at 24 px here, and its `Measure` and `CreateTextSprite` are in pixels of that size. A fractional size is kept, so 16 px at 1.33 rasterises at 21.28 px. `Size` stays 16, and `Scale` is 1.5.
- It shares the loaded font's data and settings, through `TTF_CopyFont`. It keeps the variations and features.
- Its letter spacing is the loaded font's times the scale, so 1 px at a scale of 2 is 2 px of the scaled font. The result is clamped to -32768 to 32767 pixels. `LetterSpacing` still reports the loaded font's value.
- FreeType keeps a size in 64ths of a pixel, so the size is rounded to one. The font system caches the scaled font per size: two factors that land on the same 64th return the same `Font`, whose `Scale` is the rounded one.
- Scaling a scaled font multiplies its rounded `Scale` by the factor. So 16 px at 1.1 and then at 2 lands on 35.1875 px, one 64th away from 16 px at 2.2, which is 35.203125 px, and gives another `Font`. A factor that lands on the loaded size returns the loaded font.
- It is released with the loaded font. Disposing it releases only it, and the next `GetScaled` to its size scales again. Until then it stays loaded, so a zoom through many sizes keeps a FreeType face for each size it passed.
- A bitmap font returns null, because it comes only in its strike sizes.
- The factor must be finite and above 0, and the scaled size must be at most 65535 pixels, as a loaded size must. A scaled size below 1 pixel is 1 pixel, as FreeType draws it, so its `Scale` is `1 / Size`.
- `GetScaled` on a released loaded font, or on a font scaled from it, throws `ObjectDisposedException`.

`IFont.GetScaled` returns null unless an implementation overrides it, so a font of an application's own that does not scale is stretched by the UI rather than refused. A font system reaches the same through the internal `IFontSystem.GetScaled`, which only Pixely's font systems implement, because only Pixely creates a `Font`.

## Styles

`FontStyle` is a flags enum, so styles combine: `FontStyle.Bold | FontStyle.Underline`.

- `Underline` and `Strikethrough` draw a line across the text. A scalable font provides the underline's position and the thickness of both lines in its metrics. The strikethrough always sits at half the font's height. A bitmap font has no such metrics, so both lines are 1 px thick and the underline starts 1 px above half the font's descent below the baseline.
- `Bold` and `Italic` are synthesized by SDL_ttf. Bold thickens each glyph and widens it by a tenth of the font size, rounded down to whole pixels. Italic slants the glyph outline. A real bold or italic font file looks better when one exists, and so does a weight of a variable font.
- Italic has no effect on a bitmap font, because SDL_ttf slants only outline glyphs.
- SDL_ttf does not synthesize `Bold` or `Italic` when the font file is already bold or italic. `Font.Style` still reports the style passed to `Load`.

`Font.Measure` accounts for the style. Bold text measures wider, and underlined or struck-through text measures taller when the line would fall below the font's normal height. The sprite from `Font.CreateTextSprite` has the measured size.

## Line box, cap band and ink

Text has three vertical extents. Measured with Pixely for Playwrite CZ at 18 px and wght 400, in pixels from the top of the line box, with each one's middle in brackets:

| Text | Line box | Cap band | Ink |
|---|---|---|---|
| "Save" | 0 to 35 (17.5) | 8 to 26 (17) | 8 to 27 (17.5) |
| "Vylepšení" | 0 to 36 (18) | 8 to 26 (17) | 7 to 36 (21.5) |

- The line box is what `Measure` returns and the sprite of `CreateTextSprite` covers: each line's ascent and descent, as the font reserves them. Its height is that of the whole text measured as one line, or the font's line spacing when that is larger, plus the line spacing for each further line. So a glyph above the ascent or below the descent, on any line, makes the box taller. "Vylepšení" is 36 px tall, because its descender reaches 1 px below the descent.
- The cap band runs from the first line's cap height, the top of its capital letters, to the last line's baseline. `IFont.MeasureCapBand` returns it as a `TextBand`, in pixels from the top of the line box, without rasterising. It is the band CSS keeps with `text-box-edge: cap alphabetic`.
- The ink is the pixels the text draws. `TextSpriteAsset.InkBounds` holds them, relative to the sprite's top left corner, and is null when the text draws nothing, such as only spaces.

Playwrite's capitals sit in the middle of its line box, so "Save" is centred whichever extent a label uses. Its lowercase letters are short and its descenders long, so "Vylepšení" centred by its line box looks 3.5 px low. The cap band does not change that, because it centres the capitals. A `Label` can centre its ink instead, see `Label.VerticalExtent` in ui.md. Across, a glyph's ink can sit off-centre in its advance, as Playwrite CZ's "1" does, and `Label.HorizontalExtent` keeps the measured width in layout and, when painting, centres the ink across the label's content box.

- The cap height is the font's OpenType `OS/2` `sCapHeight` at its size, as CSS Inline Layout 3 defines it, so it is the same for every text in the font, and a feature such as `c2sc` does not change it. It can differ by 1 px from the hinted "H" the renderer draws.
- CSS defines the cap height for Latin, Cyrillic and Greek, the scripts with capitals. A font for another script can set `sCapHeight` too: Noto Sans Arabic sets 714 units of 1000, so Arabic text in it gets a band measured from Latin capitals. So the band suits text in those three scripts, and the ink suits any script.
- `MeasureCapBand` returns null for a font without that value, or one that cannot scale, such as a bitmap font. Pixely does not guess one from an "H" or the ascent: a bitmap font's "H" reaches to the top of its glyph cell, and a font for another script may have no "H" at all.
- It also returns null for empty text, and for an `IFont` of an application's own that does not override it.
- A glyph above the ascent, such as "Ǻ" in Cantarell at 18 px, moves its line down by the overflow, and the band moves with it.

## Where the settings come from

Stock SDL_ttf has no API for variations, features or letter spacing, nor for the cap band. XDL, the patched SDL that Pixely is built on, adds `XDL_SetFontVariations`, `XDL_SetFontFeatures` and `XDL_SetFontCharSpacing` to SDL_ttf, and Pixely calls them once when it loads a font. It also adds `XDL_GetStringCapBandWrapped`, which `MeasureCapBand` calls, because SDL_ttf reports neither the cap height nor where it draws each line's baseline. A scaled font takes them through `TTF_CopyFont`, and Pixely sets its letter spacing again for the scale. They work wherever Pixely runs, the browser included.
