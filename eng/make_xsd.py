"""Makes random files that official schemas allow, for Druk.Xsd: declarations, financial statements and whatever else there is a schema for.

    python eng/make_xsd.py schemas folder [count]

schemas holds one folder for every kind of file: the schema with the root element, called schemat-*.xsd, and beside it all that it imports, under any names. Where to get them
stands at the top of eng/judge.py. The folder gets as many files of each kind as count says, 40 unless said otherwise. The first of every ten holds everything that is not one side
of a choice, and the second has names and towns instead of random words, to be looked at. All are checked against the schema. Needs lxml.
"""
import datetime
import os
import random
import re
import sys
import tempfile

from lxml import etree

from make_ksef import X, Maker, facets, fits

NAMES = {
    "PelnaNazwa": ["Zakład Stolarski Dąb sp. z o.o.", "Hurtownia Papieru Kleks sp. z o.o.", "Piekarnia Pod Lipą sp. j."], "NazwaFirmy": ["Pracownia Żagli Halny sp. z o.o.", "Młyn Nad Rzeką sp. z o.o."],
    "ImiePierwsze": ["Zofia", "Jan", "Łucja"], "Imie": ["Zofia", "Jan", "Łucja"], "Nazwisko": ["Przykładowa", "Testowy", "Zmyślona"], "Miejscowosc": ["Kłodzko", "Łomża", "Nowy Sącz"],
    "Ulica": ["Lipowa", "Długa", "Żeglarska"], "NrDomu": ["12", "7A", "103"], "NrLokalu": ["4", "18"], "KodPocztowy": ["57-300", "18-400", "33-300"], "Poczta": ["Kłodzko", "Łomża"], "Gmina": ["Kłodzko", "Łomża"],
    "Powiat": ["kłodzki", "Łomża", "nowosądecki"], "Wojewodztwo": ["dolnośląskie", "podlaskie", "małopolskie"], "NazwaPozycji": ["zapasy w drodze", "oprogramowanie", "odpis aktualizujący", "należności sporne"],
    "NazwaKontrahenta": ["Drukarnia Akapit sp. z o.o.", "Sklep Rowerowy Szprycha", "Tartak Sosna S.A."], "NazwaDostawcy": ["Drukarnia Akapit sp. z o.o.", "Papiernia Celuloza S.A."], "KodUrzedu": ["0208"], "KodKraju": ["PL"],
    "Nazwa": ["nota.pdf", "informacja-dodatkowa.pdf"], "TytulPliku": ["nota.pdf"], "Email": ["biuro@example.com"], "Telefon": ["600000000"],
}


class Schemas:
    """The schemas of one kind of file."""

    def __init__(self, folder):
        self.types, self.elements, self.groups, self.attributes, self.root, self.spaces = {}, {}, {}, {}, None, {}
        for name in sorted(os.listdir(folder)):
            if not name.endswith(".xsd"):
                continue
            root = etree.parse(os.path.join(folder, name), etree.XMLParser(resolve_entities=False, no_network=True)).getroot()
            space = root.get("targetNamespace")
            self.spaces.setdefault(space, []).append(root)
            for part in root:
                where = {X + "simpleType": self.types, X + "complexType": self.types, X + "element": self.elements, X + "group": self.groups, X + "attributeGroup": self.groups, X + "attribute": self.attributes}.get(part.tag)
                if where is not None:
                    where.setdefault((space, part.get("name")), part)
                if part.tag == X + "element" and name.startswith("schemat-") and self.root is None:
                    self.root = part

    def key(self, name, at):
        prefix, _, local = name.rpartition(":")
        return at.nsmap.get(prefix or None), local

    def named(self, name, at):
        key = self.key(name, at)
        return None if key[0] == X[1:-1] else self.types.get(key)

    def checker(self):
        """A validator over copies in which every import points at all files of the namespace together."""
        with tempfile.TemporaryDirectory() as folder:
            names = {space: f"{i}.xsd" for i, space in enumerate(self.spaces)}

            def write(name, space, inside):
                with open(os.path.join(folder, name), "w") as file:
                    file.write(f'<xs:schema xmlns:xs="{X[1:-1]}" targetNamespace="{space}">{inside}</xs:schema>')

            for space, roots in self.spaces.items():
                write(names[space], space, "".join(f'<xs:include schemaLocation="{i}-{names[space]}"/>' for i in range(len(roots))))
                for i, root in enumerate(roots):
                    copy = etree.fromstring(etree.tostring(root))
                    for one in copy.findall(X + "include"):
                        copy.remove(one)
                    for one in list(copy.iter(X + "unique", X + "key", X + "keyref")):  # by chance the same country comes twice, and no page minds
                        one.getparent().remove(one)
                    for one in copy.findall(X + "import"):
                        if one.get("namespace") not in names:  # that of signatures
                            write("none.xsd", one.get("namespace"), '<xs:element name="Signature"/>')
                        one.set("schemaLocation", names.get(one.get("namespace"), "none.xsd"))
                    etree.ElementTree(copy).write(os.path.join(folder, f"{i}-{names[space]}"))
            return etree.XMLSchema(file=os.path.join(folder, names[self.root.getparent().get("targetNamespace")]))


