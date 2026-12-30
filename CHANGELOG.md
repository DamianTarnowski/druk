# Changelog

## 0.1.0-preview.2 (2026-12-30)

- A table with a header and no rows no longer throws an exception when it ends just where the page does and empty room follows.
- A frame with a `MinHeight` takes the same room whether it has a background or not. Before, the part of it that went to the next page was left out when nobody could see it, and what followed stood too high.

## 0.1.0-preview.1 (2026-12-30)

First package.

- Text broken into lines for a whole paragraph, justified text, fallback fonts, line rules for Polish, Czech and Slovak.
- Columns, rows, frames, lists, tables with repeated headers, page headers and footers, watermarks, bookmarks and links.
- JPEG, PNG and raw pixels, colour profiles, QR codes of every size.
- PDF 1.7, PDF/A-2b, 2u, 3b and 3u; attached files; invoices with their data as XML (Factur-X, ZUGFeRD 2).
- The same document gives the same bytes on every machine.
- No dependencies, no native libraries, no `unsafe`. .NET 10 and 11, trimming and NativeAOT.
- `Druk.Fonts.Liberation`: the Liberation fonts as a separate package.
