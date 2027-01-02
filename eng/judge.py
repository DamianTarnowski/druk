"""Shows what Druk made to programs that owe it nothing.

    DRUK_JUDGE=folder DRUK_FONTS=fonts DRUK_PICTURES=pictures DRUK_DRAWINGS=drawings dotnet run --project tests/Druk.Tests -c Release -f net11.0
    python eng/judge.py folder pictures            everything, and nothing may be missing
    python eng/judge.py --part folder [pictures]   whatever there is

    qpdf        the structure of every file
    veraPDF     PDF/A-2b, 2u, 2a, 3b, 3u and 3a, for files named so and for every file with a picture; PDF/UA-1 for all 2a and 3a
    Poppler     draws every file without a complaint; its text, attached files and the order to read things in are what went in
    Mustang     the electronic invoices, their XML and what the file says about it; 180 random ones by the rules of EN 16931, XRechnung and Basic, and broken ones, in which it
                has to find the rule that was broken; MUSTANG says where Mustang-CLI.jar is
    jsonschema  takes the schema for the answers of models and every random answer that Druk made pages of, and the schema has only what strict modes allow
    pikepdf     opens files with a password, and so do Poppler and PDFium; what is in them is what is in the same file without one; it also reads what files say about the
                part an AI had in them, and so does ExifTool where EXIFTOOL says where it is
    HarfBuzz    kerning of every pair of letters, ligatures, kinds of figures and small capitals
    cmark-gfm   random Markdown, which it turns into the same HTML; the Markdown that Druk makes of documents, in which it finds the words that Poppler finds in the PDF
    fontTools   outlines and widths of the glyphs in a file against the font they came from
    KSeF        nobody else is asked about the pages made of files of KSeF, but every value of the file has to be in the text that Poppler finds in the PDF, codes in the words
                of the Ministry's schema, and zxing-cpp reads QR codes that hold the hash which Python counts. DRUK_KSEF names a folder with the schemas and with files,
                for the tests and for the judge; see eng/make_ksef.py
    XSD         nobody else is asked about the pages made of official files by their schemas, but every value of the file has to be in the text that Poppler finds in the PDF,
                codes in the words that lxml finds in the schema, amounts as whole numbers between two spaces, and the files inside have to come out as they were. DRUK_XSD names
                a folder with one folder of schemas for every kind of file and the folder "given" with files of them, which eng/make_xsd.py makes from the schemas:
                python eng/make_xsd.py $DRUK_XSD $DRUK_XSD/given 40. The schema with the root element is called schemat-*.xsd, and what it imports lies beside it under any name.
                They are public under http://crd.gov.pl/wzor/, each as schemat.xsd with the addresses of the others in it: 2025/08/07/13817 (SFJINZ), 2025/08/07/13818 (SFJMAZ),
                2025/08/12/13821 (SFJMIZ), 2025/08/12/13822 (SFJOPZ), 2022/11/09/11890 (PIT-11), 2022/07/27/11655 (CIT-8), 2021/04/02/10568 (PIT-4R), 2021/01/12/10293 (VAT-UE),
                2019/02/11/7011 (PCC-3), 2025/12/19/14090 and 2021/12/27/11148 (JPK_V7M). https://www.gov.pl/web/kas/struktury-e-sprawozdan and
                https://www.podatki.gov.pl/e-deklaracje/dokumentacja-it/struktury-dokumentow-xml/ list them
    zxing-cpp   reads the QR codes and barcodes, as modules and from a page drawn by PDFium, and those for transfers on invoices
    PDFium      draws every picture; Pillow says how it should look; the size of every letter in a font
    resvg       says how the SVG files in the folder DRUK_DRAWINGS should look, words included; PDFium and Poppler draw what Druk made of them. It also draws the
                SVG in Word files, for Druk's own pixels to be compared with, and there zxing-cpp reads the barcodes.
                It draws the pages that Druk made as SVG as well, which have to look like PDFium's drawing of the PDF
    Pillow      opens the pages that Druk made as PNG, which have to look as PDFium and Poppler draw the PDF
    Skia        draws every emoji of Unicode by way of blackrenderer, HarfBuzz says that each is one glyph, and PDFium draws and reads what Druk made of them;
                DRUK_EMOJI says where emoji-test.txt from https://www.unicode.org/Public/emoji/ is
    ziamath     sets simple formulas with the same font, and signs stand as high and are as large; PDFium finds every letter of a formula at its place; HarfBuzz reads the
                same from the table MATH
    Pyphen      words divided by the same patterns
    LittleCMS   the colour profile against its own sRGB
    LibreOffice prints the Word files, and the text is the one in Druk's PDF; SOFFICE says where its soffice is. It accepts and rejects all changes in files with two versions
                in one (eng/judge_changes.py), after which they say what the new and the old one say, and the same in files that were opened and compared
    pyHanko     signatures: whole, by the right certificate, with the attributes of PAdES, and nothing suspicious added after them; so do pdfsig of Poppler and
                openssl cms, and none of the three may pass a file with a changed byte
    EU DSS      the level of every signature, PAdES-BASELINE-B or T; DSS says where its jars are, as a class path
    python-docx finds the headings, tables, sections and properties in the Word files, and Pillow sees the same pictures there

Needs qpdf, verapdf and Poppler on the path (or VERAPDF set), and pip install uharfbuzz fonttools pikepdf pypdfium2 zxing-cpp pyphen resvg-py pillow numpy python-docx cmarkgfm
pyhanko blackrenderer skia-python ziamath latex2mathml lxml jsonschema.
The jars of DSS 6.5 come from Maven Central: eu.europa.ec.joinup.sd-dss: dss-pades-pdfbox, dss-validation, dss-utils-apache-commons, dss-crl-parser-x509crl,
dss-policy-jaxb and dss-cms-object, and what they need. Java has to be a JDK.
"""
import glob
import json
import os
import re
import subprocess
import sys
import tempfile
import zipfile
from collections import Counter
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from importlib.util import find_spec
from multiprocessing import get_context
from pathlib import Path
from xml.etree import ElementTree

import numpy as np

WORKERS = min(8, len(os.sched_getaffinity(0)) if hasattr(os, "sched_getaffinity") else os.cpu_count() or 1)


def run(*command):
    done = subprocess.run([str(part) for part in command], capture_output=True)
    return done.returncode, (done.stdout + done.stderr).decode("utf-8", "replace")


def structure(file):
    code, said = run("qpdf", "--check", file)
    if code != 0 or "WARNING" in said:
        return f"qpdf: {file.name}: {said[-300:]}"
    done = subprocess.run(["pdftoppm", "-r", "30", str(file)], stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    if done.returncode or done.stderr:
        return f"Poppler: {file.name}: {done.returncode} {done.stderr[:300]}"
    return None


def archive(flavour, files):
    problems = []
    parts = [files[i::4] for i in range(4) if files[i::4]]
    with ThreadPoolExecutor(4) as pool:
        for part, (_, said) in zip(parts, pool.map(lambda part: run(os.environ.get("VERAPDF", "verapdf"), "--flavour", flavour, "--format", "text", "-v", *part), parts)):
            problems += [f"veraPDF {flavour}: {line}" for line in said.splitlines() if line and not line.startswith("PASS")]
            if (fine := sum(line.startswith("PASS ") for line in said.splitlines())) != len(part):
                problems.append(f"veraPDF {flavour}: {fine} files passed out of {len(part)}")
            passed.append(fine)
    return problems


passed = []


def attached(file):
    wanted = {one.name: one.read_bytes() for one in file.with_suffix("").iterdir()}
    with tempfile.TemporaryDirectory() as folder:
        code, said = run("pdfdetach", "-saveall", "-enc", "UTF-8", "-o", folder, file)
        found = {one.name: one.read_bytes() for one in Path(folder).iterdir()}
    if code or said or found != wanted:
        return f"attached: {file.name}: {code} {said[:200]} {sorted(name for name in wanted.keys() | found.keys() if wanted.get(name) != found.get(name))[:5]}"
    return None


def origin(file):
    """What a file says about the part an AI had in it: a PDF by pikepdf, and by ExifTool where EXIFTOOL says where it is, a Word file by its custom properties."""
    import pikepdf

    source, system = file.with_suffix(".txt").read_text("utf-8").split("\n")
    wanted = {name: value for name, value in (("DigitalSourceType", source), ("AISystemUsed", system)) if value}
    if file.suffix == ".docx":
        with zipfile.ZipFile(file) as package:
            answers = {"docx": {one.get("name"): one[0].text for one in ElementTree.fromstring(package.read("docProps/custom.xml"))}}
    else:
        with pikepdf.open(file) as pdf, pdf.open_metadata() as said:
            space = "{http://iptc.org/std/Iptc4xmpExt/2008-02-29/}"
            answers = {"pikepdf": {name: said[space + name] for name in ("DigitalSourceType", "AISystemUsed") if space + name in said}}
        if os.environ.get("EXIFTOOL"):
            code, told = run(os.environ["EXIFTOOL"], "-json", "-n", "-XMP-iptcExt:all", file)
            answers["ExifTool"] = {name: value for name, value in json.loads(told)[0].items() if name != "SourceFile"} if code == 0 else told
    return [f"origin: {file.name}: {who} read {found}, not {wanted}" for who, found in answers.items() if found != wanted]


def answers(schema):
    """The schema for the answers of models: a schema by jsonschema, one that strict modes take, and one that says yes to every answer Druk read and no to a changed one."""
    import jsonschema

    problems, counts = [], {"properties": 0, "unions": 0, "letters": 0, "depth": 0}
    rules = json.loads(schema.read_text("utf-8"))
    jsonschema.Draft202012Validator.check_schema(rules)

    def walk(one, path, depth):
        # What OpenAI, Anthropic and Google document for their strict modes at the end of 2026, all at once.
        if other := set(one) - {"type", "description", "properties", "required", "additionalProperties", "items", "enum", "anyOf"}:
            problems.append(f"{path}: {sorted(other)}")
        counts["depth"] = max(counts["depth"], depth)
        counts["unions"] += "anyOf" in one or isinstance(one.get("type"), list)
        counts["letters"] += sum(len(str(value)) for value in one.get("enum", []))
        if "anyOf" in one and set(one) - {"anyOf", "description"}:
            problems.append(f"{path}: something beside anyOf")
        if "properties" in one:
            if one.get("additionalProperties") is not False or list(one["properties"]) != one.get("required"):
                problems.append(f"{path}: not closed, or not everything required")
            counts["properties"] += len(one["properties"])
            counts["letters"] += sum(map(len, one["properties"]))
        for name, inside in one.get("properties", {}).items():
            walk(inside, f"{path}.{name}", depth + 1)
        for i, inside in enumerate(one.get("anyOf", [])):
            walk(inside, f"{path}|{i}", depth)
        if "items" in one:
            walk(one["items"], f"{path}[]", depth + 1)

    walk(rules, "$", 1)
    if counts["depth"] > 10 or counts["properties"] > 5000 or counts["unions"] > 16 or counts["letters"] > 120_000 or rules.get("type") != "object":
        problems.append(f"too much for a strict mode: {counts}")
    judge, read = jsonschema.Draft202012Validator(rules), 0
    for file in sorted(schema.parent.glob("*.json")):
        if file == schema:
            continue
        answer = json.loads(file.read_text("utf-8"))
        read += 1
        problems += [f"{file.name}: {one.json_path}: {one.message[:200]}" for one in judge.iter_errors(answer)][:2]
        for wrong in ({**answer, "more": 1}, {name: value for name, value in answer.items() if name != "notes"}, {**answer, "blocks": answer["blocks"] + [{"type": "picture"}]}):
            if judge.is_valid(wrong):
                problems.append(f"{file.name}: the schema takes what it should not")
    if read < 1000:
        problems.append(f"only {read} answers")
    return [f"answers: {one}" for one in problems]


def spoken(file):
    """The Markdown attached to a document, as cmark-gfm understands it, against the words that Poppler finds in the document in the order of its structure."""
    import html

    import cmarkgfm
    import pikepdf
    from cmarkgfm.cmark import Options

    with pikepdf.open(file) as pdf:
        relation = str(pdf.attachments["document.md"].obj.get("/AFRelationship"))
        said = pdf.attachments["document.md"].get_file().read_bytes().decode("utf-8")
    page = cmarkgfm.github_flavored_markdown_to_html(said, options=Options.CMARK_OPT_FOOTNOTES | Options.CMARK_OPT_UNSAFE)
    page = re.sub(r'<sup class="footnote-ref">.*?</sup>|<a [^>]*class="footnote-backref".*?</a>|<!--.*?-->', " ", page, flags=re.S)
    code, found = run("pdfinfo", "-struct-text", file)
    found = "\n".join(re.findall(r'^ *"(.*)"$', found, re.M))
    # Numbers of points are only counted in Markdown, and Poppler loses a space now and then.
    a, b = ("".join(re.findall(r"[^\W\d_]", value)) for value in (html.unescape(re.sub("<[^>]*>", "", page)), found))
    problems = [] if relation == "/Alternative" and not code else [f"spoken: {file.name}: {code}, attached as {relation}"]
    if file.stem.startswith("sample"):
        # What is drawn is told in other words, and three samples are little else.
        if file.stem.split("-")[1] in ("charts", "formulas", "graphics", "answer"):
            return problems
        a, b = (Counter(re.findall(r"[^\W\d_]{3,}", value)) for value in (html.unescape(re.sub("<[^>]*>", " ", page)), found))
        if (lost := sum((b - a).values())) * 100 > sum(b.values()):
            problems.append(f"spoken: {file.name}: {lost} of {sum(b.values())} words are not in the text, such as {list(b - a)[:8]}")
    elif a != b and ('class="footnotes"' not in page or sorted(a) != sorted(b)):  # notes stand at the end there
        at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), min(len(a), len(b)))
        problems.append(f"spoken: {file.name}: from letter {at} of {len(a)}: {a[max(0, at - 10):at + 30]!r} is {b[max(0, at - 10):at + 30]!r} in the document")
    return problems


