"""Makes the small font in colours of the tests, tests/Druk.Tests/Files/colour.ttf.

    python eng/make_colour.py

Its pictures are simple shapes made up here: layers in both ways a font can write them, gradients, one paint of every kind that Druk draws, and one of every kind it
refuses. Several characters make one picture, as they do in fonts of emoji. The last glyph is made of one that is itself put together by its points.
"""
from pathlib import Path

from fontTools.colorLib.builder import buildCOLR, buildCPAL
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib.tables import otTables as ot
from fontTools.ttLib.tables._g_l_y_f import Glyph, GlyphComponent

FILES = Path(__file__).resolve().parent.parent / "tests" / "Druk.Tests" / "Files"
F, C = ot.PaintFormat, ot.CompositeMode
TEXT = 0xFFFF


def box(left, bottom, right, top):
    pen = TTGlyphPen(None)
    pen.moveTo((left, bottom))
    for place in ((left, top), (right, top), (right, bottom)):
        pen.lineTo(place)
    pen.closePath()
    return pen.glyph()


def joined(*parts):
    """A glyph of others: each stands with one of its points on a point of what is there already."""
    glyph = Glyph()
    glyph.numberOfContours = -1
    glyph.components = []
    for name, first, second in parts:
        part = GlyphComponent()
        part.glyphName, part.flags = name, 0
        if first is None:
            part.x, part.y, part.flags = 0, 0, 0x0002
        else:
            part.firstPt, part.secondPt = first, second
        glyph.components.append(part)
    return glyph


def solid(colour, alpha=1.0):
    return {"Format": F.PaintSolid, "PaletteIndex": colour, "Alpha": alpha}


def cut(glyph, paint):
    return {"Format": F.PaintGlyph, "Glyph": glyph, "Paint": paint}


def layers(*paints):
    return {"Format": F.PaintColrLayers, "Layers": list(paints)}


def line(extend="pad"):
    return {"ColorStop": [(0.0, 0), (0.5, 1), (1.0, 2)], "Extend": extend}


def mixed(source, mode, backdrop):
    return {"Format": F.PaintComposite, "SourcePaint": source, "CompositeMode": mode, "BackdropPaint": backdrop}


along = {"Format": F.PaintLinearGradient, "ColorLine": line(), "x0": 100, "y0": 0, "x1": 900, "y1": 0, "x2": 100, "y2": 800}
around = {"Format": F.PaintRadialGradient, "ColorLine": line(), "x0": 400, "y0": 400, "r0": 50, "x1": 500, "y1": 400, "r1": 400}
SQUARE, LEFT, RIGHT = "square", "left", "right"
PICTURES = {
    "face": layers(cut(SQUARE, solid(0)), cut(LEFT, solid(TEXT)), cut(RIGHT, solid(1, 0.5))),
    "wave": cut(SQUARE, along),
    "globe": cut(SQUARE, around),
    "moved": {"Format": F.PaintRotateAroundCenter, "Paint": {"Format": F.PaintScale, "Paint": cut(LEFT, solid(2)), "scaleX": 0.5, "scaleY": 1.5}, "angle": 30, "centerX": 400, "centerY": 400},
    "again": layers({"Format": F.PaintColrGlyph, "Glyph": "moved"}, cut(RIGHT, solid(1))),
    "faint": mixed(layers(cut(LEFT, solid(0)), cut(SQUARE, solid(1))), C.SRC_IN, solid(0, 0.3)),
    "mixed": mixed(cut(SQUARE, solid(0)), C.MULTIPLY, cut(LEFT, solid(1))),
    "flag": cut(SQUARE, layers(cut(LEFT, along), cut(RIGHT, solid(2)))),
    "family": layers(cut(SQUARE, solid(2)), cut(LEFT, solid(0))),
    "brown": cut(SQUARE, solid(2)),
    "key": layers(cut(SQUARE, solid(1)), cut(LEFT, solid(TEXT))),
    "sweep": cut(SQUARE, {"Format": F.PaintSweepGradient, "ColorLine": line(), "centerX": 400, "centerY": 400, "startAngle": 0, "endAngle": 180}),
    "repeated": cut(SQUARE, {**along, "ColorLine": line("repeat")}),
    "hollow": mixed(cut(SQUARE, solid(0)), C.SRC_OUT, cut(LEFT, solid(1))),
}
OLD = {"heart": [("square", 0), ("right", 1)]}  # as the first version of the table writes it

