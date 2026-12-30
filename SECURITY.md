# Security

Druk reads fonts and pictures from strangers and prints text from strangers, so input that breaks it is a security bug. Please report privately, not in a public issue: open the **Security** tab of this repository and choose **Report a vulnerability**. If you can, attach the file or a short program.

These count:

- an exception from `Font.TryLoad`, `Picture.TryLoad` or `Document.ToPdf` caused by the content of a font, a picture or a text, or any exception other than `InvalidDataException` from `Font.Load` and `Picture.Load`,
- a hang, or time and memory out of proportion to the size of the document and its files,
- a text or an address that changes the structure of the PDF file,
- anything in the file that the document did not ask for, such as metadata of a picture.

Fixes go into the newest version only.
