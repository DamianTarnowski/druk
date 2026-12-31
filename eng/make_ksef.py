"""Makes random files that a schema of KSeF allows, so that every field of it is put on a page at some time.

    python eng/make_ksef.py schemas folder [count]

schemas holds the .xsd files of the Ministry of Finance, in folders of any depth: FA(3), FA(2), the official receipt (UPO), and the common ones they need. They are public at
https://github.com/CIRFMF/ksef-docs. For every one that has a root element the folder gets as many files as count says, 100 unless said otherwise. The first holds everything that
is not one side of a choice. Texts, numbers and days are never the same twice in a file where the schema leaves room, so finding one on a page proves something. Needs lxml.
"""
import datetime
import os
import random
import re
import sys

from lxml import etree

try:
    from re import _parser as parser
except ImportError:
    import sre_parse as parser

X = "{http://www.w3.org/2001/XMLSchema}"
WORDS = "zakład łąka żuraw ćma ósmy próg kość jaźń młyn sosna rzeka wiatr okno pole most śnieg brzeg kamień droga las".split()


class Schemas:
    def __init__(self, folder):
        self.paths = {}
        for at, _, names in sorted(os.walk(folder)):
            for name in sorted(names):
                if name.endswith(".xsd"):
                    self.paths.setdefault(name, os.path.join(at, name))
        self.types, self.roots, self.docs = {}, [], {}
        for name, path in self.paths.items():
            root = etree.parse(path, etree.XMLParser(resolve_entities=False, no_network=True)).getroot()
            space = root.get("targetNamespace")
            for part in root:
                if part.tag in (X + "simpleType", X + "complexType"):
                    self.types.setdefault((space, part.get("name")), part)
                if part.tag == X + "element" and "{" not in name and (name.startswith("schemat") or name.startswith("upo")):
                    self.roots.append((name, path, space, part))

    def checker(self, path):
        paths = self.paths

        class Local(etree.Resolver):
            def resolve(self, url, _, context):
                name = url.rsplit("/", 1)[-1]
                if name in paths:
                    return self.resolve_filename(paths[name], context)
                # The schema of signatures is not among those of KSeF. A receipt made here has none.
                return self.resolve_string(f'<xs:schema xmlns:xs="{X[1:-1]}" targetNamespace="http://www.w3.org/2000/09/xmldsig#"><xs:element name="Signature"/></xs:schema>', context)

        reader = etree.XMLParser(no_network=True)
        reader.resolvers.add(Local())
        return etree.XMLSchema(etree.parse(path, reader))

    def named(self, name, at):
        prefix, _, local = name.rpartition(":")
        space = at.nsmap.get(prefix or None)
        return None if space == X[1:-1] else self.types[space, local]


def facets(schemas, kind, at):
    """All that a simple type says, its bases included: (built-in name, {facet: values})."""
    said = {}
    while True:
        if kind is None:
            return at.rpartition(":")[2], said
        cut = kind.find(X + "restriction")
        if cut is None:  # a union, of which the first will do
            union = kind.find(X + "union")
            kind = union.find(X + "simpleType")
            if kind is None:
                at = union.get("memberTypes").split()[0]
                kind = schemas.named(at, union)
            continue
        ways = [part.get("value") for part in cut.iterfind(X + "pattern")]  # one of them is enough, while those of the bases hold as well
        if ways:
            said.setdefault("pattern", []).append(ways[0] if len(ways) == 1 else "|".join(f"(?:{way})" for way in ways))
        listed = "enumeration" in said  # what narrows a list has it whole
        for part in cut:
            if part.tag not in (X + "annotation", X + "simpleType", X + "pattern") and not (listed and part.tag == X + "enumeration") and isinstance(part.tag, str):
                said.setdefault(part.tag[len(X):], []).append(part.get("value"))
        base = cut.get("base")
        inner = cut.find(X + "simpleType")
        if inner is not None:
            kind = inner
            continue
        kind, at = schemas.named(base, cut), base