def invoice(file):
    code, said = run("java", "-jar", os.environ["MUSTANG"], "--action", "validate", "--source", file, "--disable-file-logging")
    answers = re.findall(r'<summary status="(\w+)"', said)  # of the PDF, of the XML and of both
    return None if code == 0 and answers == ["valid"] * 3 else f"Mustang: {file.name}: {code} {answers} {re.findall('<error.*', said)[:3]}"


def invoices(folder):
    """The XML of many invoices at once. Those in the folder "wrong" are named after the rule that each of them breaks."""
    wrong = folder.name == "wrong"
    code, said = run("java", "-jar", os.environ["MUSTANG"], "--action", "validateExpectInvalid" if wrong else "validateExpectValid", "-d", folder, "--disable-file-logging")
    problems, before, seen = [], [], set()
    for line in said.splitlines():
        if not (tested := re.search(r"Testing file \d+: +\w+ \((.*)\)", line)):
            before.append(line)
            continue
        file, about = Path(tested[1]), "\n".join(before)
        errors = re.findall(r"Error \d+:\s*(.*)", about)
        # The schemas before Factur-X 1.08 want ApplicableHeaderTradeDelivery even when there is nothing to put in it, and one newer rule would rather not see it.
        warnings = [one for one in re.findall(r"Warning \d+:\s*(.*)", about) if "PEPPOL-EN16931-R008" not in one]
        if not re.search("XML:invalid" if wrong else "XML:valid", about) or not re.search("EN16931-CII-validation.xslt.*Applying Schematron" if not seen else "Applying Schematron", about, re.S):
            problems.append(f"Mustang: {folder.name}/{file.name}: not said to be {'wrong' if wrong else 'right'}")
        if wrong and not any(f"[{file.stem}]" in one for one in errors) or not wrong and errors + warnings:
            problems.append(f"Mustang: {folder.name}/{file.name}: {(errors + warnings)[:2]}")
        seen.add(file.name)
        before = []
    if missed := {one.name for one in folder.glob("*.xml")} - seen:
        problems.append(f"Mustang: {folder.name}: {len(missed)} files not looked at, such as {min(missed)}: {code} {said[-300:]}")
    return problems


def transfers(file):
    """The QR code for the transfer, read from the pages as a telephone would."""
    import pypdfium2
    import zxingcpp

    wanted = file.with_suffix(".txt").read_text("utf-8")
    found = [one.text for page in pypdfium2.PdfDocument(file) for one in zxingcpp.read_barcodes(page.render(scale=3).to_pil(), formats=zxingcpp.BarcodeFormat.QRCode)]
    return None if found == [wanted] * bool(wanted) else f"transfer: {file.name}: {wanted!r} became {found}"


KSEF_CODES = {"FormaPlatnosci": "TFormaPlatnosci", "RodzajTransportu": "TRodzajTransportu", "OpisLadunku": "TLadunek", "TypKorekty": "TTypKorekty", "Rola": "TRolaPodmiotu3", "RolaPU": "TRolaPodmiotuUpowaznionego",
              "StatusInfoPodatnika": "TStatusInfoPodatnika", "RachunekWlasnyBanku": "TRachunekWlasnyBanku", "KodKraju": "TKodKraju"}
# The schema needs many words for the accounts, and some of its countries go by an abbreviation, an old name or an English one.
KSEF_SHORTER = {("KodKraju", "AX"): "Wyspy Alandzkie", ("KodKraju", "FJ"): "Fidżi", ("KodKraju", "MK"): "Macedonia Północna", ("KodKraju", "UM"): "Dalekie Wyspy Mniejsze Stanów Zjednoczonych",
                ("KodKraju", "GS"): "Południowa Georgia i Południowe Wyspy Sandwich", ("KodKraju", "CF"): "Republika Środkowoafrykańska", ("KodKraju", "VI"): "Wyspy Dziewicze (USA)", ("KodKraju", "VG"): "Wyspy Dziewicze (W.B.)",
                ("RachunekWlasnyBanku", "1"): "do rozliczeń z tytułu nabywanych wierzytelności pieniężnych", ("RachunekWlasnyBanku", "2"): "do pobrania należności od nabywcy i przekazania jej dostawcy",
                ("RachunekWlasnyBanku", "3"): "w ramach gospodarki własnej, niebędący rachunkiem rozliczeniowym"}
# What a mark says in words, where the name of the field means nothing to a reader. None is for marks that say nothing that is not seen anyway.
KSEF_MARKS = {
    "P_16": "Metoda kasowa", "P_17": "Samofakturowanie", "P_18": "Odwrotne obciążenie", "P_18A": "Mechanizm podzielonej płatności", "P_23": "trójstronna", "P_19": "Zwolnienie z VAT", "P_19N": None, "P_22N": None,
    "P_PMarzyN": None, "P_22": "nowych środków transportu", "P_42_5": "art. 42 ust. 5", "P_PMarzy": "Procedura marży", "P_PMarzy_2": "marży dla biur podróży", "P_PMarzy_3_1": "marży – towary używane",
    "P_PMarzy_3_2": "marży – dzieła sztuki", "P_PMarzy_3_3": "marży – przedmioty kolekcjonerskie i antyki", "FP": "Faktura do paragonu", "TP": "powiązania między nabywcą a sprzedawcą",
    "ZwrotAkcyzy": "Zwrot podatku akcyzowego dla rolników", "BrakID": "Bez identyfikatora podatkowego", "JST": "jednostki podrzędnej JST", "GV": "członka grupy VAT", "Zaplacono": "Zapłacono",
    "PodmiotPosredniczacy": "podmiot pośredniczący", "P_12_Zal_15": "z załącznika nr 15", "P_12Z_Zal_15": "z załącznika nr 15", "StanPrzed": "przed", "StanPrzedZ": "przed", "NrKSeFN": "poza KSeF", "NrKSeFZN": "poza KSeF",
    "NrKSeF": None, "RolaInna": None, "PlatnoscInna": None, "TransportInny": None, "LadunekInny": None,
}
KSEF_KINDS = {"VAT": "Faktura VAT", "KOR": "Faktura korygująca", "ZAL": "Faktura zaliczkowa", "ROZ": "Faktura rozliczeniowa", "UPR": "Faktura uproszczona", "KOR_ZAL": "Korekta faktury zaliczkowej", "KOR_ROZ": "Korekta faktury rozliczeniowej"}
KSEF_RATES = {"0 KR": "0%", "0 WDT": "0% WDT", "0 EX": "0% eksport", "zw": "zw.", "np": "np.", "np I": "np. I", "np II": "np. II"}


def ksef_words(folder):
    """The words that the schemas in a folder have for their codes: {type: {code: words}}."""
    from lxml import etree

    space, words = "{http://www.w3.org/2001/XMLSchema}", {}
    for path in sorted(Path(folder).rglob("*.xsd")):
        for kind in etree.parse(path).getroot().iterfind(space + "simpleType"):
            for one in kind.iter(space + "enumeration"):
                words.setdefault(kind.get("name"), {}).setdefault(one.get("value"), " ".join("".join(one.itertext()).split()))
    return words


def ksef(job):
    """Every value of the file is on the pages, as a reader finds it there, and the QR codes say what the rules of KSeF want."""
    import base64
    import datetime
    import hashlib

    import pypdfium2
    import zxingcpp
    from lxml import etree

    file, words = job
    data, about = file.with_suffix(".xml").read_bytes(), json.loads(file.with_suffix(".json").read_text("utf-8"))
    root = etree.fromstring(data, etree.XMLParser(resolve_entities=False, no_network=True, remove_comments=True, remove_pis=True))
    problems = [f"not shown: {where}" for where in about["Unshown"] if not where.startswith("{")]

    def tight(said):
        return re.sub(r"[\s\u00ad]", "", said).lower()

    said = subprocess.run(["pdftotext", "-raw", "-enc", "UTF-8", str(file), "-"], capture_output=True).stdout.decode()
    # A text that goes on on the next page has the foot of that page in the middle of it, which is drawn first. So it is read once without and once with the feet.
    page = "\0".join(tight(one) for one in ("".join(re.sub(r"^.{0,400}?(Strona|Page)\s+\d+\s*/\s*\d+", "", one, count=1, flags=re.S) for one in said.split("\f")), said))

    def there(value):
        # Columns that go on on the next page do so in turn, and then only the words are together.
        return tight(value) in page or len(value) > 30 and all(tight(word) in page for word in value.split())

    def number(value):
        below, value = value.startswith("-"), value.lstrip("-")
        whole, _, rest = value.partition(".")
        ways = {rest, rest.rstrip("0"), rest.rstrip("0").ljust(2, "0")}
        return any(("\u2212" if below else "") + whole + ("," + way if way else "") in page for way in ways)

    def day(value):
        ways = "%Y-%m-%d" if about["Both"] else "%d.%m.%Y"
        return datetime.date.fromisoformat(value[:10]).strftime(ways)

    count = 0
    for one in root.iter():
        if len(one) or not (value := " ".join((one.text or "").split())) or not str(one.tag).startswith("{" + root.nsmap[root.prefix]):
            continue
        name = etree.QName(one).localname
        count += 1
        if (name == "SumaOdliczen" or etree.QName(one.getparent()).localname == "Odliczenia" and name == "Kwota") and float(value):
            value = value[1:] if value[0] == "-" else "-" + value  # what is taken off stands on the page with a minus
        if name in KSEF_MARKS and value in "12":
            fine = value == "2" or KSEF_MARKS[name] is None or there(KSEF_MARKS[name])
        elif name == "ZnacznikZaplatyCzesciowej":
            fine = there({"1": "w części", "2": "w całości, w częściach"}[value])
        elif name == "RodzajFaktury":
            fine = there(KSEF_KINDS[value])
        elif name in ("P_12", "P_12Z"):
            fine = there(KSEF_RATES.get(value, value if value == "oo" else value + "%"))
        elif name in KSEF_CODES:
            # The schema goes on to say when each code is used, and that is not for the reader of an invoice.
            wanted = KSEF_SHORTER.get((name, value)) or words[KSEF_CODES[name]][value].split(" - w przypadku")[0].replace(" - ", " – ")
            fine = there(wanted)
        elif name in ("KodWaluty", "WariantFormularza"):
            fine = value == "PLN" or there(value)
        elif re.fullmatch(r"\d{4}-\d\d-\d\d", value):
            fine = there(day(value)) or there(value)
        elif re.match(r"\d{4}-\d\d-\d\dT", value):
            fine = there(day(value) + re.split(r"[Z+-]", value[11:])[0]) or there(value)
        elif re.fullmatch(r"-?\d+(\.\d+)?", value):
            fine = number(value) or there(value)
        else:
            fine = there(value)
        if not fine:
            problems.append(f"{name} = {value[:80]!r} is not on the pages")
    if count < 10:
        problems.append(f"only {count} values")

    if etree.QName(root).localname == "Faktura":
        find = {etree.QName(one).localname: one.text for one in reversed(list(root.iter())) if isinstance(one.tag, str)}
        hashed = base64.urlsafe_b64encode(hashlib.sha256(data).digest()).decode().rstrip("=")
        issued = datetime.date.fromisoformat(find["P_1"].strip()[:10]).strftime("%d-%m-%Y")
        nip = next(one.text.strip() for one in root.iter() if etree.QName(one).localname == "NIP")
        wanted = [f"https://{about['Host']}.ksef.mf.gov.pl/invoice/{nip}/{issued}/{hashed}"] + ([about["CertificateLink"]] if about["CertificateLink"] else [])
        with pypdfium2.PdfDocument(file) as pages:
            found = [one.text for number in range(len(pages)) if number == 0 or about["CertificateLink"] for one in zxingcpp.read_barcodes(pages[number].render(scale=3).to_pil(), formats=zxingcpp.BarcodeFormat.QRCode)]
        if sorted(found) != sorted(wanted):
            problems.append(f"QR codes: {found} instead of {wanted}")
        if not there(wanted[0]) or not there(about["Below"]) or about["CertificateLink"] and not there("CERTYFIKAT"):
            problems.append("the link or what belongs below a code is missing")
    with tempfile.TemporaryDirectory() as folder:
        run("pdfdetach", "-saveall", "-enc", "UTF-8", "-o", folder, file)
        if [one.read_bytes() for one in Path(folder).iterdir()] != [data]:
            problems.append("the file inside is not the one that was read")
    return [f"KSeF: {file.name}: {problem}" for problem in problems]




def official_words(folder):
    """What the schemas in a folder say that values mean: {name of the element or attribute: {value: [words]}}, by going from every declaration to its type."""
    from lxml import etree

    space = "{http://www.w3.org/2001/XMLSchema}"
    types, declared, meant = {}, [], {}
    for path in sorted(Path(folder).glob("*.xsd")):
        root = etree.parse(path, etree.XMLParser(resolve_entities=False, no_network=True)).getroot()
        for kind in root.iterfind("*"):
            if kind.tag in (space + "simpleType", space + "complexType"):
                types[root.get("targetNamespace"), kind.get("name")] = kind
        declared += list(root.iter(space + "element", space + "attribute"))

    def words(node):
        return " ".join("".join(one.itertext()) for one in node.iterfind(f"{space}annotation/{space}documentation"))

    def base(node, name):
        prefix, _, local = name.rpartition(":")
        return types.get((node.nsmap.get(prefix or None), local))

    known = {}
    for one in declared:
        if not one.get("name"):
            continue
        said = known.setdefault(one.get("name"), {})
        kind = base(one, one.get("type")) if one.get("type") else one.find(space + "simpleType")
        if kind is None:
            kind = one.find(space + "complexType")
        todo, seen = [kind], set()
        while todo:
            kind = todo.pop()
            if kind is None or kind in seen:
                continue
            seen.add(kind)
            content = kind.find(space + "simpleContent")
            for cut in (kind if content is None else content).iterfind("*"):
                if cut.tag in (space + "restriction", space + "extension"):
                    for value in cut.iterfind(space + "enumeration"):
                        said.setdefault(value.get("value"), []).append(words(value))
                    todo += [base(cut, cut.get("base"))] if cut.get("base") else [cut.find(space + "simpleType")]
                elif cut.tag == space + "union":
                    todo += list(cut.iterfind(space + "simpleType")) + [base(cut, name) for name in (cut.get("memberTypes") or "").split()]
        # Some say it with the field: "1 - yes, 2 - no".
        about = " ".join(words(one).split())
        for number, meaning in re.findall(r"(?<![\w.])(\d{1,2})\s*[-–=]\s*(\D.*?)(?=[,;.]?\s*\(?\d{1,2}\s*[-–=]\s*\D|$)", about):
            said.setdefault(number, []).append(meaning)
        meant.setdefault(one.get("name"), []).append(about)
    return known, meant


