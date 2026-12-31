"""Makes the small variable font of the tests, tests/Druk.Tests/Files/variable.ttf, and variable.txt with what fontTools and HarfBuzz make of it at some
places of its axes.

    python eng/make_variable.py

Its letters are simple shapes made up here. It has what is easy to get wrong: points that move only with their neighbours, a glyph made of others, places between the
ends of an axis, an axis that is bent (avar), kerning and measures that vary, a space that grows, and a letter that is another one when it is heavy.
"""
import io
from pathlib import Path

import uharfbuzz as hb
from fontTools import ttLib
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib.tables import otTables
from fontTools.ttLib.tables.TupleVariation import TupleVariation
from fontTools.varLib import builder as made, instancer
from fontTools.varLib.featureVars import addFeatureVariations

FILES = Path(__file__).resolve().parent.parent / "tests" / "Druk.Tests" / "Files"
PLACES = [(400, 100), (740, 100), (100, 100), (900, 100), (650, 100), (400, 75), (250, 80), (900, 125), (777.5, 112.5), (550, 100)]


def shape(*contours):
    pen = TTGlyphPen(None)
    for contour in contours:
        pen.moveTo(contour[0])
        for step in contour[1:]:
            pen.qCurveTo(*step) if isinstance(step[0], tuple) else pen.lineTo(step)
        pen.closePath()
    return pen.glyph()


def composed(*parts):
    pen = TTGlyphPen({name: None for name, *_ in parts})
    for name, x, y, scale in parts:
        pen.addComponent(name, (scale, 0, 0, scale, x, y))
    return pen.glyph()


def shaped(text, weight, width, kern=True):
    font = hb.Font(hb.Face(hb.Blob.from_file_path(str(FILES / "variable.ttf"))))
    font.set_variations({"wght": weight, "wdth": width})
    buffer = hb.Buffer()
    buffer.add_str(text)
    buffer.guess_segment_properties()
    buffer.script = "Latn"
    hb.shape(font, buffer, {"kern": kern})
    return [(info.codepoint, position.x_advance) for info, position in zip(buffer.glyph_infos, buffer.glyph_positions)]