def fits(pattern, dice, most=40):
    """A random string that the pattern allows."""
    def one(tokens):
        out = []
        for op, arg in tokens:
            op = str(op)
            if op == "LITERAL":
                out.append(chr(arg))
            elif op in ("ANY", "NOT_LITERAL"):
                out.append("a")
            elif op == "IN":
                pool = []
                if str(arg[0][0]) == "NEGATE":
                    out.append("a")
                    continue
                for kind, value in arg:
                    kind = str(kind)
                    if kind == "LITERAL":
                        pool.append(chr(value))
                    elif kind == "RANGE":
                        pool += [chr(c) for c in range(value[0], value[1] + 1)]
                    elif kind == "CATEGORY":
                        pool += list("0123456789" if "DIGIT" in str(value) else "aB3")
                out.append(dice.choice(pool))
            elif op == "BRANCH":
                out.append(one(dice.choice(arg[1])))
            elif op == "SUBPATTERN":
                out.append(one(arg[-1]))
            elif op in ("MAX_REPEAT", "MIN_REPEAT"):
                low, high, what = arg
                out += [one(what) for _ in range(dice.randint(max(low, min(int(high), 5) // 2), min(int(high), max(low, most))))]
            elif op != "AT":
                raise ValueError(op)
        return "".join(out)
    return one(parser.parse(pattern))


class Maker:
    def __init__(self, schemas, dice, whole):
        self.schemas, self.dice, self.whole, self.used = schemas, dice, whole, set()

    def value(self, kind, at):
        for turn in range(200):
            text = self.draw(kind, at)
            if text not in self.used:
                break
            if turn > 40 or len(text) < 3:
                break
        self.used.add(text)
        return text

    def draw(self, kind, at):
        dice = self.dice
        base, said = facets(self.schemas, kind, at)
        if "enumeration" in said:
            return dice.choice(said["enumeration"])
        longest = min([int(n) for n in said.get("maxLength", ["256"])])
        shortest = max([int(n) for n in said.get("minLength", ["1"])])
        if base in ("decimal", "integer", "byte", "int", "long", "positiveInteger", "nonNegativeInteger", "short", "unsignedInt"):
            digits = min([int(n) for n in said.get("totalDigits", ["9"])])
            places = 0 if base != "decimal" else min([int(n) for n in said.get("fractionDigits", ["2"])])
            low = max([int(float(n)) for n in said.get("minInclusive", [])] + [int(float(n)) + 1 for n in said.get("minExclusive", [])] + [0])
            high = min([int(float(n)) for n in said.get("maxInclusive", [])] + [10 ** min(digits - places, dice.choice([2, 4, 5, 6, 7, 9])) - 1, 127 if base == "byte" else 10 ** 9])
            text = str(dice.randint(min(low, high), high))
            if places and dice.random() < 0.8:
                text += "." + "".join(dice.choice("0123456789") for _ in range(dice.randint(1, places)))
            if places and "minInclusive" not in said and dice.random() < 0.15 and float(text) != 0:
                text = "-" + text
            if all(re.fullmatch(p, text) for p in said.get("pattern", [])):
                return text
            return "7"
        if base in ("date", "dateTime"):
            first = max([n[:10] for n in said.get("minInclusive", [])] + ["2022-01-01"])
            last = min([n[:10] for n in said.get("maxInclusive", [])] + ["2049-12-31"])
            low, high = datetime.date.fromisoformat(first), datetime.date.fromisoformat(last)
            day = low + datetime.timedelta(dice.randrange(1, max(2, (high - low).days)))
            if base == "date":
                return day.isoformat()
            return f"{day}T{dice.randrange(24):02}:{dice.randrange(60):02}:{dice.randrange(60):02}" + dice.choice(["Z", "Z", "", "+01:00", ".1234567Z"] if "pattern" not in said else ["Z"])
        if base == "base64Binary":
            import base64
            return base64.b64encode(bytes(dice.randrange(256) for _ in range(int(said.get("length", ["32"])[0])))).decode()
        if base == "anyURI":
            return f"https://example.com/{dice.randrange(10 ** 8)}"
        if "pattern" in said:
            for turn in range(500):
                text = fits(said["pattern"][turn % len(said["pattern"])], dice)
                if shortest <= len(text) <= longest and all(re.fullmatch(p, text) for p in said["pattern"]):
                    return text
            raise ValueError(said)
        size = dice.randint(max(shortest, 1), max(shortest, min(longest, dice.choice([8, 20, 40, 90, 260, 600])))) if longest >= 8 else longest
        text = f"{dice.randrange(16 ** 5):05x}"
        while len(text) < size:
            text += " " + dice.choice(WORDS) + (str(dice.randrange(1000)) if dice.random() < 0.3 else "")
        return text[:size].strip().ljust(shortest, "x")

    def times(self, part):
        low, high = int(part.get("minOccurs", "1")), part.get("maxOccurs", "1")
        high = 10 ** 6 if high == "unbounded" else int(high)
        if low == 0 and not self.whole and self.dice.random() < self.gaps:
            return 0
        return max(low, min(high, 1 if high == 1 else self.dice.choice([1, 1, 2, 3, 5])))

    def inside(self, group, into, space):
        for part in group:
            if part.tag == X + "element":
                if part.get("ref"):
                    continue
                for _ in range(self.times(part)):
                    self.element(part, into, space)
            elif part.tag == X + "sequence":
                for _ in range(self.times(part)):
                    self.inside(part, into, space)
            elif part.tag == X + "choice":
                for _ in range(self.times(part)):
                    way = self.dice.choice([one for one in part if one.tag != X + "annotation"])
                    if way.tag == X + "element":
                        for _ in range(max(1, self.times(way))):
                            self.element(way, into, space)
                    else:
                        self.inside(way, into, space)

    def element(self, part, into, space):
        made = etree.SubElement(into, f"{{{space}}}{part.get('name')}") if into is not None else etree.Element(f"{{{space}}}{part.get('name')}", nsmap={None: space})
        at, kind = part.get("type"), None
        if at:
            kind = self.schemas.named(at, part)
        else:
            kind = part.find(X + "complexType")
            if kind is None:
                kind = part.find(X + "simpleType")
        self.fill(made, part, kind, at, space)
        return made

    def fill(self, made, part, kind, at, space):
        if kind is None or kind.tag == X + "simpleType":
            made.text = part.get("fixed") or self.value(kind, at)
            return
        holder = kind
        content = kind.find(X + "simpleContent")
        if content is not None:
            holder = content.find(X + "extension")
            made.text = self.value(self.schemas.named(holder.get("base"), holder), holder.get("base"))
        elif kind.find(X + "complexContent") is not None:
            holder = kind.find(X + "complexContent").find(X + "extension")
            self.fill(made, part, self.schemas.named(holder.get("base"), holder), None, space)
        for one in holder:
            if one.tag == X + "attribute" and (one.get("use") == "required" or one.get("fixed") or self.dice.random() < 0.5):
                inner = one.find(X + "simpleType")
                made.set(one.get("name"), one.get("fixed") or self.value(inner if inner is not None else self.schemas.named(one.get("type"), one), one.get("type")))
            elif one.tag == X + "sequence":
                for _ in range(self.times(one)):
                    self.inside(one, made, space)
            elif one.tag == X + "choice":
                self.inside([one], made, space)


def main(folder, target, count):
    schemas = Schemas(folder)
    os.makedirs(target, exist_ok=True)
    for name, path, space, root in schemas.roots:
        checker = schemas.checker(path)
        bad = 0
        for i in range(count):
            for turn in range(30):
                maker = Maker(schemas, random.Random(f"{name}-{i}-{turn}"), i % 10 == 0)
                maker.gaps = [0.15, 0.4, 0.7, 0.9][i % 4]
                made = maker.element(root, None, space)
                if checker.validate(made):
                    break
                bad += 1
            else:
                sys.exit(f"{name}: {checker.error_log.last_error}")
            etree.ElementTree(made).write(os.path.join(target, f"{os.path.splitext(name)[0]}-{i:03}.xml"), encoding="UTF-8", xml_declaration=True)
        print(f"{name}: {count} files, {bad} drawn again")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 100)
