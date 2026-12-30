"""Makes the files in src/Druk.Hyphenation/Patterns from those of the hyph-utf8 package (https://github.com/hyphenation/tex-hyphen).

    python eng/make_hyphenation.py folder

The folder holds hyph-pl.tex and the others as they are in hyph-utf8/tex/generic/hyph-utf8/patterns/tex. Only those under licences that let anybody pass them
on are taken; the terms, as the files give them, go to LICENSES.txt.
"""
import re
import sys
from pathlib import Path

TARGET = Path(__file__).resolve().parent.parent / "src/Druk.Hyphenation/Patterns"
MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""
TAKEN = ["de-1996", "en-gb", "en-us", "es", "fr", "it", "lt", "nl", "pl", "pt", "sk", "uk"]


def group(text, name):
    """What stands in the braces after a command, one entry in a line."""
    found = re.search(r"\\" + name + r"\{(.*?)\}", text, re.S)
    return found[1].split() if found else []


def main():
    TARGET.mkdir(parents=True, exist_ok=True)
    terms = ["The patterns in this package were made from files of the hyph-utf8 package, https://github.com/hyphenation/tex-hyphen. Comments were taken out and the",
             "patterns put one in a line; nothing else was changed. Where a file offers several licences, the MIT licence was chosen. What follows is what the files say",
             "about themselves.", "", "The text of the MIT licence, for files that only name it:", "", MIT, ""]
    for name in TAKEN:
        lines = (Path(sys.argv[1]) / f"hyph-{name}.tex").read_text("utf-8").splitlines()
        text = "\n".join(re.sub(r"(?<!\\)%.*", "", line) for line in lines)
        patterns, exceptions = group(text, "patterns"), group(text, "hyphenation")
        assert len(patterns) > 300 and all(re.fullmatch(r"[^\s{}\\%]+", one) for one in patterns + exceptions), name
        (TARGET / f"{name}.txt").write_text("\n".join(patterns + ["="] + exceptions) + "\n", "utf-8", newline="\n")
        head = [line[1:].rstrip() for line in lines[:next(i for i, line in enumerate(lines) if not line.startswith("%"))]]
        terms += ["=" * 80, f"{name}.txt", "=" * 80, *head, ""]
        print(name, len(patterns), "patterns", len(exceptions), "exceptions")
    (TARGET / "LICENSES.txt").write_text("\n".join(terms), "utf-8", newline="\n")


main()