OFFICIAL_ADDRESS = "KodKraju Wojewodztwo Powiat Gmina Ulica NrDomu NrLokalu Miejscowosc KodPocztowy Poczta".split()


def official(job):
    """Every value of an official file is on the pages, and the files inside come out."""
    import base64
    import datetime

    from lxml import etree

    file, words = job
    data, about = file.with_suffix(".xml").read_bytes(), json.loads(file.with_suffix(".json").read_text("utf-8"))
    root = etree.fromstring(data, etree.XMLParser(resolve_entities=False, no_network=True, remove_comments=True, remove_pis=True, huge_tree=True))
    problems = [f"not shown: {what}" for what in about["Unshown"]] + [f"not known: {what}" for what in about["Unknown"]]
    known, meant = words.get(about["Kind"], ({}, {}))

    def tight(said):
        return re.sub(r"[\s\u00ad]", "", said).lower()

    said = subprocess.run(["pdftotext", "-raw", "-enc", "UTF-8", str(file), "-"], capture_output=True).stdout.decode()
    # A text that goes on on the next page has the foot of that page in the middle of it, which is drawn first. So it is read once without and once with the feet.
    feet = "".join(re.sub(r"^.{0,400}?(Strona|Page)\s+\d+\s*/\s*\d+", "", one, count=1, flags=re.S) for one in said.split("\f"))
    page = "\0".join(tight(one) for one in (feet, said))
    # A number is a word, or a word of up to three digits and words of three behind it. An amount of the file has to be one and not only a part of one.
    parts, apart = [one.rstrip(";") for one in said.split()], set()
    for i, one in enumerate(parts):
        apart.add(one)
        if re.fullmatch(r"\u2212?\d{1,3}", one):
            for more in parts[i + 1:i + 8]:
                if not re.fullmatch(r"\d{3}(,\d+)?", more):
                    break
                one += more
                apart.add(one)

    def there(value):
        # Columns that go on on the next page do so in turn, and then only the words are together.
        return tight(value) in page or len(value) > 20 and all(tight(word) in page for word in value.split())

    point, group = (".", ",") if about["English"] else (",", "")

    def number(value):
        below, value = value.startswith("-"), value.lstrip("+-")
        whole, _, rest = value.partition(".")
        whole = f"{int(whole):,}".replace(",", group).rjust(len(whole), "0") if group and whole == str(int(whole)) else whole
        return any(("\u2212" if below else "") + whole + (point + way if way else "") in apart for way in {rest, rest.ljust(2, "0")})

    def day(value):
        date = datetime.date.fromisoformat(value[:10])
        return f"{date.day} {date:%B} {date.year}" if about["English"] else f"{date:%d.%m.%Y}"

    def fine(name, value):
        if value in known.get(name, {}) and any(there(one) for one in known[name][value] if one.strip()):
            return True
        if any(one.startswith("Wartość 1 oznacza") for one in meant.get(name, [])) or name in known and value in known[name] and value in ("1", "2") and (name, value) != ("", ""):
            return there("yes" if about["English"] else "tak") or there(value)
        if re.fullmatch(r"\d{4}-\d\d-\d\d", value):
            return there(day(value)) or there(value)
        if re.match(r"\d{4}-\d\d-\d\dT", value):
            return there(day(value) + re.split(r"[Z+-]", value[11:])[0]) or there(value)
        if re.fullmatch(r"[-+]?\d+(\.\d+)?", value) and (number(value) or value in apart):
            return True
        return there(value) and not re.fullmatch(r"-?\d+\.\d+", value)  # an amount is more than a part of another one

    count, files = 0, []
    for one in root.iter():
        name = etree.QName(one).localname
        value = " ".join((one.text or "").split())
        for key, its in one.attrib.items():
            key = etree.QName(key)
            if key.localname == "poz" and name in OFFICIAL_ADDRESS:
                continue  # an address is one field, without the numbers of its parts
            if its.strip() and key.namespace != "http://www.w3.org/2001/XMLSchema-instance" and not fine(key.localname, " ".join(its.split())):
                problems.append(f"@{key.localname} = {its[:80]!r} is not on the pages")
        if len(one) or not value:
            continue
        count += 1
        if name in ("Zawartosc", "zawartosc") and len(value) > 60:
            files.append(base64.b64decode(value))
            value = f"{len(files[-1]):,}".replace(",", group)
        if not fine(name, value):
            problems.append(f"{name} = {value[:80]!r} is not on the pages")
    if count < 5:
        problems.append(f"only {count} values")
    if [len(one) for one in files] != [one["Length"] for one in about["Files"]]:
        problems.append(f"{len(about['Files'])} files are told, and there are {len(files)}")
    with tempfile.TemporaryDirectory() as folder:
        run("pdfdetach", "-saveall", "-enc", "UTF-8", "-o", folder, file)
        if sorted(one.read_bytes() for one in Path(folder).iterdir()) != sorted([data, *files]):
            problems.append("the files inside are not those that were read")
    return [f"XSD: {file.name}: {problem}" for problem in problems]


def text(file):
    wanted = file.with_suffix(".txt").read_text("utf-8")
    layout = ["-layout"] if file.stem == "prose" else []  # otherwise Poppler takes away every hyphen at the end of a line
    code, found = run("pdftotext", "-enc", "UTF-8", *layout, file, "-")
    if code:
        return f"text: {file.name}: {code} {found[:200]}"
    # The long lists of characters are read without spaces; in prose the spaces count, and a hyphen at the end of a line is not part of the word.
    if file.stem == "prose":
        found = re.sub(r"(nie|za|po|mi|naj)-\n\s*", r"\1", re.sub(r"(Kowalska-)\n\s*", r"\1", found.replace("\f", "")))
        a, b = (" ".join(value.replace("\u00ad", "").split()) for value in (wanted, found))
    else:
        a, b = (re.sub(r"\s", "", value) for value in (wanted, found))
    if a != b:
        at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), min(len(a), len(b)))
        return f"text: {file.name}: from character {at}: {a[at:at + 20]!r} became {b[at:at + 20]!r}"
    return None


def reading(file):
    """The words of a document as they come when its structure is read, whatever pages and columns they stand in. Poppler loses a space now and then, so letters count."""
    code, said = run("pdfinfo", "-struct-text", file)
    found = re.sub("[^a-z]", "", "".join(re.findall(r'^ *"(.*)"$', said, re.M)))
    wanted = re.sub(r"\s", "", file.with_suffix(".txt").read_text("utf-8"))
    if code or found != wanted:
        at = next((i for i, (x, y) in enumerate(zip(wanted, found)) if x != y), min(len(wanted), len(found)))
        return f"reading: {file.name}: {code}: from letter {at}: {wanted[at:at + 12]!r} became {found[at:at + 12]!r}"
    return None


def office(files):
    """Text of Word files as LibreOffice prints them against the PDF files that Druk made of the same documents."""
    problems = []
    with tempfile.TemporaryDirectory() as folder:
        for start in range(0, len(files), 40):
            part = files[start:start + 40]
            code, said = run(os.environ["SOFFICE"], f"-env:UserInstallation={(Path(folder) / 'profile').as_uri()}", "--headless", "--convert-to", "pdf", "--outdir", folder, *part)
            if code:
                problems.append(f"LibreOffice: {code} {said[-300:]}")
        for file in files:
            printed = Path(folder) / f"{file.stem}.pdf"
            if not printed.exists():
                problems.append(f"LibreOffice: {file.name} was not printed")
                continue
            repeats = file.with_suffix(".repeats")
            repeats = [letters(line) for line in repeats.read_text("utf-8").splitlines()] if repeats.exists() else []
            # In the order in which it is drawn, because each of the two would put columns together again in its own way.
            a, b = (letters(run("pdftotext", "-raw", "-enc", "UTF-8", one, "-")[1]) for one in (file.with_suffix(".pdf"), printed))
            b = b.replace("**", "*")  # it puts a mark of one's own before a note once more
            for line in filter(None, repeats):
                a, b = (value.replace(line, "\0", 1).replace(line, "").replace("\0", line) for value in (a, b))
            notes = file.with_suffix(".notes")  # at the end of both, wherever they stand
            for line in filter(None, (letters(line) for line in notes.read_text("utf-8").splitlines()) if notes.exists() else []):
                a, b = (value.replace(line, "", 1) + line if line in value else value for value in (a, b))
            # A number of a page in the text is written in figures there, even when Word has that of the page in Roman numerals.
            if len(a) != len(b) or any(x != y and x + y != "I1" for x, y in zip(a, b)):
                at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), min(len(a), len(b)))
                problems.append(f"LibreOffice: {file.name}: from character {at} of {len(a)}: {a[max(0, at - 10):at + 30]!r} became {b[max(0, at - 10):at + 30]!r}")
    return problems


def versions(folder, known, labels=True):
    """
    Word files with two versions in one: LibreOffice accepts or rejects everything, and then they say what the new or the old one says, numbers of lists included.
    Where the last paragraph before a table or before the end goes, LibreOffice leaves an empty one, whichever way the file says it. Word does not. So those are passed over.
    """
    def said_in(file, labels):
        lines = (line.strip() for line in file.read_text("utf-8-sig").replace("\u00a0", " ").replace("\u200d", "").splitlines())
        if not labels:  # only words are compared, so a new version may count otherwise
            lines = (re.sub(r"^(((\d+\.)+\d*|\w\)|[•◦–-])\s*)+", "", line) for line in lines)
        return " ".join(" ".join(line for line in lines if not re.fullmatch(r"(\d+\.|\w\)|[•–-])?", line)).split())

    files = sorted(folder.glob("*.both.docx"))
    problems = []
    with tempfile.TemporaryDirectory() as out:
        left = files
        for attempt in range(3):  # LibreOffice falls over now and then, so it is started again for what is left; a file it never gets through stays a mistake
            code, said = run(Path(os.environ["SOFFICE"]).resolve().parent / "python", Path(__file__).with_name("judge_changes.py"), out, *left)
            left = [file for file in left if not (Path(out) / f"{file.name.split('.')[0]}.old.txt").exists()]
            if not code or not left:
                break
            print(f"LibreOffice fell over before {left[0].name} and {'is started again' if attempt < 2 else 'is left alone'}: {said[-200:]}")
        if left:
            problems.append(f"LibreOffice: {code} {said[-300:]}")
        for file in files:
            name = file.name.split(".")[0]
            for kind in ("new", "old"):
                made, wanted = Path(out) / f"{name}.{kind}.made.txt", Path(out) / f"{name}.{kind}.txt"
                if not made.exists() or not wanted.exists():
                    problems.append(f"changes: {name}: {kind}: not written")
                    continue
                a, b = said_in(wanted, labels or kind == "old"), said_in(made, labels or kind == "old")
                if (name, kind) in known:
                    if a == b:
                        problems.append(f"changes: {name}: {kind}: is right by now, so it need not be passed over because {known[name, kind]}")
                elif a != b:
                    at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), min(len(a), len(b)))
                    problems.append(f"changes: {name}: {kind}: from character {at} of {len(a)}: {a[max(0, at - 30):at + 30]!r} became {b[max(0, at - 30):at + 30]!r}")
    return problems


VERSIONS_KNOWN = {  # Word 16 has all of them right
    ("any-0", "old"): "LibreOffice counts the points of a list otherwise after it has put two paragraphs together",
    ("any-12", "old"): "LibreOffice counts the points of a list otherwise after it has put two paragraphs together",
    ("any-18", "old"): "LibreOffice makes the paragraph after a list that goes a point of it",
    ("any-77", "old"): "LibreOffice loses a space where two paragraphs become one",
    ("any-101", "old"): "the list has dots now instead of numbers, and how things look is taken from the new version",
}
REVISED_KNOWN = {name: why for name, why in VERSIONS_KNOWN.items() if name in (("any-12", "old"), ("any-77", "old"))}
REVISED_KNOWN["any-98", "new"] = "only words are compared, so a point of a list with nothing in it keeps the number it had"


def letters(said):
    """Text without spaces and hyphens, which fall differently when lines do, and without the dots that fill a line, of which there are more or fewer."""
    return re.sub(r"[.\s\u00ad\u2010\u2011\ufffe-]", "", said)


def word(file):
    import docx

    wanted = json.loads(file.with_suffix(".json").read_text("utf-8"))
    document = docx.Document(str(file))
    found = {
        "title": document.core_properties.title,
        "author": document.core_properties.author,
        "headings": [{"level": int(one.style.name[-1]), "text": one.text.replace("\u00a0", " ")} for one in document.paragraphs if re.fullmatch(r"[Hh]eading \d", one.style.name)],
        "tables": [{"rows": len(one.rows), "columns": len(one.columns)} for one in document.tables if one.style is None or one.rows],
        "sections": [{"width": one.page_width.pt, "height": one.page_height.pt} for one in document.sections if one.start_type != 0],  # one that goes on on the same page is there for columns
    }
    problems = [f"python-docx: {file.name}: {name}: {found[name]} not {wanted[name]}" for name in ("title", "author", "headings") if found[name] != wanted[name]]
    left = iter(found["tables"])  # rows of blocks are tables as well
    if not all(one in left for one in wanted["tables"]):
        problems.append(f"python-docx: {file.name}: tables: {found['tables']} without {wanted['tables']}")
    if len(found["sections"]) != len(wanted["sections"]) or any(abs(a[side] - b[side]) > 0.03 for a, b in zip(found["sections"], wanted["sections"]) for side in a):
        problems.append(f"python-docx: {file.name}: sections: {found['sections']} not {wanted['sections']}")
    return problems


