# druk

Makes PDF and Word files and pictures of pages from Markdown, joins and splits PDF files, and does the same for language models as an [MCP](https://modelcontextprotocol.io) server. No browser, no LaTeX, no network: it is a small program in plain C#, built on [Druk](https://www.nuget.org/packages/Druk).

```
dotnet tool install -g Druk.Tool

druk make report.md
druk make offer.md offer.docx --language pl --header "Offer 12/2026"
druk make report.md report.png --width 1600
druk join all.pdf letter.pdf scan.pdf:2-5,8 --stamp paid.pdf
druk info scan.pdf
druk make contract-2.md changes.docx --since contract-1.md
druk compare sent.docx came-back.docx changes.docx
druk join enclosures.pdf contract.pdf invoice.pdf scan.pdf --contents --title "Enclosures" --max-size 10
```

`druk help` lists the settings: paper, typeface (also your own font file, variable ones included), colour, contents, numbered headings, header and footer, letterhead, watermark, PDF/A for archives. A document of several pages becomes `report-1.png`, `report-2.png` and so on. `druk join` replaces a file that is there already only with `--replace`.

`--since` compares two versions of a text. What is new and what is gone is marked, in a Word file as tracked changes that somebody accepts or rejects, and the program lists it. `--contents` makes a bundle for a court, an office or an auditor: a list of the files with links, a label on every page such as "Enclosure 3, page 2 of 5", and with `--max-size` several files that are no larger than the place where they are sent allows. `--language pl` gives it Polish words.

`druk compare` does the same with two Word files, whoever made them: the older one comes out with the words that differ as tracked changes, and the rest of it stays byte by byte. What differs and cannot be a change, such as a new table or another picture, is listed. `druk read contract.docx` shows the text of a Word file with a number before every paragraph, `druk read contract.docx --markdown` all of it as Markdown with the changes and comments in it, and `druk revise contract.docx edits.json new.docx --author "A. Lawyer"` puts changes and comments in; the schema of `edits.json` is `WordJson.Schema` in [Druk.AI](https://www.nuget.org/packages/Druk.AI).

## For language models

<!-- mcp-name: io.github.DamianTarnowski/druk -->

With the .NET 10 SDK nothing has to be installed first. Give your client this command, and the folder in which the model may work:

```json
{
  "mcpServers": {
    "druk": { "command": "dnx", "args": ["Druk.Tool", "--yes", "mcp", "C:/Users/me/Documents/reports"] }
  }
}
```

There are seven tools: `make_document`, `join_pdf`, `describe_pdf`, `read_docx`, `revise_docx`, `compare_docx` and `list_files`. The model reads and writes only files in that folder, replaces one only when it says so, and hears in plain sentences what could not be printed as it wrote it, so it can mend that.

A model that changed a text shows with `since` what it changed, and `join_pdf` with `contents` puts together the enclosures of a letter. With `read_docx` and `revise_docx` it goes through a contract that somebody else has written: every change is a tracked change, with a comment if there is something to say, and people decide in Word.

A model that writes a document can also look at it: with `look`, such as `1` or `2-4`, `make_document` answers with pictures of those pages, with or without writing a file. At most four come at once, 1000 pixels wide or 1500 high, so they do not crowd out the conversation. The client has to show models the pictures that tools give.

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