def main():
    order = [".notdef", "space", "A", "o", "acute", "oacute", "dollar", "dollar.heavy"]
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder(order)
    font.setupCharacterMap({32: "space", 65: "A", 111: "o", 0xB4: "acute", 0xF3: "oacute", 36: "dollar"})
    ring = [((250, 0)), ((420, 0), (450, 120), (450, 250)), ((450, 380), (420, 500), (250, 500)), ((80, 500), (50, 380), (50, 250)), ((50, 120), (80, 0), (250, 0))]
    hole = [((250, 80)), ((130, 80), (130, 160), (130, 250)), ((130, 340), (130, 420), (250, 420)), ((370, 420), (370, 340), (370, 250)), ((370, 160), (370, 80), (250, 80))]
    glyphs = {
        ".notdef": shape([(50, 0), (50, 700), (450, 700), (450, 0)]),
        "space": TTGlyphPen(None).glyph(),
        "A": shape([(0, 0), (250, 700), (300, 700), (550, 0), (450, 0), (400, 150), (150, 150), (100, 0)], [(180, 250), (370, 250), (275, 520)]),
        "o": shape(ring, hole),
        "acute": shape([(100, 550), (200, 700), (280, 700), (160, 550)]),
        "oacute": composed(("o", 0, 0, 1), ("acute", 60, 10, 0.75)),
        "dollar": shape([(100, 0), (100, 700), (400, 700), (400, 0)], [(230, -80), (270, -80), (270, 780), (230, 780)]),
        "dollar.heavy": shape([(100, 0), (100, 700), (400, 700), (400, 0)]),
    }
    font.setupGlyf(glyphs)
    widths = {".notdef": 500, "space": 250, "A": 550, "o": 500, "acute": 300, "oacute": 500, "dollar": 500, "dollar.heavy": 520}
    table = font.font["glyf"]
    font.setupHorizontalMetrics({name: (widths[name], getattr(table[name], "xMin", 0)) for name in order})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupNameTable({"familyName": "Druk Test", "styleName": "Regular", "typographicFamily": "Druk Test", "psName": "DrukTest-Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, sTypoLineGap=0, sCapHeight=700, sxHeight=500, usWeightClass=400, fsSelection=0x40 | 0x80, version=4)
    font.setupPost(underlinePosition=-100, underlineThickness=50)
    font.setupFvar([("wght", 100, 400, 900, "Weight"), ("wdth", 75, 100, 125, "Width")],
                   [{"location": {"wght": 400, "wdth": 100}, "stylename": "Regular"}, {"location": {"wght": 650, "wdth": 100}, "stylename": "Semi Heavy"}])
    bent = ttLib.newTable("avar")
    bent.segments = {"wght": {-1.0: -1.0, -0.5: -0.25, 0.0: 0.0, 0.4: 0.6, 1.0: 1.0}, "wdth": {-1.0: -1.0, 0.0: 0.0, 1.0: 1.0}}
    font.font["avar"] = bent

    heavy, light, wide, narrow, middle = {"wght": (0, 1, 1)}, {"wght": (-1, -1, 0)}, {"wdth": (0, 1, 1)}, {"wdth": (-1, -1, 0)}, {"wght": (0, 0.5, 1)}
    both = {"wght": (0, 1, 1), "wdth": (0, 1, 1)}

    def some(name, moved, advance=0):
        """Changes of some points. The others go along with their neighbours; the four at the end are the frame of the glyph."""
        count = len(table[name].getCoordinates(table)[0]) if not table[name].isComposite() else len(table[name].components)
        return [moved.get(i) for i in range(count)] + [(0, 0), (advance, 0), (0, 0), (0, 0)]

    corners = len(table["A"].getCoordinates(table)[0])
    font.setupGvar({
        "space": [TupleVariation(heavy, [(0, 0), (40, 0), (0, 0), (0, 0)]), TupleVariation(narrow, [(0, 0), (-60, 0), (0, 0), (0, 0)])],
        "A": [TupleVariation(heavy, some("A", {0: (-10, 0), 1: (-25, 0), 2: (75, 0), 3: (110, 0), 4: (-30, 0), 7: (60, 0), 8: (15, 30), 9: (35, 30)}, 100)),
              TupleVariation(light, [(i % 5 - 2, 0) for i in range(corners)] + [(0, 0), (-20, 0), (0, 0), (0, 0)]),
              TupleVariation(wide, some("A", {0: (0, 0), 3: (300, 0), 10: (137, 0)}, 300)), TupleVariation(narrow, some("A", {0: (-7, 0), 3: (-150, 0)}, -160)),
              TupleVariation(middle, some("A", {1: (0, 13), 2: (0, 13)})), TupleVariation(both, some("A", {5: (-40, 5)}, 11))],
        "o": [TupleVariation(heavy, some("o", {0: (0, -10), 3: (60, 0), 6: (0, 10), 9: (-5, 0), 12: (0, 60), 15: (55, 0), 18: (0, -70)}, 65)), TupleVariation(wide, some("o", {3: (120, 0), 9: (0, 0)}, 120)),
              TupleVariation(light, some("o", {15: (-31, 0), 21: (33, 0)}, -9))],
        "acute": [TupleVariation(heavy, some("acute", {0: (-20, 0), 2: (90, 0)}, 70))],
        "oacute": [TupleVariation(heavy, [(0, 0), (155, 30), (0, 0), (65, 0), (0, 0), (0, 0)]), TupleVariation(wide, [(0, 0), (61, 0), (0, 0), (120, 0), (0, 0), (0, 0)])],
        "dollar": [TupleVariation(heavy, some("dollar", {0: (-40, 0), 2: (60, 0), 4: (-20, 0), 5: (20, 0)}, 20))],
        "dollar.heavy": [TupleVariation(heavy, some("dollar.heavy", {0: (-45, 0), 2: (65, 0)}, 20)), TupleVariation({"wght": (0.2, 0.7, 0.9)}, some("dollar.heavy", {1: (0, 40)}))],
    })
    addOpenTypeFeaturesFromString(font.font, """
        languagesystem DFLT dflt; languagesystem latn dflt;
        feature kern { pos A o (wght=100:-20 wght=400:-40 wght=900:-110); pos o A -30; pos [A o] space (wdth=75:-5 wdth=100:0 wdth=125:35); } kern;""")
    addFeatureVariations(font.font, [([{"wght": (0.6, 1)}], {"dollar": "dollar.heavy"})])

    regions = [{"wght": (0, 1, 1)}, {"wght": (-1, -1, 0)}]
    axes = ["wght", "wdth"]
    varied = ttLib.newTable("MVAR")
    varied.table = otTables.MVAR()
    varied.table.Version, varied.table.Reserved = 0x00010000, 0
    varied.table.VarStore = made.buildVarStore(made.buildVarRegionList(regions, axes), [made.buildVarData([0, 1], [[40, -8], [35, -20], [700, 0]], optimize=False)])
    varied.table.ValueRecord = []
    for i, tag in enumerate(("cpht", "undo", "unds")):
        record = otTables.MetricsValueRecord()
        record.ValueTag, record.VarIdx = tag, i
        varied.table.ValueRecord.append(record)
    varied.table.ValueRecord.sort(key=lambda record: record.ValueTag)
    varied.table.ValueRecordSize, varied.table.ValueRecordCount = 8, 3
    font.font["MVAR"] = varied
    font.font["head"].created = font.font["head"].modified = 3_800_000_000
    font.font.recalcTimestamp = False
    font.save(FILES / "variable.ttf")

    lines = []
    for weight, width in PLACES:
        instancer.instantiateVariableFont(ttLib.TTFont(FILES / "variable.ttf"), {"wght": weight, "wdth": width}).save(file := io.BytesIO())
        one = ttLib.TTFont(file)  # only what is written is in whole units
        said = [weight, width, one["OS/2"].sCapHeight, one["post"].underlinePosition, one["post"].underlineThickness, shaped("$", weight, width)[0][0]]
        for pair in ("Ao", "oA", "A ", "o "):
            said.append(sum(advance for _, advance in shaped(pair, weight, width)) - sum(advance for _, advance in shaped(pair, weight, width, kern=False)))
        lines.append(" ".join(map(str, said)))
        for name in order:
            points = one["glyf"][name].getCoordinates(one["glyf"])[0]
            lines.append(f"{one['hmtx'][name][0]} {one['hmtx'][name][1]} {' '.join(f'{x:g},{y:g}' for x, y in points)}".strip())
    (FILES / "variable.txt").write_bytes(("\n".join(lines) + "\n").encode())


if __name__ == "__main__":
    main()