pen = TTGlyphPen(None)
glyphs = {".notdef": box(0, 0, 500, 700), "space": pen.glyph(), "vs16": pen.glyph(), "zwj": pen.glyph(), "key20": pen.glyph(),
          "one": box(200, 0, 300, 700), "copyright": box(100, 100, 600, 600), "ri_a": box(0, 0, 400, 700), "ri_b": box(0, 0, 400, 600), "tone": box(0, 0, 300, 300),
          SQUARE: box(100, 0, 900, 800), LEFT: box(200, 200, 400, 600), RIGHT: box(500, 100, 800, 700)}
glyphs.update({name: pen.glyph() for name in [*PICTURES, *OLD]})
glyphs["pair"] = joined((LEFT, None, None), (RIGHT, 2, 1))  # the right one hangs on a corner of the left one
glyphs["nested"] = joined((SQUARE, None, None), ("pair", 2, 0))  # and here both hang on a corner of the square

characters = {0x20: "space", 0x31: "one", 0xA9: "copyright", 0x200D: "zwj", 0xFE0F: "vs16", 0x20E3: "key20", 0x1F1E6: "ri_a", 0x1F1E7: "ri_b", 0x1F3FD: "tone", 0x2764: "heart",
              0x1F600: "face", 0x1F30A: "wave", 0x1F310: "globe", 0x1F643: "moved", 0x1F501: "again", 0x1F32B: "faint", 0x1F308: "mixed", 0x1F300: "sweep", 0x1F503: "repeated",
              0x1F573: "hollow", 0xE000: "nested"}
builder = FontBuilder(1000, isTTF=True)
builder.setupGlyphOrder(list(glyphs))
builder.setupCharacterMap(characters)
builder.setupGlyf(glyphs)
builder.setupHorizontalMetrics({name: (0 if name in ("vs16", "zwj") else 1000, builder.font["glyf"][name].xMin if builder.font["glyf"][name].numberOfContours else 0) for name in glyphs})
builder.setupHorizontalHeader(ascent=900, descent=-200)
builder.setupNameTable({"familyName": "Druk Colour", "styleName": "Regular", "psName": "DrukColour"})
builder.setupOS2(sTypoAscender=900, sTypoDescender=-200, sTypoLineGap=0, usWinAscent=900, usWinDescent=200, fsType=0)
builder.setupPost(keepGlyphNames=False)
builder.setupHead(unitsPerEm=1000, created=3_849_984_000, modified=3_849_984_000)
addOpenTypeFeaturesFromString(builder.font, """
languagesystem DFLT dflt;
feature ccmp {
    sub ri_a ri_b by flag;
    sub face zwj heart by family;
    sub face tone by brown;
    sub one vs16 key20 by key;
} ccmp;""")
builder.font["COLR"] = buildCOLR({**PICTURES, **OLD}, glyphMap=builder.font.getReverseGlyphMap(), clipBoxes={"face": (100, 0, 900, 800)})
builder.font["CPAL"] = buildCPAL([[(1, 0.8, 0.1, 1), (0.1, 0.4, 0.8, 1), (0.5, 0.25, 0.1, 1)]])
builder.font.recalcTimestamp = False
builder.save(FILES / "colour.ttf")
print("nested:", [tuple(place) for place in builder.font["glyf"]["nested"].getCoordinates(builder.font["glyf"])[0]], (FILES / "colour.ttf").stat().st_size, "bytes")
