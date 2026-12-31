"""Makes src/Druk.Math/Fonts/DrukMath.otf from STIX Two Math.

    python eng/make_math.py STIXTwoMath-Regular.otf

The source is fonts/static_otf/STIXTwoMath-Regular.otf of https://github.com/stipub/stixfonts at the tag v2.13b171. Formulas need its letters, signs and the table MATH.
Hints, phonetic letters, small capitals and most of its other shapes of letters stay out: 840 KB become 440. The outlines and the measures of what is left are
not changed. A changed font should not pass for the original, so it has a name of its own.
"""
import sys
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont

OUT = Path(__file__).resolve().parent.parent / "src" / "Druk.Math" / "Fonts" / "DrukMath.otf"
WANTED = [(0x20, 0x17F), (0x218, 0x21B), (0x237, 0x237), (0x2C6, 0x2DD), (0x300, 0x338), (0x370, 0x3FF), (0x400, 0x45F), (0x490, 0x491), (0x2010, 0x2064), (0x20A0, 0x20BF),
          (0x20D0, 0x20F0), (0x2100, 0x214F), (0x2190, 0x21FF), (0x2200, 0x22FF), (0x2300, 0x2323), (0x239B, 0x23B9), (0x23DC, 0x23E1), (0x25A0, 0x25FF), (0x2605, 0x2606), (0x2660, 0x266F),
          (0x2713, 0x2713), (0x27C0, 0x27FF), (0x2900, 0x297F), (0x2980, 0x29FF), (0x2A00, 0x2AFF), (0x1D400, 0x1D7FF)]

font = TTFont(sys.argv[1], recalcTimestamp=False)
about = font["name"].getDebugName(5)
options = subset.Options(hinting=False, desubroutinize=False, layout_features=["ssty", "dtls", "flac", "kern"], name_IDs=["*"], notdef_outline=True, drop_tables=["DSIG", "GDEF"], recalc_timestamp=False)
cutter = subset.Subsetter(options)
cutter.populate(unicodes=[one for first, last in WANTED for one in range(first, last + 1)])
cutter.subset(font)
names = font["name"]
for number, text in ((1, "Druk Math"), (3, "Druk Math, made from STIX Two Math 2.13 b171"), (4, "Druk Math"), (6, "DrukMath")):
    names.removeNames(nameID=number)
    names.setName(text, number, 3, 1, 0x409)
font["CFF "].cff.fontNames = ["DrukMath"]
top = font["CFF "].cff.topDictIndex[0]
for one, text in (("FullName", "Druk Math"), ("FamilyName", "Druk Math")):
    if hasattr(top, one):
        setattr(top, one, text)
font.save(OUT)
print(about, len(font.getGlyphOrder()), "glyphs", OUT.stat().st_size, "bytes")
