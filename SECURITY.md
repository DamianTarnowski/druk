# Security

Druk prints what strangers write, and reads their fonts, pictures, drawings, PDF files, invoices and the answers of language models. Input that breaks it is a security bug. Please report privately, not in a public issue: open the **Security** tab of this repository and choose **Report a vulnerability**. If you can, attach the file or a short program.

These count, in every package:

- an exception caused by what stands in a text or a file, where the answer should be a file or a refusal: from `ToPdf`, `ToDocx`, `ToSvg`, `ToImages`, `ToThumbnail` and `ToMarkdown`, from `Font.TryLoad`, `Picture.TryLoad`, `Drawing.TryLoadSvg` and `Formula.TryRead`, from `Markdown.Read`, `PdfPages.Open`, `Bundle.ToPdf`, `WordFile.Open` and `Revise`, `WordJson.Read`, `KsefFile.Read`, `XsdSchemas.Read` and `XsdSchemas.Open`, `DocumentJson.Read` and `PdfSigner.Sign`, and from `Load` and `Read` beside a `Try…` any exception but the one they document,
- a hang, or time and memory out of proportion to the size of the document and its files,
- a text or an address that changes the structure of the file that is written, be it PDF, Word, SVG, XML or Markdown,
- a file that makes Druk open another file or an address in the network,
- anything in the file that the document did not ask for, such as metadata of a picture.

And in some of them:

- `Druk.Pages`: a script of a file that still stands in the pages made from it, or something left out that is not in `Lost`.
- `Druk.Ksef`: a value of the invoice that is neither on the pages nor in `Unshown`, and a QR code that belongs to another file.
- `Druk.Xsd`: a value of the file that is neither on the pages nor in `Unshown`.
- `Druk.Docx`: something in a Word file of others that `Revise` changed and did not mark as a change, or a difference of words that `ChangesTo` passes over without a notice.
- `Druk.Signing`: a signature that does not cover the whole file as it is then, or that breaks an earlier one.
- `Druk.Tool`: with `druk mcp`, a file outside the folder that is read, written or listed, also by way of a link, and a file replaced without being told to.
- `Druk.Preview`: a page of another site or another computer that can see the document. The preview is for whoever writes the template. It listens on this computer only, and has no place in a program that others use.

These are not bugs:

- Text from strangers may hold instructions meant for a language model. `ToMarkdown` and the pictures of pages give back what the document says and cannot tell what it is for.
- `Druk.AI` checks whether an answer can be printed, not whether it is true.
- `Document.Origin` says that an AI had a part in a document. Whoever wants to can take that out of the file.
- `Druk.Signing` does not check the signatures that a file has already.
- `Druk.Ksef` shows what the file says. Whether KSeF knows the invoice is what its QR code is for.
- `Druk.Xsd` neither validates a file nor verifies its signature, and says so on the page. The names in `XsdResult.Done.Files` are those of whoever made the XML.

Fixes go into the newest version only.
