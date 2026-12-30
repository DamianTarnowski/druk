"""Shows what Druk made to programs that owe it nothing.

    DRUK_JUDGE=folder DRUK_FONTS=fonts DRUK_PICTURES=pictures DRUK_DRAWINGS=drawings dotnet run --project tests/Druk.Tests -c Release -f net11.0
    python eng/judge.py folder pictures            everything, and nothing may be missing
    python eng/judge.py --part folder [pictures]   whatever there is

    qpdf        the structure of every file
    veraPDF     PDF/A-2b, 2u, 3b and 3u, for files named so and for every file with a picture
    Poppler     draws every file without a complaint; its text and attached files are what went in
    Mustang     the electronic invoice, its XML and what the file says about it; MUSTANG says where Mustang-CLI.jar is
    HarfBuzz    kerning of every pair of letters
    fontTools   outlines and widths of the glyphs in a file against the font they came from
    zxing-cpp   reads the QR codes and barcodes, as modules and from a page drawn by PDFium
    PDFium      draws every picture; Pillow says how it should look
    resvg       says how the SVG files in the folder DRUK_DRAWINGS should look; PDFium and Poppler draw what Druk made of them
    LittleCMS   the colour profile against its own sRGB

Needs qpdf, verapdf and Poppler on the path (or VERAPDF set), and pip install uharfbuzz fonttools pikepdf pypdfium2 zxing-cpp resvg-py pillow numpy.
"""
import json
import os
import re
import subprocess
import sys
import tempfile
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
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


def drawing(job):
    """Pages of one file, drawn by PDFium and by Poppler, against what resvg makes of the SVG files they came from."""
    import io

    import pypdfium2
    import resvg_py
    from PIL import Image

    file, source = job
    problems = []
    pdf = pypdfium2.PdfDocument(file)
    names = file.with_suffix(".txt").read_text("utf-8").split("\n")
    # Files that need not agree, a line for each: the name, a tab and why.
    known = {(place.parent / line.split("\t")[0]).relative_to(source).as_posix() for place in (source / "known.txt", *source.glob("*/known.txt")) if place.exists() for line in place.read_text("utf-8").splitlines()}
    for number, (page, name) in enumerate(zip(pdf, names, strict=True), 1):
        if name in known:
            continue
        wide, high = page.get_size()
        zoom = max(1, round(800 / max(wide / 0.75, high / 0.75)))
        with Image.open(io.BytesIO(bytes(resvg_py.svg_to_bytes(svg_path=str(source / name), zoom=zoom, dpi=96, background="white", skip_system_fonts=True)))) as image:
            wanted = np.asarray(image.convert("RGB")).astype(float)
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
        if parts[0] > 0.0005 or parts[1] > 0.005:
            problems.append(f"drawing: {name}: " + ", ".join(f"{who} differs in {part:.2%}, at most by {most:.0f}" for who, (part, most) in found.items()))
    return problems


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
    for group in ("samples", "attached", "text", "kerning", "codes", "pictures", "drawings", "barcodes"):
        finished = folder / f"{group}.done"
        wanted = int(finished.read_text()) if finished.exists() else 0
        there = len(list((folder / group).glob("*.pdf")))
        if not wanted or there != wanted:
            problems.append(f"missing: {group}: {there} files, {wanted or 'none'} promised")
    if not os.environ.get("MUSTANG"):
        problems.append("missing: MUSTANG is not set, so nobody has read the electronic invoice")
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
        codes = sorted((folder / "codes").glob("*.txt"))
        jobs.append(("QR codes", processes.map(code, codes, chunksize=8), len(codes)))
        bars = sorted((folder / "barcodes").glob("*.txt"))
        jobs.append(("kinds of barcodes", processes.map(barcodes, bars), len(bars)))
        if os.environ.get("DRUK_DRAWINGS"):
            drawings = sorted((folder / "drawings").glob("*.pdf"))
            jobs.append(("files with fifty drawings each", processes.map(drawing, [(file, Path(os.environ["DRUK_DRAWINGS"])) for file in drawings]), len(drawings)))
        profiles = list((folder / "samples").glob("srgb.icc"))
        jobs.append(("colour profile", processes.map(profile, profiles), len(profiles)))
        listings = sorted((folder / "kerning").glob("*.txt")) if fonts else []
        jobs.append(("fonts", processes.map(kerning, [(listing, fonts) for listing in listings]), len(listings)))
        if pictures is not None:
            drawn = sorted((folder / "pictures").glob("*.pdf"))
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