def figures(job):
    """The pictures in a Word file against the ones they were made from. How they are turned is said beside them."""
    file, source = job
    import io
    import zipfile
    from xml.etree import ElementTree

    from PIL import Image, ImageOps

    space = {"wp": "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing", "a": "http://schemas.openxmlformats.org/drawingml/2006/main"}
    problems = []
    with zipfile.ZipFile(file) as package:
        links = {one.get("Id"): one.get("Target") for one in ElementTree.fromstring(package.read("word/_rels/document.xml.rels"))}
        for inline in ElementTree.fromstring(package.read("word/document.xml")).iterfind(".//wp:inline", space):
            name = inline.find("wp:docPr", space).get("descr")
            blip, frame = inline.find(".//a:blip", space), inline.find(".//a:xfrm", space)
            with Image.open(source / name) as wanted, Image.open(io.BytesIO(package.read("word/" + links[blip.get("{http://schemas.openxmlformats.org/officeDocument/2006/relationships}embed")]))) as found:
                deep = wanted.mode.startswith("I")
                if deep and not found.mode.startswith("I"):  # 16 bits became 8
                    a, b = (np.asarray(wanted).astype(np.int64) >> 8), np.asarray(found.convert("LA"))[..., 0].astype(np.int64)
                else:
                    turned = found.convert("RGBA")
                    if frame.get("flipH"):
                        turned = ImageOps.mirror(turned)
                    if frame.get("flipV"):
                        turned = ImageOps.flip(turned)
                    turned = turned.rotate(-int(frame.get("rot", 0)) / 60000, expand=True)
                    a, b = (np.asarray(one).astype(np.int64) for one in (ImageOps.exif_transpose(wanted).convert("RGBA"), turned))
                    a, b = (one[..., :3] * one[..., 3:] // 255 + 255 - one[..., 3:] for one in (a, b))  # on white, as above
                if a.shape != b.shape or np.abs(a - b).max() > 1:
                    problems.append(f"picture in Word: {name}: {a.shape} {b.shape} {np.abs(a - b).max() if a.shape == b.shape else ''}")
    return problems


def outlines(descriptor, unit):
    """For a font in a file, what gives the outline and the width of a glyph by its number."""
    import io

    from fontTools.cffLib import CFFFontSet
    from fontTools.pens.recordingPen import DecomposingRecordingPen, RecordingPen
    from fontTools.ttLib import TTFont

    if "/FontFile2" in descriptor:
        part = TTFont(io.BytesIO(descriptor.FontFile2.read_bytes()))
        glyphs = part.getGlyphSet()

        def drawn(number):
            name = part.getGlyphName(number)
            glyphs[name].draw(pen := DecomposingRecordingPen(glyphs))
            return pen.value, part["hmtx"][name][0]
    else:
        fonts = CFFFontSet()
        fonts.decompile(io.BytesIO(descriptor.FontFile3.read_bytes()), None)
        top = fonts[0]
        assert descriptor.FontFile3.Subtype == "/CIDFontType0C" and abs(top.FontMatrix[0] * unit - 1) < 1e-6

        def drawn(number):
            outline = top.CharStrings[f"cid{number:05}"]
            outline.draw(pen := RecordingPen())
            return pen.value, outline.width
    return drawn


def sizes(file, glyphs, characters, unit):
    """Letters of the first page that PDFium sees larger or smaller than the font draws them. It is up to 1.5% of the em off itself, with any font."""
    import pypdfium2
    from fontTools.pens.boundsPen import ControlBoundsPen

    page = pypdfium2.PdfDocument(file)[0].get_textpage()
    wrong = []
    for i in range(page.count_chars()):
        character = page.get_text_range(i, 1)
        if len(character) != 1 or character.isspace():
            continue
        glyphs[characters[ord(character)]].draw(pen := ControlBoundsPen(glyphs))
        left, bottom, right, top = page.get_charbox(i)
        size = pypdfium2.raw.FPDFText_GetFontSize(page, i)
        if pen.bounds and max(abs((right - left) / size - (pen.bounds[2] - pen.bounds[0]) / unit), abs((top - bottom) / size - (pen.bounds[3] - pen.bounds[1]) / unit)) > 0.02:
            wrong.append(character)
    return wrong


FEATURES = {"Ligatures": "liga", "TabularFigures": "tnum", "LiningFigures": "lnum", "OldStyleFigures": "onum", "SmallCapitals": "smcp", "SlashedZero": "zero"}


def kerning(job):
    listing, fonts = job
    import io

    import pikepdf
    import uharfbuzz as hb
    from fontTools.pens.recordingPen import DecomposingRecordingPen
    from fontTools.ttLib import TTFont

    name, _, place = listing.stem.partition("@")  # Font.ttf@wght=650,wdth=80 is one of the many fonts in a variable font
    place = {axis: float(value) for axis, value in (one.split("=") for one in place.split(",") if one)}
    source = next(one for one in (listing.with_name(name), fonts / name) if one.exists())
    face = hb.Face(hb.Blob.from_file_path(str(source)))
    font = hb.Font(face)
    font.set_variations(place)
    off = {tag: False for tag in ("liga", "clig", "calt", "ccmp", "locl", "rlig", "mark", "mkmk")} | {tag: bool(place) for tag in ("rvrn", "rclt")}
    wrong = []
    for line in listing.read_text().splitlines():
        script, *numbers = line.split()
        if script in FEATURES:
            text, said = ([int(one) for one in many.split(",")] for many in numbers)
            buffer = hb.Buffer()
            buffer.add_str("".join(map(chr, text)))
            buffer.guess_segment_properties()
            buffer.language = "en"
            if buffer.script in (None, "", "Zyyy"):
                buffer.script = "Latn"  # digits among letters
            hb.shape(font, buffer, {**off, "kern": False, **{tag: tag == FEATURES[script] for tag in FEATURES.values()}})
            found = [one.codepoint for one in buffer.glyph_infos]
            if found != said:
                wrong.append(f"{script} {''.join(map(chr, text))} {said} not {found}")
            continue
        left, right, value = map(int, numbers)
        widths = []
        for kern in (True, False):
            buffer = hb.Buffer()
            buffer.add_codepoints([left, right])
            buffer.guess_segment_properties()
            buffer.script, buffer.language, buffer.direction = {"Latin": "Latn", "Cyrillic": "Cyrl", "Greek": "Grek"}[script], "pl", "ltr"
            hb.shape(font, buffer, {**off, "kern": kern})
            widths.append(sum(position.x_advance for position in buffer.glyph_positions))
        if widths[0] - widths[1] != value:
            wrong.append(f"{chr(left)}{chr(right)} {value} not {widths[0] - widths[1]}")
    problems = [f"kerning: {listing.stem}: {len(wrong)} pairs differ: {', '.join(wrong[:8])}"] if wrong else []

    original = TTFont(source)
    if place:
        from fontTools.varLib import instancer
        instancer.instantiateVariableFont(original, place).save(whole := io.BytesIO())
        original = TTFont(whole)  # only what is written is in whole units
    characters = original.getBestCmap()
    if place:  # some letters are others when they are heavy
        for code in characters:
            buffer = hb.Buffer()
            buffer.add_codepoints([code])
            buffer.script, buffer.direction = "Latn", "ltr"
            hb.shape(font, buffer, {**{tag: False for tag in ("liga", "clig", "calt", "ccmp", "locl", "rlig", "mark", "mkmk", "kern")}, "rvrn": True, "rclt": True})
            characters[code] = original.getGlyphName(buffer.glyph_infos[0].codepoint)
    pieces, unit = original.getGlyphSet(), original["head"].unitsPerEm
    for file in [listing.with_suffix(".pdf"), *sorted(listing.parent.glob(f"{listing.stem}-*.pdf"))]:
        with pikepdf.open(file) as pdf:
            for face in pdf.pages[0].Resources.Font.values():
                below = face.DescendantFonts[0]
                drawn = outlines(below.FontDescriptor, unit)
                meaning = {int(a, 16): bytes.fromhex(b).decode("utf-16-be") for a, b in re.findall(r"^<(\w{4})> <(\w+)>$", face.ToUnicode.read_bytes().decode("latin-1"), re.M) if a != "0000"}
                for number, character in meaning.items():
                    old = characters[ord(character)]
                    pen = DecomposingRecordingPen(pieces)
                    pieces[old].draw(pen)
                    lines, advance = drawn(number)
                    if lines != pen.value:
                        problems.append(f"outline: {file.name}: {character!r}")
                    width = original["hmtx"][old][0]
                    if advance != width or abs(float(below.W[1][number - 1]) - width * 1000 / unit) > 0.0051:
                        problems.append(f"width: {file.name}: {character!r}")
    problems += [f"size: {listing.stem}: {character!r}" for character in sizes(listing.with_suffix(".pdf"), pieces, characters, unit)]
    return problems


def code(file):
    import pypdfium2
    import zxingcpp

    wanted, *rows = file.read_text("utf-8").split("\n")
    image = np.array([[0 if module == "1" else 255 for module in row] for row in rows], np.uint8)
    image = np.pad(image, 4, constant_values=255).repeat(4, 0).repeat(4, 1)
    printed = np.asarray(pypdfium2.PdfDocument(file.with_suffix(".pdf"))[0].render(scale=1).to_pil().convert("L"))
    for name, one in (("", image), (" on a page", printed)):
        found = zxingcpp.read_barcodes(one, formats=zxingcpp.BarcodeFormat.QRCode)
        if len(found) != 1 or found[0].text != json.loads(wanted):
            return f"QR: {file.stem}{name}: {[one.text[:40] for one in found]}"
    if printed.shape != image.shape or (np.abs(printed.astype(int) - image) > 100).any():
        return f"QR: {file.stem}: the page does not show the same modules"
    return None


def barcodes(file):
    import pypdfium2
    import zxingcpp

    kinds = {"Code128": zxingcpp.BarcodeFormat.Code128, "Gs1128": zxingcpp.BarcodeFormat.Code128, "Ean13": zxingcpp.BarcodeFormat.EAN13, "Ean8": zxingcpp.BarcodeFormat.EAN8}
    kind = file.stem.split("-")[0]
    problems = []
    with_text = pypdfium2.PdfDocument(file.with_suffix(".pdf"))
    lines = file.read_text("utf-8").splitlines()
    for page, line in enumerate(lines):
        wanted, widths = json.loads(line)
        if kind.startswith("Ean"):
            weights = sum(int(digit) * (3 if i % 2 == 0 else 1) for i, digit in enumerate(reversed(wanted)))
            wanted += str(-weights % 10)
        row = np.concatenate([np.full(int(width), 0 if i % 2 == 0 else 255, np.uint8) for i, width in enumerate(widths)])
        image = np.tile(np.pad(row, 12, constant_values=255).repeat(3), (60, 1))
        printed = np.asarray(with_text[page].render(scale=1.5).to_pil().convert("L"))
        for name, one in (("", image), (" on a page", printed)):
            found = zxingcpp.read_barcodes(one, formats=kinds[kind], text_mode=zxingcpp.TextMode.HRI if kind == "Gs1128" else zxingcpp.TextMode.Plain)
            if len(found) != 1 or found[0].text != wanted:
                problems.append(f"barcode: {file.stem} {page + 1}{name}: {wanted!r} became {[one.text for one in found]}")
    if len(with_text) != len(lines):
        problems.append(f"barcode: {file.stem}: {len(with_text)} pages")
    # The same ones as pixels in a Word file, as they are and as a printer of 600 dots would have them.
    shown = list(sketched(file.with_name(kind + ".docx")))
    if len(shown) != len(lines):
        problems.append(f"barcode: {kind} in Word: {len(shown)}")
    for number, ((_, wide, pixels, _), line) in enumerate(zip(shown, lines), 1):
        wanted = json.loads(line)[0]
        if kind.startswith("Ean"):
            wanted += str(-sum(int(digit) * (3 if i % 2 == 0 else 1) for i, digit in enumerate(reversed(wanted))) % 10)
        pixels = pixels.convert("L")
        dots = pixels.resize((round(wide / 72 * 600), round(wide / 72 * 600 * pixels.height / pixels.width)))
        for name, one in (("", pixels), (" on paper", dots)):
            found = zxingcpp.read_barcodes(np.asarray(one), formats=kinds[kind], text_mode=zxingcpp.TextMode.HRI if kind == "Gs1128" else zxingcpp.TextMode.Plain)
            if len(found) != 1 or found[0].text != wanted:
                problems.append(f"barcode: {kind} {number} in Word{name}: {wanted!r} became {[one.text for one in found]}")
    return problems


def sketched(file):
    """The drawings in a Word file: the words about each, its width in points, its pixels on white paper and its SVG."""
    import io
    import zipfile
    from xml.etree import ElementTree

    from PIL import Image

    embed = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}embed"
    with zipfile.ZipFile(file) as package:
        links = {one.get("Id"): "word/" + one.get("Target") for one in ElementTree.fromstring(package.read("word/_rels/document.xml.rels"))}
        for inline in ElementTree.fromstring(package.read("word/document.xml")).iterfind(".//{*}inline"):
            if (outlines := inline.find(".//{*}svgBlip")) is None:
                continue
            with Image.open(io.BytesIO(package.read(links[inline.find(".//{*}blip").get(embed)]))) as image:
                image = image.convert("RGBA")
                paper = Image.new("RGBA", image.size, "white")
                paper.alpha_composite(image)
            yield inline.find("{*}docPr").get("descr"), int(inline.find("{*}extent").get("cx")) / 12700, paper.convert("RGB"), package.read(links[outlines.get(embed)]).decode("utf-8")


