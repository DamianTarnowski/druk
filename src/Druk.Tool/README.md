# druk

Makes PDF and Word files from Markdown, joins and splits PDF files, and does the same for language models as an [MCP](https://modelcontextprotocol.io) server. No browser, no LaTeX, no network: it is a small program in plain C#, built on [Druk](https://www.nuget.org/packages/Druk).

```
dotnet tool install -g Druk.Tool --prerelease

druk make report.md
druk make offer.md offer.docx --language pl --header "Offer 12/2026"
druk join all.pdf letter.pdf scan.pdf:2-5,8 --stamp paid.pdf
druk info scan.pdf
```

`druk help` lists the settings: paper, typeface (also your own font file, variable ones included), colour, contents, numbered headings, header and footer, letterhead, watermark, PDF/A for archives. A file that is there already is replaced only with `--replace`.

## For language models

With the .NET 10 SDK nothing has to be installed first. Give your client this command, and the folder in which the model may work:

```json
{
  "mcpServers": {
    "druk": { "command": "dnx", "args": ["Druk.Tool", "--prerelease", "--yes", "mcp", "C:/Users/me/Documents/reports"] }
  }
}
```

There are four tools: `make_document`, `join_pdf`, `describe_pdf` and `list_files`. The model reads and writes only files in that folder, replaces one only when it says so, and hears in plain sentences what could not be printed as it wrote it, so it can mend that.

## What the text may have

Markdown as on GitHub: headings, lists, things to do, tables, code, quotes, links, emoji and pictures (PNG, JPEG and SVG files beside the text). Besides:

- Notes at the foot of the page: `[^name]` in the text and `[^name]: what it says` below.
- `<!-- pagebreak -->` begins a new page.
- `H<sub>2</sub>O` and `m<sup>2</sup>`.
- Formulas as in LaTeX: `$E = mc^2$` or `\(E = mc^2\)` in a line, and between `$$` or `\[` and `\]` on lines of their own. A formula that cannot be set is printed as it was written, and the answer says why.
- A block of code with the language `qr` or `barcode` prints its text as a code to scan.
- A block of code with the language `chart` is a chart:

````
```chart
{
  "kind": "bars", "unit": "kg", "description": "Sales rose in June",
  "names": ["May", "June"],
  "series": [{ "name": "Sold", "values": [12, 15.5] }]
}
```
````

`kind` is `bars`, `line`, `area` or `shares`, the parts of a whole. A series may have a `kind` of its own, so a line can run over bars. Also there are `stacked`, `sideways`, `labels` (`key`, `all`, `none`), `highlight` (one of the names), `target` (`{ "name": "Plan", "value": 14 }`) and `height`.

PDF files are made so that they can be read aloud (PDF/UA), as long as every picture is described. The same text gives the same bytes, on every machine.
