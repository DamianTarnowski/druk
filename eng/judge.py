"""Shows what Druk made to programs that owe it nothing.

    DRUK_JUDGE=folder DRUK_FONTS=fonts DRUK_PICTURES=pictures dotnet run --project tests/Druk.Tests -c Release -f net11.0
    python eng/judge.py folder pictures            everything, and nothing may be missing
    python eng/judge.py --part folder [pictures]   whatever there is

    qpdf        the structure of every file
    veraPDF     PDF/A-2b, 2u, 3b and 3u, for files named so and for every file with a picture
    Poppler     draws every file without a complaint; its text and attached files are what went in
    Mustang     the electronic invoice, its XML and what the file says about it; MUSTANG says where Mustang-CLI.jar is
    HarfBuzz    kerning of every pair of letters
    fontTools   outlines and widths of the glyphs in a file against the font they came from
    zxing-cpp   reads the QR codes, as modules and from a page drawn by PDFium
    PDFium      draws every picture; Pillow says how it should look
    LittleCMS   the colour profile against its own sRGB
    LibreOffice prints the Word files, and the text is the one in Druk's PDF; SOFFICE says where its soffice is
    python-docx finds the headings, tables, sections and properties in the Word files, and Pillow sees the same pictures there

Needs qpdf, verapdf and Poppler on the path (or VERAPDF set), and pip install uharfbuzz fonttools pikepdf pypdfium2 zxing-cpp pillow numpy python-docx.
"""
import json
import os
import re
import subprocess
import sys
import tempfile
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from importlib.util import find_spec
from multiprocessing import get_context
from pathlib import Path

import numpy as np

WORKERS = min(8, os.cpu_count() or 1)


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


def invoice(file):
    code, said = run("java", "-jar", os.environ["MUSTANG"], "--action", "validate", "--source", file, "--disable-file-logging")
    answers = re.findall(r'<summary status="(\w+)"', said)  # of the PDF, of the XML and of both
    return None if code == 0 and answers == ["valid"] * 3 else f"Mustang: {file.name}: {code} {answers} {re.findall('<error.*', said)[:3]}"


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
            for line in filter(None, repeats):
                a, b = (value.replace(line, "\0", 1).replace(line, "").replace("\0", line) for value in (a, b))
            if a != b:
                at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), min(len(a), len(b)))
                problems.append(f"LibreOffice: {file.name}: from character {at} of {len(a)}: {a[max(0, at - 10):at + 30]!r} became {b[max(0, at - 10):at + 30]!r}")
    return problems


def letters(said):
    """Text without spaces and hyphens, which fall differently when lines do."""
    return re.sub(r"[\s\u00ad\u2010\u2011\ufffe-]", "", said)