def source_drawn(path, **what):
    """An SVG file as resvg draws it, with words in the font of the documents that the drawings stand in. resvg leaves out words in a font it was not given."""
    import io

    import resvg_py
    from PIL import Image

    fonts = [str(font) for font in sorted((Path(__file__).resolve().parent.parent / "src" / "Druk.Fonts.Liberation" / "Fonts").glob("LiberationSans-*.ttf"))]
    try:
        said = path.read_text("utf-8")
        what["svg_string"] = re.sub(r"(font-family\s*:)[^;\"'}]*", r"\1Liberation Sans", re.sub(r"(font-family\s*=\s*)(\"[^\"]*\"|'[^']*')", r'\1"Liberation Sans"', said))
    except UnicodeDecodeError:
        what["svg_path"] = str(path)
    drawn = resvg_py.svg_to_bytes(**what, dpi=96, background="white", skip_system_fonts=True, font_files=fonts, font_family="Liberation Sans", sans_serif_family="Liberation Sans")
    with Image.open(io.BytesIO(bytes(drawn))) as image:
        return np.asarray(image.convert("RGB")).astype(float)


def sketches(job):
    """Drawings in a Word file. The SVG has to look like the one it came from, and the pixels like the SVG, both drawn by resvg."""
    import io

    import resvg_py
    from PIL import Image

    file, source = job
    problems = []
    known = excused(source)
    quirks = {
        "painting/stroke-dasharray/n-0.svg",  # dashes with nothing between them: resvg joins the first two at a corner, and PDFium, Poppler and Druk do not
        "painting/shape-rendering/inheritance.svg", "painting/shape-rendering/on-horizontal-line.svg",  # ask for hard edges, and Druk always has soft ones
    }

    def drawn(**what):
        with Image.open(io.BytesIO(bytes(resvg_py.svg_to_bytes(**what, dpi=96, background="white", skip_system_fonts=True)))) as image:
            return np.asarray(image.convert("RGB")).astype(float)

    for name, _, pixels, svg in sketched(file):
        found = np.asarray(pixels).astype(float)
        high, wide = found.shape[:2]
        # A picture has whole pixels, and Word pulls both to the same size. By itself resvg would keep the shape.
        pulled = re.sub(r'^(<svg [^>]*?)width="[^"]*" height="[^"]*"', rf'\1width="{wide}" height="{high}" preserveAspectRatio="none"', svg)
        compared = {"the pixels and the SVG": (found, drawn(svg_string=pulled))}
        if name and len(name) < 200 and name not in known and (source / name).is_file():  # a formula is described by its source, which may be too long for a name
            # Larger, as with PDF files above, so that edges count for less.
            compared["the SVG and the file"] = (drawn(svg_string=svg, width=2 * wide, height=2 * high), source_drawn(source / name, width=2 * wide, height=2 * high))
        for who, (one, other) in compared.items():
            if one.shape != other.shape:
                problems.append(f"in Word: {file.stem}: {name}: {who}: {one.shape} and {other.shape}")
                continue
            part, most = difference(one, other)
            # In a formula two squares are already much of the picture, so there it also counts how far off they are.
            if part > (0.0005 if one is not found else 0.001) and (most > 20 or part > 0.01) and name not in quirks:
                problems.append(f"in Word: {file.stem}: {name}: {who} differ in {part:.2%}, at most by {most:.0f}")
    return problems


