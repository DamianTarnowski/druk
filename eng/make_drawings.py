"""Makes 300 SVG files with shapes, gradients, clips, groups and uses at random and 100 with words, always the same ones, for eng/judge.py to compare with what
resvg draws.

    python eng/make_drawings.py folder
"""

import math
import random
import sys
from pathlib import Path

COLOURS = ["#1d3557", "#e63946", "#2a9d8f", "#f4a261", "gold", "purple", "rgb(10, 120, 200)", "hsl(140, 60%, 40%)", "black"]

# Neither PDFium nor Poppler draws these as resvg does, and none of them is wrong.
KNOWN = {
    17: "resvg rounds the line where a curve turns back sharply",
    21: "resvg rounds the line where a curve turns back sharply",
    119: "resvg rounds the line where a curve turns back sharply",
    147: "resvg does not join the last dash of a closed line to the first",
}
# Firefox and Druk take the tight box that the specification asks for, to 0.03% of the picture. Chrome and resvg are up to 8% off.
KNOWN |= dict.fromkeys((1, 6, 7, 24, 52, 62, 80, 129, 131, 171, 172, 210, 230, 242, 254, 275, 286, 293), "resvg takes the box around the box of what is turned in a group, Firefox does not")


class Maker:
    def __init__(self, seed):
        self.random = random.Random(seed)
        self.defs = []
        self.count = 0

    def number(self, low, high):
        return round(self.random.uniform(low, high), self.random.choice([0, 1, 3]))

    def name(self, kind):
        self.count += 1
        return f"{kind}{self.count}"

    def transform(self):
        kinds = [
            lambda: f"translate({self.number(-40, 40)} {self.number(-40, 40)})",
            lambda: f"rotate({self.number(-180, 180)}, 150,100)",
            lambda: f"scale({self.number(0.5, 1.5) or 1})",
            lambda: f"scale({self.number(0.6, 1.4) or 1},{self.number(0.6, 1.4) or 1})",
            lambda: f"skewX({self.number(-30, 30)})",
            lambda: f"skewY({self.number(-20, 20)})",
            lambda: f"matrix(1 {self.number(-0.4, 0.4)} {self.number(-0.4, 0.4)} 1 {self.number(-20, 20)} {self.number(-20, 20)})",
        ]
        return " ".join(self.random.choice(kinds)() for _ in range(self.random.randint(1, 3)))

    def gradient(self):
        name, r = self.name("g"), self.random
        own = r.random() < 0.6
        side = (lambda low, high: round(r.uniform(low, high), 3)) if own else (lambda low, high: round(r.uniform(low, high) * 200, 1))
        offsets = sorted(round(r.uniform(0, 1), 2) for _ in range(r.randint(2, 5)))
        fading = r.random() < 0.3
        stops = "".join(f'<stop offset="{offset}" stop-color="{r.choice(COLOURS)}"{f""" stop-opacity="{r.uniform(0, 1):.2f}" """ if fading else ""}/>' for offset in offsets)
        rest = f'id="{name}" gradientUnits="{"objectBoundingBox" if own else "userSpaceOnUse"}"'
        if r.random() < 0.3:
            rest += f' gradientTransform="rotate({self.number(-90, 90)})"'
        if r.random() < 0.5:
            self.defs.append(f'<linearGradient {rest} x1="{side(0, 0.4)}" y1="{side(0, 1)}" x2="{side(0.6, 1)}" y2="{side(0, 1)}">{stops}</linearGradient>')
        else:
            x, y, radius = side(0.3, 0.7), side(0.3, 0.7), side(0.3, 0.8)
            angle, far = r.uniform(0, 2 * math.pi), r.uniform(0, 0.8) * radius
            focus = f' fx="{x + math.cos(angle) * far:.3f}" fy="{y + math.sin(angle) * far:.3f}"' if r.random() < 0.5 else ""
            self.defs.append(f'<radialGradient {rest} cx="{x}" cy="{y}" r="{radius}"{focus}>{stops}</radialGradient>')
        return f"url(#{name})"

    def paint(self):
        return self.gradient() if self.random.random() < 0.3 else self.random.choice(COLOURS)

    def outline(self):
        r = self.random
        place = lambda: f"{self.number(20, 280)} {self.number(20, 180)}"
        kind = r.randint(0, 6)
        if kind == 0:
            return f'rect x="{self.number(0, 200)}" y="{self.number(0, 120)}" width="{self.number(10, 120)}" height="{self.number(10, 90)}" rx="{r.choice([0, 0, 5, 30])}"'
        if kind == 1:
            return f'circle cx="{self.number(30, 270)}" cy="{self.number(30, 170)}" r="{self.number(5, 60)}"'
        if kind == 2:
            return f'ellipse cx="{self.number(30, 270)}" cy="{self.number(30, 170)}" rx="{self.number(5, 80)}" ry="{self.number(5, 50)}"'
        if kind == 3:
            return f'{r.choice(["polygon", "polyline"])} points="{" ".join(place() for _ in range(r.randint(3, 7)))}"'
        steps = [f"M{place()}"]
        for _ in range(r.randint(2, 8)):
            step = r.choice("LlHhVvCcSsQqTtAaZM")
            near = lambda: f"{self.number(-60, 60)},{self.number(-60, 60)}"
            put = place if step.isupper() else near
            if step in "Zz":
                steps.append("z")
            elif step in "Hh":
                steps.append(f"{step}{self.number(20, 280) if step == 'H' else self.number(-60, 60)}")
            elif step in "Vv":
                steps.append(f"{step}{self.number(20, 180) if step == 'V' else self.number(-60, 60)}")
            elif step in "Aa":
                steps.append(f"{step}{self.number(5, 80)} {self.number(5, 80)} {self.number(0, 180)} {r.randint(0, 1)}{r.randint(0, 1)}{put()}")
            else:
                steps.append(step + " ".join(put() for _ in range({"C": 3, "S": 2, "Q": 2}.get(step.upper(), 1))))
        return f'path d="{"".join(steps)}"'

    def look(self):
        r = self.random
        look = {"fill": r.choice(["none", self.paint(), self.paint()]), "fill-rule": r.choice(["nonzero", "evenodd"])}
        if look["fill"] == "none" or r.random() < 0.5:
            look |= {"stroke": self.paint(), "stroke-width": self.number(1, 14) or 1, "stroke-linejoin": r.choice(["miter", "round", "bevel"]), "stroke-linecap": r.choice(["butt", "round", "square"])}
            if r.random() < 0.3:
                look["stroke-dasharray"] = " ".join(str(r.randint(4, 30)) for _ in range(r.randint(1, 4)))
                look["stroke-dashoffset"] = r.randint(-10, 20)
        for name in ("opacity", "fill-opacity", "stroke-opacity"):
            if r.random() < 0.2:
                look[name] = round(r.uniform(0.1, 1), 2)
        return look

    def shape(self, depth):
        r = self.random
        extra = f' transform="{self.transform()}"' if r.random() < 0.4 else ""
        if r.random() < 0.2:
            extra += f' clip-path="url(#{self.clip()})"'
        if depth < 3 and r.random() < 0.3:
            if r.random() < 0.4:
                extra += f' opacity="{r.uniform(0.2, 0.9):.2f}"'
            return f"<g{extra}>{''.join(self.shape(depth + 1) for _ in range(r.randint(1, 4)))}</g>"
        look = self.look()
        said = " ".join(f'{name}="{value}"' for name, value in look.items()) if r.random() < 0.5 else f'style="{";".join(f"{name}:{value}" for name, value in look.items())}"'
        element = f"<{self.outline()} {said}"
        if r.random() < 0.15:
            name = self.name("u")
            self.defs.append(f'{element} id="{name}"/>')
            return f'<use href="#{name}" x="{self.number(-30, 30)}" y="{self.number(-30, 30)}"{extra}/>'
        return f"{element}{extra}/>"

    def clip(self):
        name, r = self.name("c"), self.random
        if r.random() < 0.3:
            self.defs.append(f'<clipPath id="{name}" clipPathUnits="objectBoundingBox"><circle cx="0.5" cy="0.5" r="{r.uniform(0.2, 0.6):.2f}"/></clipPath>')
        else:
            shapes = "".join(f"<{self.outline()}{f""" transform="{self.transform()}" """ if r.random() < 0.3 else ""}/>" for _ in range(r.choice([1, 1, 2])))
            self.defs.append(f'<clipPath id="{name}">{shapes}</clipPath>')
        return name

    def file(self):
        shapes = "".join(self.shape(0) + "\n" for _ in range(self.random.randint(2, 6)))
        return f'<svg xmlns="http://www.w3.org/2000/svg" width="300" height="200" viewBox="0 0 300 200">\n<defs>{"".join(self.defs)}</defs>\n{shapes}</svg>\n'


class Words:
    """
    Words with looks and places at random. In three things resvg does not do as Firefox and Druk do, and they are left out here: it kerns letters of two fonts, it does
    not count dx in words that are centred or stand at their end, and there it leaves out the room after the last letter.
    """

    PLAIN = ["office", "naïve", "no;", "(maybe)", "100%", "Größe", "żółć", "12,50 €", "§ 7"]
    KERNED = ["AVA", "Type", "Wojna", "To.", "Yes,", "Always", "Łódź"]

    def __init__(self, seed):
        self.random = random.Random(seed)

    def some(self):
        r = self.random
        return " ".join([r.choice(self.PLAIN), *r.sample(self.KERNED, r.randint(0, 2)), r.choice(self.PLAIN)])

    def text(self):
        r = self.random
        anchor = r.choice(["start", "start", "middle", "end"])
        x = {"start": r.randint(20, 300), "middle": r.randint(950, 1050), "end": r.randint(1700, 1980)}[anchor]
        said = [f'x="{x}"', f'y="{r.randint(100, 300)}"', f'font-size="{r.choice([8, 11.5, 14, 20, 26])}"']
        if anchor != "start":
            said.append(f'text-anchor="{anchor}"')
        elif r.random() < 0.3:
            said.append(f'letter-spacing="{r.choice([1, 2.5, -0.4, ".05em"])}"')
        for share, one in (
            (0.4, lambda: f'fill="{r.choice(COLOURS)}"'),
            (0.2, lambda: f'opacity="{r.uniform(0.3, 0.9):.2f}"'),
            (0.3, lambda: f'transform="rotate({r.randint(-5, 5)} 1000 200)"'),
            (0.3, lambda: f'dominant-baseline="{r.choice(["middle", "central", "hanging", "text-before-edge"])}"'),
            (0.2, lambda: 'style="font-style: italic"'),
            (0.3, lambda: r.choice(['stroke="#ffd166" stroke-width="4" stroke-linejoin="round" paint-order="stroke"', 'stroke="#e63946" stroke-width=".5"'])),
        ):
            if r.random() < share:
                said.append(one())
        inside = self.some()
        for _ in range(r.randint(0, 2)):
            own = [r.choice(['font-weight="bold"', 'font-style="italic"', 'style="font: italic 700 18px sans-serif"', 'fill="#c30"'])]
            if anchor == "start" and r.random() < 0.4:
                own.append(f'dx="{r.choice([3, -2, 8, "3 1 1"])}"')
            if r.random() < 0.4:
                own.append(f'dy="{r.choice([".3em", 4, -5])}"')
            inside += f"{r.choice([' ', chr(10) + '    '])}<tspan {' '.join(own)}>{self.some()}</tspan> {self.some()}"
        return f"<text {' '.join(said)}>\n    {inside}\n</text>\n"

    def file(self):
        return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2000 400" font-family="Liberation Sans">\n<rect x="1200" y="320" width="300" height="50" fill="gold" stroke="#1d3557" stroke-width="16" paint-order="{self.random.choice(["stroke", "normal"])}"/>\n{"".join(self.text() for _ in range(self.random.randint(1, 4)))}</svg>\n'


if __name__ == "__main__":
    folder = Path(sys.argv[1])
    folder.mkdir(parents=True, exist_ok=True)
    for seed in range(300):
        (folder / f"random-{seed:03}.svg").write_text(Maker(seed).file(), "utf-8")
    for seed in range(100):
        (folder / f"words-{seed:03}.svg").write_text(Words(seed).file(), "utf-8")
    (folder / "known.txt").write_text("".join(f"random-{seed:03}.svg\t{why}\n" for seed, why in KNOWN.items()), "utf-8")