class Official(Maker):
    """Goes through groups, references, extensions and attributes as well, which the schemas of KSeF do without."""

    def __init__(self, schemas, dice, whole, nice):
        super().__init__(schemas, dice, whole)
        self.nice, self.depth = nice, 0

    def times(self, part):
        if self.depth > 14 and part.get("minOccurs") == "0":
            return 0
        return super().times(part)

    def value(self, kind, at, name=None):
        if self.nice and name in NAMES:
            said = facets(self.schemas, kind, at)[1] if kind is not None else {}
            fine = [one for one in NAMES[name] if one in said.get("enumeration", [one]) and all(re.fullmatch(way, one) for way in said.get("pattern", [])) and len(one) <= int(said.get("maxLength", ["99"])[0])]
            if fine:
                return self.dice.choice(fine)
        if kind is None and at and at.rpartition(":")[2] == "base64Binary":
            import base64
            return base64.b64encode(self.dice.randbytes(self.dice.randrange(200, 3000))).decode()
        if kind is None and not at:
            return f"any {self.dice.randrange(10 ** 8)}"
        if kind is None and at and at.rpartition(":")[2] in ("anyURI", "NMTOKEN", "token", "normalizedString", "ID"):
            return f"x{self.dice.randrange(10 ** 8)}"
        if kind is None and at and at.rpartition(":")[2] in ("boolean",):
            return self.dice.choice(["true", "false"])
        if kind is not None and (union := kind.find(X + "union")) is not None and union.get("memberTypes"):
            name = self.dice.choice(union.get("memberTypes").split())
            return self.value(self.schemas.named(name, union), name)
        return super().value(kind, at)

    def draw(self, kind, at):
        base, said = facets(self.schemas, kind, at)
        if base == "gYear" and "enumeration" not in said:
            high = min([int(n[:4]) for n in said.get("maxInclusive", [])] + [2030])
            return str(self.dice.randint(max([int(n[:4]) for n in said.get("minInclusive", [])] + [min(2010, high)]), high))
        if base == "date" and (last := min([n[:10] for n in said.get("maxInclusive", [])] + ["2049"])) < "2022-02":
            first = max([n[:10] for n in said.get("minInclusive", [])] + ["1995-01-01"])
            low, high = datetime.date.fromisoformat(first), datetime.date.fromisoformat(last)
            return (low + datetime.timedelta(self.dice.randint(0, (high - low).days))).isoformat()
        if any("@" in one for one in said.get("pattern", [])):
            return f"office{self.dice.randrange(10 ** 6)}@example.com"
        text = super().draw(kind, at)
        for turn in range(300):
            if "enumeration" in said or all(re.fullmatch(one, text) for one in said.get("pattern", [])) and (not re.fullmatch(r"-?[0-9.]+", text) or self.between(float(text), said)):
                break
            text = fits(said["pattern"][turn % len(said["pattern"])], self.dice, 6) if "pattern" in said else str(self.dice.randint(0, 60))
        return text

    @staticmethod
    def between(number, said):
        return all(number >= float(n[:10]) for n in said.get("minInclusive", [])) and all(number <= float(n[:10]) for n in said.get("maxInclusive", [])) and all(number > float(n) for n in said.get("minExclusive", [])) and all(number < float(n) for n in said.get("maxExclusive", []))

    def of(self, part):
        if part.get("type"):
            return self.schemas.named(part.get("type"), part), part.get("type")
        kind = part.find(X + "complexType")
        return (kind if kind is not None else part.find(X + "simpleType")), None

    def space(self, part):
        return part.getroottree().getroot().get("targetNamespace")

    def content(self, part, into):
        """What a model says goes into an element."""
        if part.tag == X + "element":
            for _ in range(self.times(part)):
                self.element(part, into)
        elif part.tag == X + "group":
            for _ in range(self.times(part)):
                for one in self.schemas.groups[self.schemas.key(part.get("ref"), part)]:
                    self.content(one, into)
        elif part.tag in (X + "sequence", X + "all"):
            for _ in range(self.times(part)):
                for one in part:
                    self.content(one, into)
        elif part.tag == X + "choice":
            for _ in range(self.times(part)):
                ways = [one for one in part if one.tag != X + "annotation"]
                self.content(self.dice.choice(ways), into)

    def element(self, part, into):
        if part.get("ref"):
            key = self.schemas.key(part.get("ref"), part)
            if key not in self.schemas.elements:
                return None  # a signature
            part = self.schemas.elements[key]
        name = part.get("name")
        top = part.getparent().tag == X + "schema"
        local = top or part.getroottree().getroot().get("elementFormDefault") == "qualified"
        tag = f"{{{self.space(part)}}}{name}" if local else name
        made = etree.SubElement(into, tag) if into is not None else etree.Element(tag, nsmap={None: self.space(part)})
        kind, at = self.of(part)
        self.depth += 1
        if kind is None or kind.tag == X + "simpleType":
            made.text = part.get("fixed") or self.value(kind, at, name)
        else:
            self.fill(made, part, kind)
        self.depth -= 1
        return made

    def fill(self, made, part, kind):
        simple, rich = kind.find(X + "simpleContent"), kind.find(X + "complexContent")
        holder = kind
        if simple is not None or rich is not None:
            holder = next(one for one in (simple if simple is not None else rich) if one.tag in (X + "extension", X + "restriction"))
            base = self.schemas.named(holder.get("base"), holder)
            if simple is not None and (base is None or base.tag == X + "simpleType"):
                own = holder.find(X + "enumeration")
                made.text = part.get("fixed") or (own.get("value") if own is not None else self.value(base, holder.get("base"), part.get("name")))
            elif simple is not None and holder.tag == X + "restriction" and holder.find(X + "enumeration") is not None:
                self.fill(made, part, base)
                made.text = self.dice.choice([one.get("value") for one in holder.findall(X + "enumeration")])
            elif base is not None and holder.tag == X + "extension" or simple is not None:
                self.fill(made, part, base)
            if part.get("fixed"):
                made.text = part.get("fixed")
        for one in holder:
            if one.tag in (X + "attribute", X + "attributeGroup"):
                self.attribute(made, one)
            else:
                self.content(one, made)

    def attribute(self, made, one):
        if one.tag == X + "attributeGroup":
            for inner in self.schemas.groups[self.schemas.key(one.get("ref"), one)]:
                self.attribute(made, inner)
            return
        if one.tag != X + "attribute" or one.get("use") == "prohibited" or one.get("use") != "required" and not one.get("fixed") and self.dice.random() < 0.5:
            return
        name, use = one.get("name"), one
        if one.get("ref"):
            key = self.schemas.key(one.get("ref"), one)
            one = self.schemas.attributes[key]
            name = f"{{{key[0]}}}{key[1]}"
        kind, at = self.of(one)
        made.set(name, use.get("fixed") or one.get("fixed") or self.value(kind, at))


def main(folder, target, count):
    os.makedirs(target, exist_ok=True)
    for kind in sorted(os.listdir(folder)):
        if not os.path.isdir(os.path.join(folder, kind)):
            continue
        schemas = Schemas(os.path.join(folder, kind))
        if schemas.root is None:
            continue
        checker, bad, last = schemas.checker(), 0, None
        for i in range(count):
            for turn in range(60):
                maker = Official(schemas, random.Random(f"{kind}-{i}-{turn}"), i % 10 == 0, i % 10 == 1)
                maker.gaps = [0.15, 0.4, 0.7, 0.9][i % 4]
                made = maker.element(schemas.root, None)
                if checker.validate(made):
                    break
                bad, last = bad + 1, checker.error_log.last_error
            else:
                sys.exit(f"{kind}: {last}")
            etree.ElementTree(made).write(os.path.join(target, f"{kind}-{i:03}.xml"), encoding="UTF-8", xml_declaration=True)
        print(f"{kind}: {count} files, {bad} drawn again{f', the last for: {last.message[:200]}' if last is not None else ''}", flush=True)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 40)
