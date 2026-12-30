# Druk.Fonts.Liberation

Liberation Sans, Serif and Mono for [Druk](https://www.nuget.org/packages/Druk), a library that writes PDF. They take the same room as Arial, Times New Roman and Courier New.

```csharp
using Druk;
using Druk.Fonts;

var letter = new Document { Font = Liberation.Serif, Body = ["Dear Sir or Madam,"] };
```

The fonts are version 2.1.5, unmodified, under the SIL Open Font License 1.1, which is in the package as `OFL.txt`.
