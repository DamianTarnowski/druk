# Druk.Fonts.Emoji

Emoji in colours for [Druk](https://www.nuget.org/packages/Druk), a library that writes PDF.

```csharp
using Druk;
using Druk.Fonts;

var note = new Document { Font = Liberation.Sans, Fallback = [Noto.Emoji], Body = ["Shipped 🚀 to 🇵🇱 and 🇺🇦 👩🏽‍🔧"] };
```

They are drawings, sharp at any size, and can still be found, copied and read aloud as characters. A picture that is used many times is in the file once.

The package adds some 5 MB to a program. Any other font with the tables `COLR` and `CPAL` works in the same way through `Font.Load`; fonts whose emoji are photographs of a kind (`CBDT`, `sbix`) or SVG do not.

The font is Noto Color Emoji 2.055 under the SIL Open Font License 1.1, which is in the package as `OFL.txt`. `eng/make_emoji.py` left out its second copy of the pictures (the table `SVG`), the names of glyphs, and nothing else.
