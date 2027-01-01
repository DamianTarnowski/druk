# Rules for contributors and coding agents

Druk is a small library that lays out documents and writes them as PDF, in plain C#. State and order of work: `docs/roadmap.md`.

1. **Write from specifications** (ISO 32000, ISO 19005-2, OpenType, RFC 1951, W3C PNG, ITU-T T.81, ISO/IEC 18004). Do not copy or port code from other libraries. If anything ever comes from somewhere else, say so in `NOTICE`.
2. **No `unsafe`, `Unsafe.*` or `MemoryMarshal.GetReference`.** What a document says never causes an exception: the answer is a file or a refusal with a reason. The same holds for damaged fonts and pictures.
3. **Every loop and buffer has a bound.** Fonts and pictures come from users, and many entries of a font may point to one place. The same block may stand in a document any number of times, so work is counted in `Effort`.
4. **The library depends on nothing**, at run time or when built.
5. **The same document gives the same bytes everywhere.** No clock, no randomness, no order of a hash table, no `ZLibStream` for writing (its output differs between systems), no `Math.Round` to a number of places (it differs between .NET 10 and 11; use `Rounding.To`). `tests/Druk.Tests/Files/golden.txt` holds the sums. Change them only on purpose and say why in the commit.
6. **Something new enters only after** programs that owe us nothing agree with it (`eng/judge.py`), it survives broken input, and it is measured. Write the result into the roadmap even when it is bad.
7. The scope is narrow: no HTML, no forms. The core reads no PDF files; `Druk.Pages` opens them, but only to work on whole pages. `Druk.Docx` opens Word files of others only to say their words and to change them as tracked changes; it does not lay them out or turn them into a `Document`. Of SVG only what can be drawn: no filters, no scripts and nothing that moves.
8. No personal data and no photos of real people in the repository. Names in samples are made up.

## Tests

`dotnet run --project tests/Druk.Tests -c Release -f net11.0`, and the same with `net10.0`. GitHub runs both on Windows, Linux and macOS after every push, and checks the packages (`.github/workflows/tests.yml`). It has none of the fonts and files below and none of the judges, so before a release they are run by hand.

After a change that is meant to alter the files: `DRUK_GOLDEN=<full path of golden.txt>` writes the new sums. After one that is meant to alter what others can use: `DRUK_LLMS=<full path of llms.txt>` writes the list of types there anew, and `DRUK_API=<full path of api.txt>` writes the new list. A line that is gone from it breaks somebody's program, so it goes into the changelog.

The judges need Linux with qpdf, veraPDF, Poppler, Mustang and LibreOffice, some Python packages and a folder of fonts, both `.ttf` and `.otf`; the list is at the top of `eng/judge.py`:

1. Unpack [PngSuite](http://www.schaik.com/pngsuite/) into a folder and run `python eng/make_pictures.py folder` to add JPEG files to it.
2. For the drawings, run `python eng/make_drawings.py folder/own` and put more SVG files next to them, for example the folders `masking`, `painting`, `paint-servers`, `shapes` and `structure` of the [resvg tests](https://github.com/linebender/resvg) (Apache-2.0 or MIT). Files that need not agree stand in `known.txt` in the folder or in one below it, each with a tab and the reason.
3. Run the tests with `DRUK_JUDGE=<folder for the output>`, `DRUK_FONTS=<fonts>`, `DRUK_PICTURES=<pictures>`, `DRUK_DRAWINGS=<drawings>`, `DRUK_EMOJI=<emoji-test.txt of Unicode>`, `DRUK_KSEF=<folder>` and `DRUK_XSD=<folder>`. Set the last four for the judge as well. The folder for `DRUK_KSEF` needs the schemas of KSeF (`.xsd`) and files that `python eng/make_ksef.py` makes from them; the examples of the ministry may stand there too. What `DRUK_XSD` needs, and where official schemas are, is at the top of `eng/judge.py`.
4. `python eng/judge.py <folder with the output> <pictures>`. Anything that is missing counts as a mistake. With `--part` in front it judges whatever there is.
5. For `Druk.Pages`, `python eng/judge_pages.py`, with `DRUK_PDFS=<folder of PDF files of others>`; for `Druk.Markdown`, the tests with `DRUK_MARKDOWN=<folder>`. What each needs is at its top.

`eng/make_variable.py`, `eng/make_colour.py` and `eng/make_emoji.py` make the small fonts of the tests and the font in `Druk.Fonts.Emoji`. On a machine that is busy with other things, `DRUK_PATIENCE=10` gives tests that must be quick ten times as long.

Samples: `dotnet run --project samples/Druk.Samples -c Release -f net11.0 -- <folder>`. Look at them after every change in the layout; no test notices that a page is ugly.

Before a package goes out: `dotnet pack` every project in `src` from a commit into an empty folder, then `python eng/check_packages.py <folder>`.

Benchmark: `dotnet run --project bench/Druk.Bench -c Release`. It uses the last versions of QuestPDF and MigraDoc under the MIT licence. Do not raise them: the newer QuestPDF may not be used for a library that competes with it, and the newer MigraDoc is under the AGPL.