def word(file):
    import docx

    wanted = json.loads(file.with_suffix(".json").read_text("utf-8"))
    document = docx.Document(str(file))
    found = {
        "title": document.core_properties.title,
        "author": document.core_properties.author,
        "headings": [{"level": int(one.style.name[-1]), "text": one.text.replace("\u00a0", " ")} for one in document.paragraphs if re.fullmatch(r"[Hh]eading \d", one.style.name)],
        "tables": [{"rows": len(one.rows), "columns": len(one.columns)} for one in document.tables if one.style is None or one.rows],
        "sections": [{"width": one.page_width.pt, "height": one.page_height.pt} for one in document.sections],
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


def kerning(job):
    listing, fonts = job
    import io

    import pikepdf
    import uharfbuzz as hb
    from fontTools.pens.recordingPen import DecomposingRecordingPen
    from fontTools.ttLib import TTFont

    source = fonts / (listing.stem + ".ttf")
    face = hb.Face(hb.Blob.from_file_path(str(source)))
    font = hb.Font(face)
    off = {tag: False for tag in ("liga", "clig", "calt", "ccmp", "locl", "rlig", "mark", "mkmk", "rclt")}
    wrong = []
    for line in listing.read_text().splitlines():
        script, *numbers = line.split()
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
    characters = original.getBestCmap()
    with pikepdf.open(listing.with_suffix(".pdf")) as pdf:
        for face in pdf.pages[0].Resources.Font.values():
            below = face.DescendantFonts[0]
            part = TTFont(io.BytesIO(below.FontDescriptor.FontFile2.read_bytes()))
            meaning = {int(a, 16): bytes.fromhex(b).decode("utf-16-be") for a, b in re.findall(r"^<(\w{4})> <(\w+)>$", face.ToUnicode.read_bytes().decode("latin-1"), re.M) if a != "0000"}
            glyphs, pieces = part.getGlyphSet(), original.getGlyphSet()
            for number, character in meaning.items():
                name, old = part.getGlyphName(number), characters[ord(character)]
                pens = [DecomposingRecordingPen(glyphs), DecomposingRecordingPen(pieces)]
                glyphs[name].draw(pens[0])
                pieces[old].draw(pens[1])
                if pens[0].value != pens[1].value:
                    problems.append(f"outline: {listing.stem}: {character!r}")
                width = original["hmtx"][old][0]
                if part["hmtx"][name][0] != width or abs(float(below.W[1][number - 1]) - width * 1000 / original["head"].unitsPerEm) > 0.0051:
                    problems.append(f"width: {listing.stem}: {character!r}")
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
    """What a full run lacks. Each test that writes files for the judges says at its end how many PDF files it has made, so one that was stopped shows."""
    problems = []
    for group in ("samples", "attached", "text", "kerning", "codes", "pictures", "docx"):
        finished = folder / f"{group}.done"
        wanted = int(finished.read_text()) if finished.exists() else 0
        there = len(list((folder / group).glob("*.pdf")))
        if not wanted or there != wanted:
            problems.append(f"missing: {group}: {there} files, {wanted or 'none'} promised")
    if not os.environ.get("MUSTANG"):
        problems.append("missing: MUSTANG is not set, so nobody has read the electronic invoice")
    if not os.environ.get("SOFFICE"):
        problems.append("missing: SOFFICE is not set, so nobody has opened the Word files")
    if pictures is None:
        problems.append("missing: the folder of pictures was not named")
    else:
        said = folder / "pictures" / "said.txt"
        told = {line.split("\t")[0] for line in said.read_text("utf-8").splitlines()} if said.exists() else set()
        problems += [f"missing: picture: {one.name}" for one in sorted(pictures.iterdir()) if one.suffix in (".png", ".jpg") and one.name not in told]
    if fonts is None:
        problems.append("missing: DRUK_FONTS is not set, so nobody has compared the kerning")
    else:
        problems += [f"missing: font: {one.name}" for one in sorted(fonts.glob("*.ttf")) if not (folder / "kerning" / f"{one.stem}.txt").exists()]
    return problems


def main():
    named = [Path(one) for one in sys.argv[1:] if one != "--part"]
    folder, pictures = named[0], named[1] if len(named) > 1 else None
    fonts = Path(os.environ["DRUK_FONTS"]) if os.environ.get("DRUK_FONTS") else None
    partial = "--part" in sys.argv
    problems = [] if partial else missing(folder, pictures, fonts)
    every = sorted(folder.rglob("*.pdf"))
    with ThreadPoolExecutor(WORKERS) as threads, ProcessPoolExecutor(WORKERS, get_context("spawn")) as processes:
        jobs = [("files drawn and sound", threads.map(structure, every), len(every))]
        texts = sorted((folder / "text").glob("*.pdf"))
        jobs.append(("texts", threads.map(text, texts), len(texts)))
        holders = sorted((folder / "attached").glob("*.pdf"))
        jobs.append(("files with others attached", threads.map(attached, holders), len(holders)))
        if os.environ.get("MUSTANG"):
            invoices = [file for file in holders if file.stem.startswith("electronic")]
            jobs.append(("electronic invoice", threads.map(invoice, invoices), len(invoices)))
        words = sorted((folder / "docx").glob("*.docx"))
        if os.environ.get("SOFFICE"):
            compared = [file for file in words if file.stem.startswith(("text-", "random-"))]
            jobs.append(("Word files printed", threads.submit(office, compared) if compared else [], len(compared)))
        if not partial or find_spec("docx"):
            described = [file for file in words if file.with_suffix(".json").exists()]
            jobs.append(("Word files read", threads.map(word, described), len(described)))
        codes = sorted((folder / "codes").glob("*.txt"))
        jobs.append(("QR codes", processes.map(code, codes, chunksize=8), len(codes)))
        profiles = list((folder / "samples").glob("srgb.icc"))
        jobs.append(("colour profile", processes.map(profile, profiles), len(profiles)))
        listings = sorted((folder / "kerning").glob("*.txt")) if fonts else []
        jobs.append(("fonts", processes.map(kerning, [(listing, fonts) for listing in listings]), len(listings)))
        if pictures is not None:
            drawn = sorted((folder / "pictures").glob("*.pdf"))
            shown = [file for file in words if file.stem == "pictures"]
            jobs.append(("Word file with pictures", processes.map(figures, [(file, pictures) for file in shown]), len(shown)))
            jobs.append(("pictures", processes.map(picture, [(file, pictures / file.stem) for file in drawn], chunksize=8), len(drawn)))
        for flavour in ("2b", "2u", "3b", "3u"):
            files = [file for file in every if file.stem.endswith("PdfA" + flavour) or (file.parent.name, flavour) in (("pictures", "2b"), ("text", "2u"))]
            jobs.append((f"files as PDF/A-{flavour}", threads.submit(archive, flavour, files), len(files)))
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
