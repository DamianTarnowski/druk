# Druk.Hyphenation

Divides words at the ends of lines in documents made with [Druk](https://www.nuget.org/packages/Druk), a library that writes PDF. Narrow columns and justified text look much better with it.

```csharp
using Druk;
using Druk.Fonts;

var letter = new Document
{
    Font = Liberation.Serif,
    Language = "pl",
    Style = new() { Hyphenation = Hyphenations.Polish },
    Body = [new Paragraph("…") { Align = Align.Justify }],
};
```

There are patterns for Polish, British and American English, German, French, Spanish, Italian, Portuguese, Dutch, Slovak, Ukrainian and Lithuanian. `Hyphenations.For("pl-PL")` finds one by the name of the language. For others, give patterns in the format of TeX to `Hyphenation.Load`.

A single name or product stays whole with `new Text("…", new() { Unbroken = true })`. Text with soft hyphens (U+00AD) of its own is divided only there.

The patterns come from the [hyph-utf8](https://github.com/hyphenation/tex-hyphen) project and are under the MIT licence, those for Portuguese under BSD-3-Clause and those for American English under a short permissive one. The terms and the authors are in the package in `LICENSES.txt`.
