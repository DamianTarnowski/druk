# Druk.Markdown

Reads Markdown into the blocks of a document made with [Druk](https://www.nuget.org/packages/Druk), a library that writes PDF. Made for answers of language models, notes and descriptions that have to end up on paper.

```csharp
using Druk;
using Druk.Fonts;

var report = new Document
{
    Font = Liberation.Sans,
    Gap = 8,
    Body = [new Heading(1, "Weekly summary"), .. Markdown.Read(answer, new() { FirstLevel = 2, Code = new() { Font = Liberation.Mono, Size = 9 } })],
};

if (report.ToPdf(new() { Replacement = new('?') }) is PdfResult.Done pdf) File.WriteAllBytes("summary.pdf", pdf.Bytes);
```

It understands [CommonMark](https://spec.commonmark.org/0.31.2/) and from GitHub tables, lists of things to do, struck-out text and addresses without brackets. The blocks are ordinary blocks of Druk, so you can put others between them, and [Druk.Docx](https://www.nuget.org/packages/Druk.Docx) saves them as a Word file.

- Every text is Markdown, so reading never fails, and text made to be slow is not.
- Nothing is read from a disk or a network. For pictures, give `MarkdownLook.Picture` a function that finds them, and `MarkdownLook.InlinePicture` one for those in the middle of a line; without it their descriptions are printed.
- Links to addresses and to headings of the same text work. Others, such as `javascript:` or paths of files, are only text.
- `Markdown.Read(text, look, out var losses)` tells in sentences with line numbers which links, pictures and cells of tables are not in the document. A model can use them to mend its answer.
- Notes, `[^name]`, stand at the foot of the page they are referred to from. `<!-- pagebreak -->` begins a new page.
- `Markdown.ReadInline(text)` reads a line of its own, such as a cell or a field of a form, in which `2026.` or `#` at the beginning is only text.
- `MarkdownLook.Note` says what `[^name]` is when the text has no such note, for example a link to a source that a model was given.
- `MarkdownLook.Fenced` turns blocks of code with a language of your choice into something else, such as a chart or a QR code.
- `MarkdownLook.Formulas` sets `$x^2$`, `\(x^2\)`, `$$x^2$$` and `\[x^2\]`. With [Druk.Math](https://www.nuget.org/packages/Druk.Math) it is `Formulas = new FormulaOptions { Size = 10.5 }.Read`. Without it a dollar is only a dollar.
- HTML is not understood: its tags are printed as they stand, but for `<br>`, `<sup>`, `<sub>` and comments.
- Models like to write emoji. `Fallback = [Noto.Emoji]` in the document, from [Druk.Fonts.Emoji](https://www.nuget.org/packages/Druk.Fonts.Emoji), prints them in colours. A document with a character that no font has is refused, unless `PdfOptions.Replacement` says what to print instead.