def difference(drawn, wanted):
    """How much of a picture is not like the other one, and by how much at most."""
    height, width = min(drawn.shape[0], wanted.shape[0]) // 4 * 4, min(drawn.shape[1], wanted.shape[1]) // 4 * 4
    # Squares of 4 by 4 pixels, so that the two ways of softening an edge do not count.
    squares = [image[:height, :width].reshape(height // 4, 4, width // 4, 4, 3).mean((1, 3)) for image in (drawn, wanted)]
    # An edge may lie a little off: each square has to be between the darkest and the lightest of those around the same place in the other picture.
    off = np.zeros(squares[0].shape[:2])
    for one, other in (squares, squares[::-1]):
        near = np.pad(other, ((1, 1), (1, 1), (0, 0)), mode="edge")
        around = np.stack([near[y : y + one.shape[0], x : x + one.shape[1]] for y in range(3) for x in range(3)])
        off = np.maximum(off, np.maximum(one - around.max(0), around.min(0) - one).max(-1))
    return (off > 12).mean(), off.max()


def excused(source):
    """Drawings that need not agree, a line for each: the name, a tab and why."""
    return {(place.parent / line.split("\t")[0]).relative_to(source).as_posix() for place in (source / "known.txt", *source.glob("*/known.txt")) if place.exists() for line in place.read_text("utf-8").splitlines()}


def drawing(job):
    """Pages of one file, drawn by PDFium and by Poppler, against what resvg makes of the SVG files they came from."""
    import pypdfium2
    from PIL import Image

    file, source = job
    problems = []
    pdf = pypdfium2.PdfDocument(file)
    names = file.with_suffix(".txt").read_text("utf-8").split("\n")
    known = excused(source)
    for number, (page, name) in enumerate(zip(pdf, names, strict=True), 1):
        if name in known:
            continue
        wide, high = page.get_size()
        words = b"<text" in (source / name).read_bytes()
        zoom = max(3, round(900 / max(wide, high))) if words else max(1, round(800 / max(wide / 0.75, high / 0.75)))
        wanted = source_drawn(source / name, zoom=zoom)
        with tempfile.TemporaryDirectory() as folder:
            run("pdftoppm", "-r", 96 * zoom, "-png", "-singlefile", "-f", number, "-l", number, file, Path(folder) / "page")
            with Image.open(Path(folder) / "page.png") as image:
                poppler = np.asarray(image.convert("RGB")).astype(float)
        drawn = {"PDFium": np.asarray(page.render(scale=zoom / 0.75).to_pil().convert("RGB")).astype(float), "Poppler": poppler}
        if wrong := [f"{who} {image.shape}" for who, image in drawn.items() if abs(image.shape[0] - wanted.shape[0]) > zoom or abs(image.shape[1] - wanted.shape[1]) > zoom]:
            problems.append(f"drawing: {name}: {', '.join(wrong)}, not {wanted.shape}")
            continue
        found = {who: difference(image, wanted) for who, image in drawn.items()}
        # Each of them has faults of its own in little places. So one has to agree, and the other must not be far off.
        parts = sorted(part for part, _ in found.values())
        if words:  # not one letter may stand elsewhere
            part, most = nearly(*(Image.fromarray(image.astype(np.uint8)) for image in (drawn["PDFium"], wanted)))
            if part > 0 or parts[1] > 0.005:
                problems.append(f"drawing: {name}: PDFium differs in {part:.3%}, at most by {most:.0f}, and the other one in {parts[1]:.2%}")
            continue
        if parts[0] > 0.0005 or parts[1] > 0.005:
            problems.append(f"drawing: {name}: " + ", ".join(f"{who} differs in {part:.2%}, at most by {most:.0f}" for who, (part, most) in found.items()))
    return problems


def nearly(drawn, wanted, reach=2, less=2):
    """The same for two large pictures of a page, where even one letter that is missing has to be found. They are made less large first."""
    from PIL import ImageChops, ImageFilter

    off = None
    soft = [(image.reduce(less) if less > 1 else image).filter(ImageFilter.BoxBlur(0.5)) for image in (drawn, wanted)]
    for one, other in (soft, soft[::-1]):
        # Each point has to be between the darkest and the lightest of those at most two away, or as many as are said.
        lightest = darkest = other
        for _ in range(reach):
            lightest, darkest = lightest.filter(ImageFilter.MaxFilter(3)), darkest.filter(ImageFilter.MinFilter(3))
        beyond = ImageChops.lighter(ImageChops.subtract(one, lightest), ImageChops.subtract(darkest, one))
        off = ImageChops.lighter(off, beyond) if off else beyond
    off = np.asarray(off)
    off = off if off.ndim == 2 else off.max(-1)
    return (off > 80).mean(), off.max()


def emoji(file):
    """A file with one emoji on a page: how many glyphs HarfBuzz makes of it, whether Skia draws the same picture and PDFium reads the same characters."""
    import ctypes
    from types import SimpleNamespace

    import numpy
    import pypdfium2
    import skia
    import uharfbuzz as hb
    from blackrenderer.backends.skia import SkiaCanvas
    from blackrenderer.font import BlackRendererFont

    path = Path(__file__).resolve().parent.parent / "src" / "Druk.Fonts.Emoji" / "Fonts" / "NotoColorEmoji.ttf"
    skias, shaper, problems, off = BlackRendererFont(path), hb.Font(hb.Face(hb.Blob.from_file_path(str(path)))), [], []
    everywhere = skia.PathBuilder()
    everywhere.addRect(skia.Rect.MakeLTRB(-1e4, -1e4, 1e4, 1e4))
    everywhere = SimpleNamespace(path=everywhere.detach())

    class Canvas(SkiaCanvas):  # blackrenderer knows of no paint without an outline
        def drawPathSolid(self, path, *rest):
            super().drawPathSolid(path or everywhere, *rest)

        def drawPathLinearGradient(self, path, *rest):
            super().drawPathLinearGradient(path or everywhere, *rest)

        def drawPathRadialGradient(self, path, *rest):
            super().drawPathRadialGradient(path or everywhere, *rest)

    pdf = pypdfium2.PdfDocument(str(file))
    for page, line in zip(pdf, file.with_suffix(".txt").read_text("ascii").splitlines()):
        text = "".join(chr(int(code, 16)) for code in line.split())
        buffer = hb.Buffer()
        buffer.add_str(text)
        buffer.guess_segment_properties()
        hb.shape(shaper, buffer)
        if len(buffer.glyph_infos) != 1:
            problems.append(f"emoji: {line}: {len(buffer.glyph_infos)} glyphs for HarfBuzz")
            continue
        words = page.get_textpage()
        if words.get_text_range().strip().replace("\ufe0f", "") != text.replace("\ufe0f", ""):
            problems.append(f"emoji: {line}: PDFium reads {words.get_text_range()!r}")
        ours = numpy.asarray(page.render(scale=2, rev_byteorder=True).to_pil().convert("RGB")).astype(int)
        x, y = ctypes.c_double(), ctypes.c_double()
        pypdfium2.raw.FPDFText_GetCharOrigin(words, 0, ctypes.byref(x), ctypes.byref(y))
        height, width = ours.shape[:2]
        surface = skia.Surface(width, height)
        surface.getCanvas().clear(skia.ColorWHITE)
        canvas = Canvas(surface.getCanvas())
        with canvas.savedState():
            canvas.translate(2 * x.value, height - 2 * y.value)
            canvas.scale(128 / skias.unitsPerEm, -128 / skias.unitsPerEm)
            skias.drawGlyph(skias.glyphNames[buffer.glyph_infos[0].codepoint], canvas)
        wanted = numpy.asarray(surface.makeImageSnapshot().toarray(colorType=skia.kRGBA_8888_ColorType))[:, :, :3].astype(int)
        # Of the picture, how much has another colour. Along thin lines two programs always differ a little.
        share = (numpy.abs(ours - wanted).max(axis=2) > 48).sum() / max(1, ((255 - wanted).max(axis=2) > 8).sum())
        off.append(share)
        if share > 0.07:
            problems.append(f"emoji: {line}: Skia draws something else, {share:.1%} of the picture")
    if off and numpy.median(off) > 0.005:
        problems.append(f"emoji: {file.name}: {numpy.median(off):.2%} of an ordinary picture is off")
    return problems


def formulas(file):
    """A file with one formula on a page: PDFium finds every letter where Druk put it, and ziamath, with the same font, puts signs at the same height and in the same size."""
    import ctypes
    from unicodedata import combining, normalize
    from xml.etree import ElementTree

    import pypdfium2
    import ziamath
    from ziamath import drawable

    font = Path(__file__).resolve().parent.parent / "src" / "Druk.Math" / "Fonts" / "DrukMath.otf"
    # Where the two differ, Druk does what the font or The TeXbook says and ziamath does not.
    excused = {
        r"\sqrt{x}": "what a root is too high is shared between above and below", r"\sqrt[3]{x}": "the same, and a degree is as small as a script of a script",
        r"\sqrt{\frac{a}{b}}": "RadicalDisplayStyleVerticalGap asks for a larger root", r"\sum_{i=1}^{n} i": "UpperLimitBaselineRiseMin; beside the sign in text", r"\lim_{x\to 0} x": "LowerLimitBaselineDropMin",
        r"\int_0^1 x": "SuperscriptBaselineDropMax, and beside the sign in text", r"\int_a^b f(x)\,dx": "the same", r"\left(\frac{a}{b}\right)": "brackets may be a little lower than what they hold",
        r"\left[\frac{\frac{a}{b}}{c}\right]": "the same", r"\hat{x}": "a combining accent instead of a sign of its own", r"\bar{A}": "the same", r"\vec{F}": "the same", r"\hat{i}": "the same",
        r"\binom{n}{k}": "StackTopDisplayStyleShiftUp", r"\begin{matrix}a&b\\c&d\end{matrix}": "nothing says how far apart rows are", r"x^{\frac{a}{b}}": "SuperscriptBottomMin counts from the bottom of the whole script",
        r"(x+y)^n": "a script of a bracket that is one letter stands as with any letter",
    }
    small = {r"\frac{a}{b}", r"\frac{x+1}{y_1}", r"\frac12"}  # ziamath sets parts of a fraction in text as large as the text

    seen = []

    def glyph(self, x, y, svg):
        if not self.phantom and self.char.strip():
            seen.append((normalize("NFKC", self.char), -y, self.size))
        return x + self.funit_to_points(self.glyph.advance()), y

    def line(self, x, y, svg):
        return x + self.length, y

    drawable.Glyph.draw, drawable.HLine.draw = glyph, line
    problems, compared = [], 0
    for page, one in zip(pypdfium2.PdfDocument(str(file)), json.loads(file.with_suffix(".json").read_text("utf-8")), strict=True):
        source = one["Source"]
        signs = [sign for sign in one["Signs"] if sign[1]]
        words = page.get_textpage()
        x, y = ctypes.c_double(), ctypes.c_double()
        places = []
        for i in range(words.count_chars()):
            letter = pypdfium2.raw.FPDFText_GetUnicode(words, i)
            if 0xDC00 <= letter < 0xE000 and places:  # PDFium counts the letters of formulas as two
                places[-1] = ((places[-1][0] + chr(letter)).encode("utf-16", "surrogatepass").decode("utf-16", "replace"), *places[-1][1:])
            elif letter > 32 and not pypdfium2.raw.FPDFText_IsGenerated(words, i):
                pypdfium2.raw.FPDFText_GetCharOrigin(words, i, ctypes.byref(x), ctypes.byref(y))
                places.append((chr(letter), x.value, y.value))
        wanted = [(means, across, up) for means, _, across, up, *_ in signs if means.strip()]
        # An accent stands over its letter, and PDFium may read it one letter later.
        wanted, places = (sorted(every, key=lambda one: combining(one[0]) > 0) for every in (wanted, places))
        if [place[0] for place in places] != [sign[0] for sign in wanted]:
            problems.append(f"formula: {source}: PDFium reads {''.join(place[0] for place in places)!r}, not {''.join(sign[0] for sign in wanted)!r}")
        elif places:
            aside, over = places[0][1] - wanted[0][1], places[0][2] - wanted[0][2]
            if most := max(max(abs(place[1] - sign[1] - aside), abs(place[2] - sign[2] - over)) for place, sign in zip(places, wanted)):
                if most > 0.06:
                    problems.append(f"formula: {source}: a letter is {most:.2f} points away from its place in a formula of 100")
        if source in excused or one["InText"] and source in small or file.stem[0] != "0":
            continue
        seen.clear()
        ziamath.Math.fromlatex(source, size=100, font=str(font), inline=one["InText"]).node.draw(0, 0, ElementTree.Element("svg"))
        left = list(seen)
        compared += 1
        for means, _, _, up, size, _ in signs:
            means = normalize("NFKC", means)
            other = next((sign for sign in left if sign[0] == means), None)
            if other is None:
                problems.append(f"formula: {source}: ziamath has no {means!r}")
                continue
            left.remove(other)
            if abs(other[1] - up) > 2.5 or abs(other[2] - size) > 0.1 and not (abs(size - 55) < 0.1 and abs(other[2] - 49) < 0.1):  # it makes a script of a script 0.7 of 0.7, and the font says 0.55
                problems.append(f"formula: {source}: {means!r} at {up:.1f} of size {size:.0f}, for ziamath at {other[1]:.1f} of size {other[2]:.0f}")
        if left:
            problems.append(f"formula: {source}: ziamath has {''.join(sign[0] for sign in left)!r} as well")
    if file.stem[0] == "0" and compared < 20:
        problems.append(f"formula: only {compared} compared with ziamath")
    return problems


def measures(file):
    """All that Druk has read from the table MATH, against what HarfBuzz reads there."""
    import uharfbuzz as hb

    path = Path(__file__).resolve().parent.parent / "src" / "Druk.Math" / "Fonts" / "DrukMath.otf"
    font = hb.Font(hb.Face(hb.Blob.from_file_path(str(path))))
    ours, problems = json.loads(file.read_text("utf-8")), []

    def same(what, one, other):
        if one != other:
            problems.append(f"table MATH: {what}: {one}, for HarfBuzz {other}")

    every = [hb.ot_math_get_constant(font, one) for one in hb.OTMathConstant]
    same("constants", ours["Constants"], every[4:-1])
    same("scales", [round(100 * ours[one]) for one in ("ScriptScale", "SmallestScale", "DegreeRise")], [every[0], every[1], every[-1]])
    same("the least height of a sum", ours["LeastOperator"], every[3])
    same("overlap", ours["LeastOverlap"], hb.ot_math_get_min_connector_overlap(font, "ttb"))
    corners = (hb.OTMathKern.TOP_RIGHT, hb.OTMathKern.TOP_LEFT, hb.OTMathKern.BOTTOM_RIGHT, hb.OTMathKern.BOTTOM_LEFT)
    for number, glyph in enumerate(ours["Glyphs"]):
        same(f"slant of {number}", glyph["Slant"] or 0, hb.ot_math_get_glyph_italics_correction(font, number))
        if glyph["Hook"] is not None:  # HarfBuzz answers with half the width where the font says nothing
            same(f"hook of {number}", glyph["Hook"], hb.ot_math_get_glyph_top_accent_attachment(font, number))
        for way, sizes, parts in (("ttb", "Up", "PartsUp"), ("ltr", "Across", "PartsAcross")):
            same(f"sizes of {number}", glyph[sizes], [[one.glyph, one.advance] for one in hb.ot_math_get_glyph_variants(font, number, way)])
            found = hb.ot_math_get_glyph_assembly(font, number, way)
            same(f"parts of {number}", glyph[parts], [[one.glyph, one.start_connector_length, one.end_connector_length, one.full_advance, int(one.flags) & 1] for one in found[0]])
        for corner, kerns in zip(corners, glyph["Kerns"]):
            same(f"kerning of {number}", kerns, [hb.ot_math_get_glyph_kerning(font, number, corner, height * 70) for height in range(-6, 14)])
    return problems


def pages(file):
    """Pages as SVG, drawn by resvg, against the PDF of the same document drawn by PDFium. Then what else is wrong with them, and how much the worst one differs."""
    import io
    from xml.etree import ElementTree

    import pypdfium2
    import resvg_py
    from PIL import Image

    problems, worst = [], (0, 0, "")
    pdf = pypdfium2.PdfDocument(file)
    drawings = sorted(file.parent.glob(glob.escape(file.stem) + ".*.svg"), key=lambda one: int(one.stem.rsplit(".", 1)[1]))
    if not drawings or len(drawings) < min(12, len(pdf)):
        problems.append(f"svg: {file.name}: {len(drawings)} pages of {len(pdf)}")
    for one in drawings:
        page = pdf[int(one.stem.rsplit(".", 1)[1]) - 1]
        said = one.read_text("utf-8")
        for element in ElementTree.fromstring(said).iter():
            leads = [value for name, value in element.attrib.items() if name.endswith("href")]
            if element.tag.split("}")[1] in ("script", "style", "foreignObject") or any(name.startswith("on") for name in element.attrib):
                problems.append(f"svg: {one.name}: has {element.tag}")
            if not element.tag.endswith("}a") and any(not lead.startswith(("#", "data:image/png;base64,", "data:image/jpeg;base64,")) for lead in leads):
                problems.append(f"svg: {one.name}: leads to {leads}")
        # PDFium moves the edges of boxes to whole pixels, so there have to be many of those. But every program enlarges a picture in its own way, so those stay as they are.
        zoom = 1 if one.name.startswith("picture-") else max(4, min(8, 400 / max(page.get_size())))
        wanted = page.render(scale=zoom).to_pil().convert("RGB")
        # PDFium stretches a page to whole pixels, and so must resvg.
        stretched = re.sub(r' width="[\d.]+pt" height="[\d.]+pt"', f' width="{wanted.width}" height="{wanted.height}" preserveAspectRatio="none"', said, count=1)
        try:
            answer = bytes(resvg_py.svg_to_bytes(svg_string=stretched, background="white", skip_system_fonts=True))
        except ValueError as problem:
            problems.append(f"svg: {one.name}: resvg says {problem}")
            continue
        with Image.open(io.BytesIO(answer)) as image:
            drawn = image.convert("RGB")
        if drawn.size != wanted.size:
            problems.append(f"svg: {one.name}: {drawn.size} not {wanted.size}")
            continue
        part, most = nearly(drawn, wanted)
        worst = max(worst, (part, most, one.name))
        # In some drawings the two do not agree on dashes and points without a length. Elsewhere not even one point may be off.
        if part > (0.012 if one.name.startswith("drawing-") else 0):
            problems.append(f"svg: {one.name}: differs in {part:.3%}, at most by {most:.0f}")
    return problems, worst, len(drawings)


def painted(file):
    """Pages as PNG against the PDF of the same document drawn by PDFium and, where the two differ, by Poppler. The first one is there as large as programs show it, too."""
    import ctypes

    import pypdfium2
    from PIL import Image, ImageChops

    pdf = pypdfium2.PdfDocument(file)

    def by_pdfium(number, size):
        bitmap = pypdfium2.raw.FPDFBitmap_Create(*size, 0)
        pypdfium2.raw.FPDFBitmap_FillRect(bitmap, 0, 0, *size, 0xFFFFFFFF)
        page = pdf[number - 1]
        pypdfium2.raw.FPDF_RenderPageBitmap(bitmap, page, 0, 0, *size, 0, 0)
        row = pypdfium2.raw.FPDFBitmap_GetStride(bitmap)
        image = Image.frombuffer("RGB", size, ctypes.string_at(pypdfium2.raw.FPDFBitmap_GetBuffer(bitmap), row * size[1]), "raw", "BGRX", row, 1)
        pypdfium2.raw.FPDFBitmap_Destroy(bitmap)
        return image

    def by_poppler(number, size):
        with tempfile.TemporaryDirectory() as folder:
            run("pdftoppm", "-scale-to-x", size[0], "-scale-to-y", size[1], "-singlefile", "-f", number, "-l", number, file, Path(folder) / "page")
            return opened(Path(folder) / "page.ppm")

    def opened(path):
        if path.suffix == ".png":
            with Image.open(path) as image:
                image.verify()  # the sums of its parts
        with Image.open(path) as image:
            return image.convert("RGB")

    def far(drawn, wanted):
        """How far a place in one is from the same in the other. An edge half a pixel off makes little of it, and a letter that is missing or a line that is 1 pt lower all there is."""
        return np.asarray(ImageChops.difference(*(image.reduce(2) for image in (drawn, wanted)))).max(-1)

    problems, worst = [], (0, 0, "")
    drawings = sorted((one for one in file.parent.glob(glob.escape(file.stem) + ".*.png") if one.stem.rsplit(".", 1)[1].isdigit()), key=lambda one: int(one.stem.rsplit(".", 1)[1]))
    if not drawings or len(drawings) < min(12, len(pdf)):
        problems.append(f"images: {file.name}: {len(drawings)} pages of {len(pdf)}")
    for one in drawings:
        drawn, number, most_off = opened(one), int(one.stem.rsplit(".", 1)[1]), 0
        wanted = by_pdfium(number, drawn.size)
        if one.name.startswith("picture-"):
            part, most = difference(np.asarray(drawn).astype(float), np.asarray(wanted).astype(float))
        elif one.name.startswith("drawing-"):
            (part, most), most_off = nearly(drawn, wanted, 1), 0.012
        else:
            # PDFium takes the widths of letters for whole numbers, so in a long line it ends up to a pixel away, and Poppler puts letters on whole rows in its own way.
            off = far(drawn, wanted)
            if (off > 205).sum() > 3:
                off = np.minimum(off, far(drawn, by_poppler(number, drawn.size)))
            part, most, most_off = (off > 205).mean(), off.max(), 3 / off.size
        worst = max(worst, (part, most, one.name))
        if part > most_off:
            problems.append(f"images: {one.name}: differs in {part:.4%}, at most by {most:.0f}")
    small = file.with_name(file.stem + ".small.png")
    if small.exists():  # with its colours, but a letter may lie a pixel off
        drawn = opened(small)
        answers = []
        for who, draw in (("PDFium", by_pdfium), ("Poppler", by_poppler)):
            part, most = nearly(drawn, draw(1, drawn.size), 1, 1)
            if part <= 0.0003 and most <= 135:
                break
            answers.append(f"{who} differs in {part:.3%}, at most by {most:.0f}")
        else:
            problems.append(f"images: {small.name}: {', '.join(answers)}")
    return problems, worst, len(drawings)


def apart(answers, kind):
    """The problems of all documents drawn as SVG or as PNG, and at the end how far the two are from each other."""
    total, all_worst = 0, []
    for problems, worst, count in answers:
        total += count
        all_worst.append(worst)
        yield problems
    if all_worst := sorted(all_worst, reverse=True):
        print(f"{total} pages as {kind}; the documents that differ most: " + ", ".join(f"{name} in {part:.3%} by {most:.0f}" for part, most, name in all_worst[:4]))


def picture(job):
    file, source = job
    import pypdfium2
    from PIL import Image, ImageOps

    with Image.open(source) as image:
        if image.mode.startswith("I"):
            wanted = np.repeat((np.asarray(image).astype(np.int64) >> 8)[..., None], 3, 2).astype(float)
            if (key := image.info.get("transparency")) is not None:
                wanted[np.asarray(image) == key] = 255
        else:
            image = ImageOps.exif_transpose(image).convert("RGBA")
            pixels = np.asarray(image).astype(float)
            wanted = pixels[..., :3] * pixels[..., 3:] / 255 + 255 - pixels[..., 3:]
    page = pypdfium2.PdfDocument(file)[0]
    drawn = np.asarray(page.render(scale=1).to_pil().convert("RGB")).astype(float)[10:10 + wanted.shape[0], 10:10 + wanted.shape[1]]
    if drawn.shape != wanted.shape:
        return f"picture: {source.name}: {drawn.shape} not {wanted.shape}"
    off = np.abs(drawn - wanted)
    return f"picture: {source.name}: differs by {off.mean():.2f}, at most {off.max():.0f}" if off.max() > 3 else None


def profile(file):
    from PIL import Image, ImageCms

    steps = np.linspace(0, 255, 18).round().astype(np.uint8)
    image = Image.fromarray(np.stack(np.meshgrid(steps, steps, steps), -1).reshape(-1, 18, 3))
    lab = ImageCms.createProfile("LAB")
    results = [np.asarray(ImageCms.applyTransform(image, ImageCms.buildTransform(one, lab, "RGB", "LAB", 1))).astype(int) for one in (str(file), ImageCms.createProfile("sRGB"))]
    off = np.abs(results[0] - results[1])
    off = np.minimum(off, 256 - off).max()
    return f"profile: differs from sRGB by {off} of 255" if off > 1 else None


def missing(folder, pictures, fonts):
    """What a full run lacks. Each test that writes files for the judges says at its end how many files it has made, so one that was stopped shows."""
    problems = []
    for group in ("samples", "attached", "origin", "answers", "texts", "invoices", "ksef", "xsd", "tagged", "locked", "text", "kerning", "codes", "pictures", "drawings", "barcodes", "docx", "changes", "revised", "svg", "images", "emoji", "math", "signed", "signed/locked"):
        finished = folder / f"{group}.done"
        wanted = int(finished.read_text()) if finished.exists() else 0
        there = len(list((folder / group).glob("*.docx" if group == "revised" else "*.pdf")))
        if not wanted or there != wanted:
            problems.append(f"missing: {group}: {there} files, {wanted or 'none'} promised")
    if not os.environ.get("MUSTANG"):
        problems.append("missing: MUSTANG is not set, so nobody has read the electronic invoices")
    if not os.environ.get("SOFFICE"):
        problems.append("missing: SOFFICE is not set, so nobody has opened the Word files")
    if not os.environ.get("DRUK_EMOJI"):
        problems.append("missing: DRUK_EMOJI is not set, so nobody has looked at the emoji")
    if not os.environ.get("DSS"):
        problems.append("missing: DSS is not set, so nobody has said what level the signatures have")
    if not os.environ.get("DRUK_KSEF"):
        problems.append("missing: DRUK_KSEF is not set, so nobody has looked for the values of files of KSeF")
    if not os.environ.get("DRUK_XSD"):
        problems.append("missing: DRUK_XSD is not set, so nobody has looked for the values of official files")
    # Said now, and not by a mistake after an hour of work.
    needed = ("asn1crypto", "blackrenderer", "cmarkgfm", "docx", "fontTools", "jsonschema", "lxml", "pikepdf", "PIL", "pyhanko", "pyhanko_certvalidator", "pypdfium2", "pyphen", "resvg_py", "skia", "uharfbuzz", "ziamath", "zxingcpp")
    if lacking := [name for name in needed if not find_spec(name)]:
        sys.exit(f"missing: the Python modules {', '.join(lacking)}")
    if pictures is None:
        problems.append("missing: the folder of pictures was not named")
    else:
        said = folder / "pictures" / "said.txt"
        told = {line.split("\t")[0] for line in said.read_text("utf-8").splitlines()} if said.exists() else set()
        problems += [f"missing: picture: {one.name}" for one in sorted(pictures.iterdir()) if one.suffix in (".png", ".jpg") and one.name not in told]
    if not os.environ.get("DRUK_DRAWINGS"):
        problems.append("missing: DRUK_DRAWINGS is not set, so nobody has looked at the drawings")
    elif (said := folder / "drawings" / "said.txt").exists():
        lines = said.read_text("utf-8").splitlines()
        fine = sum(line.endswith("\tfine") for line in lines)
        print(f"{fine} SVG files drawn, {len(lines) - fine} refused")
        if fine == 0:
            problems.append("missing: not one SVG file was drawn")
    if fonts is None:
        problems.append("missing: DRUK_FONTS is not set, so nobody has compared the kerning")
    else:
        problems += [f"missing: font: {one.name}" for one in sorted(fonts.iterdir()) if one.suffix in (".ttf", ".otf") and not (folder / "kerning" / f"{one.name}.txt").exists()]
        problems += [f"missing: font: none of the kind {kind}" for kind in (".ttf", ".otf") if not any(fonts.glob("*" + kind))]
    return problems


def locked(file):
    """A file with a password must not open without it, and with it hold what the open one does. OpenSSL, GnuTLS, Poppler's own code and PDFium's do the deciphering."""
    import pikepdf
    import pypdfium2

    password, problems = file.with_suffix(".txt").read_text("utf-8-sig"), []
    for wrong in ("", password + "x" if len(password.encode()) < 127 else "x"):
        try:
            pikepdf.open(file, password=wrong)
            problems.append(f"password: {file.name}: opens with {wrong!r}")
        except pikepdf.PasswordError:
            pass
    with pikepdf.open(file, password=password) as ours, pikepdf.open(file.with_suffix(".open")) as plain:
        if ours.encryption.R != 6 or "aesv3" not in str(ours.encryption.stream_method).lower():
            problems.append(f"password: {file.name}: {ours.encryption}")

        def contents(pdf):
            return [one.read_raw_bytes() for one in pdf.objects if isinstance(one, pikepdf.Stream) and one.get("/Type") not in ("/ObjStm", "/XRef", "/Metadata")]

        if sorted(contents(ours)) != sorted(contents(plain)) or str(ours.docinfo.get("/Title")) != str(plain.docinfo.get("/Title")):
            problems.append(f"password: {file.name}: is not what the open one is")
        if ours.check_pdf_syntax():
            problems.append(f"password: {file.name}: {ours.check_pdf_syntax()[:3]}")
    # pdftotext takes no more than 32 bytes of a password, whoever locked the file.
    texts = [subprocess.run(["pdftotext", "-upw", password, str(one), "-"], capture_output=True) for one in (file, file.with_suffix(".open")) if len(password.encode()) <= 32]
    if texts and (texts[0].returncode or texts[0].stderr or texts[0].stdout != texts[1].stdout):
        problems.append(f"password: {file.name}: Poppler: {texts[0].stderr[:200]}")
    drawn = [pypdfium2.PdfDocument(str(one), password=key)[0].render(scale=0.5).to_numpy().tobytes() for one, key in ((file, password), (file.with_suffix(".open"), None))]
    if drawn[0] != drawn[1]:
        problems.append(f"password: {file.name}: PDFium draws something else")
    return problems


def signed(file):
    """What Poppler, OpenSSL and pyHanko say about the signatures in a file, and that they notice a changed byte."""
    import io
    import logging
    import warnings

    warnings.filterwarnings("ignore", message="DSA is deprecated")  # said by what pyHanko is made of
    from asn1crypto import core, crl
    from pyhanko.keys import load_cert_from_pemder
    from pyhanko.pdf_utils.reader import PdfFileReader
    from pyhanko.sign.validation import validate_pdf_signature
    from pyhanko_certvalidator import ValidationContext

    logging.getLogger("pyhanko").setLevel(logging.CRITICAL)  # it is asked for changes below
    wanted, data = json.loads(file.with_suffix(".json").read_text("utf-8")), file.read_bytes()
    given = next(one for one in file.parents if (one / "root.pem").exists())
    key = ["-upw", wanted["password"]] if wanted["password"] else []
    problems = []

    def poppler(path):
        said = run("pdfsig", "-nocert", *key, path)[1]
        return re.split(r"^Signature #\d+:$", said, flags=re.M)[1:]

    found = poppler(file)
    # Time stamps of the whole file come after the signatures. Poppler sees them, but does not check them yet.
    stamps, regular = wanted.get("stamps", 0), len(wanted["signatures"])
    for number, said in enumerate(found[regular:], regular + 1):
        for line in (f"Signature Field Name: Signature{number}", "- Total document signed" if number == len(found) else "- Not total document signed"):
            if line not in said:
                problems.append(f"Poppler does not say '{line}' of time stamp {number}")
    if len(found) != regular + stamps:
        problems.append(f"{len(found) - regular} time stamps for Poppler")
    found = found[:regular]
    if len(found) != len(wanted["signatures"]):
        problems.append(f"{len(found)} signatures for Poppler")
    for number, (said, one) in enumerate(zip(found, wanted["signatures"]), 1):
        whole = "Total document signed" if number == len(found) and not wanted.get("level") else "Not total document signed"
        for line in ("Signature is Valid.", "Signature Type: ETSI.CAdES.detached", f"Signature Field Name: Signature{number}", f"full Distinguished Name: {one['signer'].replace(', ', ',')}", f"- {whole}"):
            if line not in said:
                problems.append(f"Poppler does not say '{line}' of signature {number}")

    # The bytes at the start are only there to say that the file is not text, so the file stays readable.
    changed = data[:12] + bytes([data[12] ^ 1]) + data[13:]
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)
        for number, match in enumerate(re.finditer(rb"/ByteRange \[0 (\d+) (\d+) (\d+) *\] /Contents <([0-9A-F]+)>", data), 1):
            before, after, rest = map(int, match.groups()[:3])
            if number > regular:
                break
            (folder / "cms").write_bytes(core.Any.load(bytes.fromhex(match[4].decode())).dump())
            for name, content in (("fine", data), ("changed", changed)):
                (folder / "content").write_bytes(content[:before] + content[after:after + rest])
                code, said = run("openssl", "cms", "-verify", "-binary", "-inform", "DER", "-in", folder / "cms", "-content", folder / "content", "-CAfile", given / "root.pem", "-purpose", "any", "-out", os.devnull)
                if (code == 0) != (name == "fine"):
                    problems.append(f"OpenSSL: signature {number}, {name}: {code} {said[-200:]}")
        if number != regular + bool(stamps):
            problems.append(f"{number} signatures for OpenSSL")
        (folder / "changed.pdf").write_bytes(changed)
        if any("Signature is Valid" in said for said in poppler(folder / "changed.pdf")):
            problems.append("Poppler passes a changed file")

    trust = {"trust_roots": [load_cert_from_pemder(given / "root.pem")], "crls": [crl.CertificateList.load((given / f"{name}.crl").read_bytes()) for name in ("root", "issuer")], "revocation_mode": "require", "allow_fetching": False}
    for content in (data, changed):
        reader = PdfFileReader(io.BytesIO(content))
        if wanted["password"]:
            reader.decrypt(wanted["password"])
        every = reader.embedded_regular_signatures
        if len(reader.embedded_timestamp_signatures) != stamps:
            problems.append(f"{len(reader.embedded_timestamp_signatures)} time stamps for pyHanko")
        if len(every) != len(wanted["signatures"]):
            problems.append(f"{len(every)} signatures for pyHanko")
        for number, (ours, one) in enumerate(zip(every, wanted["signatures"]), 1):
            status = validate_pdf_signature(ours, ValidationContext(**trust), ValidationContext(**trust))
            if content is changed:
                if status.intact or status.bottom_line:
                    problems.append("pyHanko passes a changed file")
                continue
            # It knows no way to add a tag for a field, so an accessible file may only have signatures in places that were kept for them.
            fine = status.intact and status.valid and status.trusted if one["retagged"] else status.bottom_line
            if not fine or status.coverage.name != ("ENTIRE_FILE" if number == len(every) and not wanted.get("level") else "ENTIRE_REVISION"):
                problems.append(f"pyHanko: signature {number}: {status.summary()} {status.coverage}")
            if one["stamped"] != (status.timestamp_validity is not None) or one["stamped"] and not (status.timestamp_validity.valid and status.timestamp_validity.intact and status.timestamp_validity.trusted):
                problems.append(f"pyHanko: signature {number}: time stamp: {status.timestamp_validity}")
            told = ours.sig_object
            said = [str(told[f"/{name}"]) if f"/{name}" in told else None for name in ("Name", "Reason", "Location", "ContactInfo")]
            if said != [one[name] for name in ("Name", "Reason", "Location", "Contact")]:
                problems.append(f"pyHanko: signature {number}: {said}")
            when = ours.self_reported_timestamp
            if (when and int(when.timestamp())) != one["time"]:
                problems.append(f"pyHanko: signature {number}: {when}")
            level = ours.docmdp_level
            if (level and level.value) != one["certify"]:
                problems.append(f"pyHanko: signature {number}: certified as {level}")
            attributes = sorted(attribute["type"].native for attribute in ours.signer_info["signed_attrs"])
            if attributes != ["content_type", "message_digest", "signing_certificate_v2"] or "/Cert" in told or len(ours.signed_data["certificates"]) != 2:
                problems.append(f"pyHanko: signature {number}: {attributes} and {len(ours.signed_data['certificates'])} certificates")
    if wanted["signatures"]:
        # In 2050 the certificates of all who signed have run out, and nobody answers for them. With nothing but the root, all else has to come from the file.
        # So a file without proofs must not pass.
        import asyncio
        import datetime

        from pyhanko.sign.validation.ades import simulate_future_ades_lta_validation
        from pyhanko.sign.validation.policy_decl import LocalKnowledge, PdfSignatureValidationSpec, SignatureValidationSpec
        from pyhanko_certvalidator.authority import CertTrustAnchor
        from pyhanko_certvalidator.context import CertValidationPolicySpec
        from pyhanko_certvalidator.path import ValidationPath
        from pyhanko_certvalidator.policy_decl import CertRevTrustPolicy, RevocationCheckingPolicy, RevocationCheckingRule
        from pyhanko_certvalidator.registry import SimpleTrustManager

        # pyHanko 0.38.2 loses every list that an issuer below the root has signed: for a moment it trusts that issuer, and then looks for who issued it.
        if not hasattr(ValidationPath, "mended"):
            usual = ValidationPath.truncate_to_issuer_and_append

            def mended(path, certificate):
                anchor = getattr(path.trust_anchor, "certificate", None)
                return ValidationPath(path.trust_anchor, [], None) if anchor is not None and anchor.dump() == certificate.dump() else usual(path, certificate)

            ValidationPath.mended = ValidationPath.truncate_to_issuer_and_append = mended
        level = wanted.get("level")
        needed = CertRevTrustPolicy(RevocationCheckingPolicy(RevocationCheckingRule.CRL_OR_OCSP_REQUIRED, RevocationCheckingRule.CRL_OR_OCSP_REQUIRED))
        policy = CertValidationPolicySpec(SimpleTrustManager.build([CertTrustAnchor(trust["trust_roots"][0])]), needed)
        spec = PdfSignatureValidationSpec(SignatureValidationSpec(policy, ts_cert_validation_policy=policy, local_knowledge=LocalKnowledge()), diff_policy=None)
        reader = PdfFileReader(io.BytesIO(data))
        if wanted["password"]:
            reader.decrypt(wanted["password"])
        for number, ours in enumerate(reader.embedded_regular_signatures, 1):
            try:
                result = asyncio.run(simulate_future_ades_lta_validation(ours, spec, datetime.datetime(2050, 1, 1, tzinfo=datetime.timezone.utc)))
                if not level and result.ades_subindic.status.name == "PASSED":
                    problems.append(f"pyHanko: signature {number} lasts until 2050 without any proof")
                if level and result.ades_subindic.status.name != "PASSED":
                    problems.append(f"pyHanko: signature {number} in 2050: {result.ades_subindic} {result.failure_msg}")
            except Exception as problem:  # it has a dozen kinds of them
                if level:
                    problems.append(f"pyHanko: signature {number} in 2050: {type(problem).__name__} {problem}")
    return [f"signed: {file.name}: {problem}" for problem in problems]


def levels(folder, files):
    """What the validator of the European Commission calls the signatures. It takes them all at once, because Java starts slowly."""
    wanted = {str(file): json.loads(file.with_suffix(".json").read_text("utf-8")) for file in files}
    with tempfile.TemporaryDirectory() as place:
        listing = Path(place) / "files.txt"
        listing.write_text("".join(f"{file}\t{about['password'] or ''}\t{about.get('level', '')}\n" for file, about in wanted.items()), "utf-8")
        code, said = run("java", "-Dfile.encoding=UTF-8", "-Dstdout.encoding=UTF-8", "-cp", os.environ["DSS"], Path(__file__).parent / "Dss.java", folder, listing)
    problems = [f"DSS: {code} {said[-500:]}"] if code else []
    answers = {}
    for line in said.splitlines():
        if len(parts := line.split("\t")) == 5:
            answers.setdefault(parts[0], []).append(parts[1:])
    for file, about in wanted.items():
        # Without a time it is no baseline signature, and DSS passes no judgement for that reason alone: Druk leaves that to whoever signs.
        right = [(f"PAdES-BASELINE-{about['level']}" if about.get("level") else "PAdES-BASELINE-T" if one["stamped"] else "PAdES-BASELINE-B" if one["time"] else "PAdES-BES") for one in about["signatures"]]
        found = answers.get(file, [])
        # It warns about a signature in a place that was kept for it in an accessible file, though that is what such places are for, and still passes all of them.
        warned = [any(later["filled"] for later in about["signatures"][number + 1:]) for number in range(len(about["signatures"]))]
        held = ["TOTAL_PASSED" if one["time"] else "INDETERMINATE SIG_CONSTRAINTS_FAILURE" for one in about["signatures"]]
        lacks = [("'signing-time' is not present" in one[2]) == (one[1] != "TOTAL_PASSED") for one in found]
        if [one[0] for one in found] != right or [one[1] for one in found] != held or not all(lacks) or any(one[3] != "[]" and not later for one, later in zip(found, warned)):
            problems.append(f"DSS: {Path(file).name}: {found}")
    return problems


def hyphens(listing):
    """Words that another program divides elsewhere, given the same patterns."""
    import pyphen

    patterns, exceptions = (Path(__file__).parent.parent / "src/Druk.Hyphenation/Patterns" / listing.name).read_text("utf-8").split("\n=\n")
    known = {word.replace("-", "") for word in exceptions.split()}
    with tempfile.TemporaryDirectory() as folder:
        file = Path(folder) / "patterns.dic"
        file.write_text("UTF-8\n" + patterns + "\n", "utf-8")
        other = pyphen.Pyphen(filename=file, left=2, right=3 if listing.stem in ("en-gb", "en-us", "pt", "sk") else 2)
        pairs = [line.split(" ") for line in listing.read_text("utf-8-sig").splitlines()]
        return [f"hyphens: {listing.stem}: {theirs} became {ours}" for word, ours in pairs if word not in known and (theirs := other.inserted(word)) != ours][:5]


def marked(listing):
    """
    Markdown that the reader of GitHub takes for something else. Up to one text in fifty is not counted, because these are peculiar to it: a box of a nested list that
    begins in the line of the outer one is text, a box is checked when [x] stands anywhere in the line, HTML may end a paragraph that goes on lazily, a line under
    nothing but names of links is text, and struck-out text ends at the nearest tildes even when there are fewer of them.
    """
    import cmarkgfm
    from cmarkgfm.cmark import Options

    def plain(html):
        html = re.sub(r'<pre lang="(.*?)"><code>', r'<pre><code class="language-\1">', html)
        html = re.sub(r'<input type="checkbox" (checked="" )?disabled="" /> ', lambda found: "[x] " if found[1] else "[ ] ", html)
        html = re.sub(r'alt="([^"]*)"', lambda found: 'alt="' + " ".join(re.sub("<.*?>|&lt;.*?&gt;", "", found[1]).split()) + '"', html)
        return re.sub("\n+", "\n", re.sub(r" *(</li>|\n)", r"\1", html)).strip()

    texts = json.loads(listing.read_text("utf-8"))
    other = [(said, html) for said, html in texts if plain(cmarkgfm.github_flavored_markdown_to_html(said, options=Options.CMARK_OPT_UNSAFE)) != plain(html)]
    if len(texts) < 5000 or len(other) * 50 > len(texts):
        return [f"markdown: {listing.name}: {len(other)} of {len(texts)} texts differ, such as {min(other, key=lambda one: len(one[0]))}"]


def main():
    named = [Path(one) for one in sys.argv[1:] if one != "--part"]
    folder, pictures = named[0], named[1] if len(named) > 1 else None
    fonts = Path(os.environ["DRUK_FONTS"]) if os.environ.get("DRUK_FONTS") else None
    partial = "--part" in sys.argv
    problems = [] if partial else missing(folder, pictures, fonts)
    every = sorted(file for file in folder.rglob("*.pdf") if file.parent.name not in ("locked", "svg", "images"))
    with ThreadPoolExecutor(WORKERS) as threads, ProcessPoolExecutor(WORKERS, get_context("spawn")) as processes:
        jobs = [("files drawn and sound", threads.map(structure, every), len(every))]
        texts = sorted((folder / "text").glob("*.pdf"))
        jobs.append(("texts", threads.map(text, texts), len(texts)))
        tagged = sorted((folder / "tagged").glob("*.pdf"))
        jobs.append(("structures read aloud", threads.map(reading, tagged), len(tagged)))
        holders = sorted((folder / "attached").glob("*.pdf"))
        jobs.append(("files with others attached", threads.map(attached, holders), len(holders)))
        made = sorted(one for one in (folder / "origin").glob("*") if one.suffix in (".pdf", ".docx"))
        jobs.append(("files that name an AI", threads.map(origin, made), len(made)))
        schemas = sorted((folder / "answers").glob("schema.json"))
        if not partial or find_spec("jsonschema"):
            jobs.append(("schema for models, with 1000 answers", threads.map(answers, schemas), len(schemas)))
        if not partial or find_spec("cmarkgfm"):
            written = sorted((folder / "texts").glob("*.pdf"))
            jobs.append(("documents with their text", processes.map(spoken, written, chunksize=8), len(written)))
        if os.environ.get("MUSTANG"):
            printed = [file for file in holders if file.stem.startswith("electronic")] + sorted((folder / "invoices").glob("*.pdf"))
            jobs.append(("electronic invoices", threads.map(invoice, printed), len(printed)))
            data = sorted(one for one in (folder / "invoices").glob("*") if one.is_dir())
            jobs.append(("folders with the data of invoices", threads.map(invoices, data), len(data)))
        payable = sorted((folder / "invoices").glob("*.pdf"))
        jobs.append(("invoices with their codes for transfers", processes.map(transfers, payable), len(payable)))
        if os.environ.get("DRUK_KSEF"):
            structured, terms = sorted((folder / "ksef").glob("*.pdf")), ksef_words(os.environ["DRUK_KSEF"])
            jobs.append(("files of KSeF", processes.map(ksef, [(file, terms) for file in structured], chunksize=4), len(structured)))
        if os.environ.get("DRUK_XSD"):
            files = sorted((folder / "xsd").glob("*.pdf"))
            kinds = {kind.name: official_words(kind) for kind in sorted(Path(os.environ["DRUK_XSD"]).iterdir()) if any(kind.glob("*.xsd"))}
            jobs.append(("official files", processes.map(official, [(file, {name: words for name, words in kinds.items() if file.name.startswith(name)}) for file in files], chunksize=2), len(files)))
        words = sorted((folder / "docx").glob("*.docx"))
        if os.environ.get("SOFFICE"):
            compared = [file for file in words if file.stem.startswith(("text-", "random-"))]
            jobs.append(("Word files printed", threads.submit(office, compared) if compared else [], len(compared)))
            compared = sorted((folder / "changes").glob("*.both.docx"))
            jobs.append(("Word files with two versions in one", threads.submit(versions, folder / "changes", VERSIONS_KNOWN) if compared else [], len(compared)))
            compared = sorted((folder / "revised").glob("*.both.docx"))
            jobs.append(("Word files of others with changes", threads.submit(versions, folder / "revised", REVISED_KNOWN, False) if compared else [], len(compared)))
        if not partial or find_spec("docx"):
            described = [file for file in words if file.with_suffix(".json").exists()]
            jobs.append(("Word files read", threads.map(word, described), len(described)))
        codes = sorted((folder / "codes").glob("*.txt"))
        jobs.append(("QR codes", processes.map(code, codes, chunksize=8), len(codes)))
        bars = sorted((folder / "barcodes").glob("*.txt"))
        jobs.append(("kinds of barcodes", processes.map(barcodes, bars), len(bars)))
        if os.environ.get("DRUK_DRAWINGS"):
            drawings = sorted((folder / "drawings").glob("*.pdf"))
            jobs.append(("files with fifty drawings each", processes.map(drawing, [(file, Path(os.environ["DRUK_DRAWINGS"])) for file in drawings]), len(drawings)))
            inside = sorted((folder / "drawings").glob("*.docx"))
            jobs.append(("Word files with drawings", processes.map(sketches, [(file, Path(os.environ["DRUK_DRAWINGS"])) for file in inside]), len(inside)))
        vectors = sorted((folder / "svg").glob("*.pdf"))
        jobs.append(("documents as SVG", apart(processes.map(pages, vectors, chunksize=4), "SVG"), len(vectors)))
        shown = sorted((folder / "images").glob("*.pdf"))
        jobs.append(("documents as PNG", apart(processes.map(painted, shown, chunksize=4), "PNG"), len(shown)))
        smileys = sorted((folder / "emoji").glob("*.pdf"))
        jobs.append(("files with 200 emoji each", processes.map(emoji, smileys), len(smileys)))
        written = sorted((folder / "math").glob("*.pdf"))
        if not partial or find_spec("ziamath"):
            jobs.append(("files with formulas", processes.map(formulas, written), len(written)))
        tables = sorted((folder / "math").glob("table.json"))
        jobs.append(("table for formulas", processes.map(measures, tables), len(tables)))
        profiles = list((folder / "samples").glob("srgb.icc"))
        jobs.append(("colour profile", processes.map(profile, profiles), len(profiles)))
        closed = sorted((folder / "locked").glob("*.pdf"))
        jobs.append(("files with a password", processes.map(locked, closed), len(closed)))
        signatures = sorted((folder / "signed").rglob("*.pdf"))
        if not partial or find_spec("pyhanko"):
            jobs.append(("signed files", processes.map(signed, signatures), len(signatures)))
        if os.environ.get("DSS"):
            jobs.append(("signed files by their level", threads.submit(levels, folder / "signed", signatures) if signatures else [], len(signatures)))
        divided = sorted((folder / "hyphens").glob("*.txt"))
        jobs.append(("languages to divide words in", processes.map(hyphens, divided), len(divided)))
        if not partial or find_spec("cmarkgfm"):
            texts = sorted((folder / "markdown").glob("*.json"))
            jobs.append(("times 5000 texts in Markdown", processes.map(marked, texts), len(texts)))
        listings = sorted((folder / "kerning").glob("*.txt")) if fonts else []
        jobs.append(("fonts", processes.map(kerning, [(listing, fonts) for listing in listings]), len(listings)))
        if pictures is not None:
            drawn = sorted((folder / "pictures").glob("*.pdf"))
            shown = [file for file in words if file.stem == "pictures"]
            jobs.append(("Word file with pictures", processes.map(figures, [(file, pictures) for file in shown]), len(shown)))
            jobs.append(("pictures", processes.map(picture, [(file, pictures / file.stem) for file in drawn], chunksize=8), len(drawn)))
        for flavour in ("2b", "2u", "2a", "3b", "3u", "3a", "ua1"):
            files = [file for file in every if file.stem.endswith(("PdfA2a", "PdfA3a") if flavour == "ua1" else "PdfA" + flavour) or (file.parent.name, flavour) in (("pictures", "2b"), ("text", "2u"))]
            jobs.append((f"files as {'PDF/UA-1' if flavour == 'ua1' else 'PDF/A-' + flavour}", threads.submit(archive, flavour, files), len(files)))
        for name, results, count in jobs:
            results = results.result() if hasattr(results, "result") else list(results)
            found = [one for result in results if result for one in (result if isinstance(result, list) else [result])]
            problems += found
            if not count and not partial:
                problems.append(f"missing: {name}")
            print(f"{count} {name}: {f'{len(found)} problems' if found else 'fine' if count else 'NOTHING TO JUDGE'}", flush=True)
    if (said := folder / "pictures" / "said.txt").exists():
        # In PngSuite the damaged files start with x. Everything else has to load, except what says it is to be refused.
        for name, answer in (line.split("\t") for line in said.read_text("utf-8").splitlines()):
            if (answer == "fine") == (name.startswith(("x", "refused"))):
                problems.append(f"picture: {name}: {answer}")
    checked = sum(passed)
    print(f"{checked} files passed veraPDF")
    print("\n".join(problems[:60]))
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
