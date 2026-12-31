"""Makes src/Druk.Fonts.Emoji/Fonts/NotoColorEmoji.ttf from the font that Google gives out.

    python eng/make_emoji.py NotoColorEmoji-Regular.ttf

The source is https://github.com/google/fonts/tree/main/ofl/notocoloremoji (version 2.055). It holds every picture twice, in the tables COLR and SVG, for browsers that
know only one of them. Druk reads COLR, so the other goes, and with it the names of glyphs: 25 MB become 5.
"""
import sys
from pathlib import Path

from fontTools.ttLib import TTFont

OUT = Path(__file__).resolve().parent.parent / "src" / "Druk.Fonts.Emoji" / "Fonts" / "NotoColorEmoji.ttf"

font = TTFont(sys.argv[1], recalcTimestamp=False)
del font["SVG "]
font["post"].formatType = 3.0
font.save(OUT)
print(font["name"].getDebugName(5), OUT.stat().st_size, "bytes")
