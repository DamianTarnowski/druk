"""Shows what Druk.Pages made of other people's PDF files to programs that owe it nothing.

    DRUK_JUDGE=folder DRUK_PDFS=files dotnet run --project tests/Druk.Tests -c Release -f net11.0 -- -class Druk.Tests.JudgePages
    python eng/judge_pages.py folder/pages files [part of a name...]
    python eng/judge_pages.py --part ...           without qpdf and Poppler where they are missing; pikepdf looks at the structure instead

Every file was written anew three times: as it is (copy), with an empty page drawn over each page (over), and with each page drawn on an empty one (form). All
three have to look like the file they came from, as far as each program can draw that one.

    qpdf      the structure is sound
    pikepdf   as many pages of the same size, where it opens the source at all
    PDFium    the same pixels on the first pages of all three
    Poppler   the same pixels and the same text on the first pages of the copy

A password stands beside its file, in file.pdf.password. Needs qpdf and Poppler on the path, and pip install pikepdf pypdfium2 pillow numpy.
"""
import json
import os
import shutil
import subprocess
import sys
import tempfile
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

PAGES, SECONDS, WORKERS = 6, int(os.environ.get("SECONDS_EACH", 90)), int(os.environ.get("WORKERS", min(8, os.cpu_count() or 1)))


def run(*command, seconds=60):
    try:
        done = subprocess.run([str(part) for part in command], capture_output=True, timeout=seconds)
    except subprocess.TimeoutExpired:
        return None, b"", "timeout"
    return done.returncode, done.stdout, done.stderr.decode("utf-8", "replace")


def structure(file, password=""):
    if shutil.which("qpdf"):
        code, out, err = run("qpdf", f"--password={password}", "--check", file)
        return (out.decode("utf-8", "replace") + err).splitlines() if code != 0 else []
    import pikepdf

    try:
        with pikepdf.open(file, password=password) as pdf:
            return pdf.check()
    except Exception as problem:
        return [f"{type(problem).__name__}: {problem}"]


def seen(page):
    """The box one sees of a page and how far it is turned, after pikepdf."""
    def inherited(key):
        node, steps = page.obj, 0
        while node is not None and steps < 50:
            if key in node:
                return node[key]
            node, steps = node.get("/Parent"), steps + 1
        return None

    def box(key):
        sides = inherited(key)
        try:
            a, b, c, d = (float(side) for side in list(sides)[:4])
        except (TypeError, ValueError):
            return None
        a, b, c, d = min(a, c), min(b, d), max(a, c), max(b, d)
        return (a, b, c, d) if c > a and d > b else None

    media = box("/MediaBox") or (0, 0, 612, 792)
    crop = box("/CropBox") or media
    a, b, c, d = max(media[0], crop[0]), max(media[1], crop[1]), min(media[2], crop[2]), min(media[3], crop[3])
    if c <= a or d <= b:
        a, b, c, d = media
    turn = inherited("/Rotate")
    turn = int(turn) // 90 % 4 if turn is not None else 0
    unit = float(page.obj.get("/UserUnit", 1))
    size = ((c - a) * unit, (d - b) * unit)
    return size if turn % 2 == 0 else size[::-1]


def sizes(file, password):
    import pikepdf

    try:
        with pikepdf.open(file, password=password) as pdf:
            return [seen(page) for page in pdf.pages]
    except Exception as problem:
        return f"{type(problem).__name__}: {problem}"[:200]


def drawn(file, password):
    """The first pages as PDFium draws them, or why it does not."""
    import pypdfium2

    try:
        pdf = pypdfium2.PdfDocument(file, password=password or None)
        pages = []
        for i in range(min(PAGES, len(pdf))):
            page = pdf[i]
            width, height = page.get_size()
            scale = min(1.0, 700 / max(width, height, 1))
            pages.append(np.asarray(page.render(scale=scale, rev_byteorder=True).to_pil().convert("RGB")).astype(np.int16))
        return pages
    except Exception as problem:
        return f"{type(problem).__name__}: {problem}"[:200]


def flattened(file, password, folder):
    """The source with the looks of fields and notes made part of the pages by qpdf, when it has any. Druk does the same with fields, and with notes of a page drawn on another.
    Notes without a look of their own are left out of the second file: PDFium makes one up, and Druk says that they are lost."""
    import pikepdf

    try:
        with pikepdf.open(file, password=password) as pdf:
            kinds = {str(note.get("/Subtype")) for page in pdf.pages[:PAGES] for note in page.obj.get("/Annots", [])}
            if not kinds - {"/Link", "/Popup"}:
                return file, file
            pdf.flatten_annotations("screen")
            for page in pdf.pages[:PAGES]:
                if "/Annots" in page.obj:
                    page.obj.Annots = pikepdf.Array([note for note in page.obj.Annots if "/AP" in note])
            pdf.save(all := folder / "all.pdf")
        return all if "/Widget" in kinds else file, all
    except Exception:
        return file, file


def poppler(file, password):
    from PIL import Image

    key = ["-upw", password] if password else []
    with tempfile.TemporaryDirectory() as folder:
        code, _, said = run("pdftoppm", *key, "-cropbox", "-l", PAGES, "-scale-to", 500, file, folder + "/p")
        if code is None:
            return "timeout", ""
        pages = []
        for one in sorted(Path(folder).iterdir()):
            with Image.open(one) as image:
                pages.append(np.asarray(image.convert("RGB")).astype(np.int16))
    text = run("pdftotext", *key, "-l", PAGES, file, "-")[1].decode("utf-8", "replace")
    return pages, text


def apart(one, other):
    """How different two pictures are: the share of pixels that differ clearly. A pixel of a rounded edge may."""
    if isinstance(one, str) or isinstance(other, str):
        return None if isinstance(one, str) else f"not drawn: {other}"
    if len(one) != len(other):
        return f"{len(other)} pages not {len(one)}"
    for i, (a, b) in enumerate(zip(one, other), 1):
        if a.shape != b.shape:
            if max(abs(x - y) for x, y in zip(a.shape, b.shape)) > 1:
                return f"page {i}: size {b.shape[:2]} not {a.shape[:2]}"
            rows, columns = min(a.shape[0], b.shape[0]), min(a.shape[1], b.shape[1])
            a, b = a[:rows, :columns], b[:rows, :columns]
        share = (np.abs(a - b).max(2) > 40).mean() if a.size else 0
        if share > 0.0005:
            return f"page {i}: {share:.2%} of the picture differs"
    return None


def judge(folder, files, name, blind, step):
    source = files / f"{name}.pdf"
    beside = files / f"{name}.pdf.password"
    password = beside.read_text("utf-8") if beside.exists() else ""
    copy = folder / f"{name}.copy.pdf"
    found = []
    for kind in ("copy", "over", "form"):
        made = folder / f"{name}.{kind}.pdf"
        if not made.exists():
            found.append((f"{kind} missing", ""))
            continue
        wrong = structure(made)
        if wrong and structure(source, password):  # data that were damaged there still are
            wrong = [line for line in wrong if not any(word in line for word in ("decod", "content stream", "page content", "checking", "Version", "not encrypted", "not linearized", "succeeded with warnings"))]
        if wrong:
            found.append(("qpdf " + kind, " | ".join(wrong)[-260:]))
    wanted, got = sizes(source, password), sizes(copy, "")
    if isinstance(got, str):
        found.append(("pikepdf", got))
    elif not isinstance(wanted, str):
        if len(wanted) != len(got):
            found.append(("count", f"{len(got)} not {len(wanted)}"))
        elif any(abs(a - c) > 0.01 or abs(b - d) > 0.01 for (a, b), (c, d) in zip(wanted, got)):
            found.append(("size", str([(a, b) for a, b in zip(got, wanted) if a != b][:2])))
    step("PDFium source")
    place = tempfile.TemporaryDirectory()
    source, drawn_on = flattened(source, password, Path(place.name))
    before = "it crashes" if blind else drawn(source, password)
    for kind in ("copy", "over", "form"):
        if kind == "form" and drawn_on != source and not blind:
            step("PDFium source")
            before = drawn(source := drawn_on, password)
        step("PDFium " + kind)
        if (folder / f"{name}.{kind}.pdf").exists() and not isinstance(before, str) and (wrong := apart(before, drawn(folder / f"{name}.{kind}.pdf", ""))):
            found.append(("PDFium " + kind, wrong))
    (before, text), (after, copied) = (poppler(files / f"{name}.pdf", password), poppler(copy, "")) if shutil.which("pdftoppm") else ((None, ""), (None, ""))
    if before and (wrong := apart(before, after)):
        found.append(("Poppler", wrong))
    if before and text != copied:
        found.append(("text", f"{len(copied)} letters not {len(text)}"))
    return found


def several(folder, files, names):
    """Judges files in a process of their own, because PDFium does not survive all of them or never ends. One that cannot even draw the source is not asked again."""
    results, blind = [], ""
    while names:
        try:
            child = subprocess.run([sys.executable, __file__, "--several", str(folder), str(files), blind], input="\n".join(names).encode(), capture_output=True, timeout=SECONDS)
            said, wrong = child.stdout, child.stderr
        except subprocess.TimeoutExpired as late:
            said, wrong = late.stdout or b"", b"nothing was judged in time"
        last = None
        for line in said.decode("utf-8").splitlines():
            name, what, found = json.loads(line)
            if what == "done":
                results.append((name, found))
                names = names[1:]
                last = None
            else:
                last = what
        if names and last is None:
            raise RuntimeError(wrong.decode("utf-8", "replace")[-2000:])
        blind = ""
        if names and last == "PDFium source":
            blind = names[0]
        elif names:
            results.append((names[0], [(last, "it crashes or never ends")]))
            names = names[1:]
    return results


def child(folder, files, blind):
    for name in sys.stdin.buffer.read().decode("utf-8").splitlines():
        found = judge(Path(folder), Path(files), name, name == blind, lambda what: print(json.dumps((name, what, [])), flush=True))
        print(json.dumps((name, "done", found)), flush=True)


def main():
    if sys.argv[1] == "--several":
        return child(*sys.argv[2:])
    folder, files, *named = (one for one in sys.argv[1:] if one != "--part")
    if "--part" not in sys.argv and not (shutil.which("qpdf") and shutil.which("pdftoppm")):
        sys.exit("missing: qpdf or Poppler")
    folder, files = Path(folder), Path(files)
    lines = [line.split("\t") for line in (folder / "said.txt").read_text("utf-8").splitlines()]
    fine = [line[0] for line in lines if line[1] == "fine" and (not named or any(part in line[0] for part in named))]
    refused = [line for line in lines if line[1] != "fine"]
    for line in refused:  # somebody else may know better
        beside = files / f"{line[0]}.pdf.password"
        password = beside.read_text("utf-8") if beside.exists() else ""
        pages, picture = sizes(files / f"{line[0]}.pdf", password), drawn(files / f"{line[0]}.pdf", password)
        if not isinstance(pages, str) and pages or not isinstance(picture, str) and picture:
            print(f"{line[0]}\trefused\t{line[1][:110]} pikepdf: {pages if isinstance(pages, str) else len(pages)}, PDFium: {picture if isinstance(picture, str) else len(picture)}")
    kinds, counts = Counter(), Counter(line[1].split(",")[0] for line in refused)
    with ThreadPoolExecutor(WORKERS) as pool:
        for results in pool.map(lambda some: several(folder, files, some), [fine[i:i + 20] for i in range(0, len(fine), 20)]):
            for name, found in results:
                for kind, what in found:
                    kinds[kind] += 1
                    print(f"{name}\t{kind}\t{what}", flush=True)
    print(f"{len(fine)} files opened, {len(refused)} refused: {dict(counts)}")
    print(f"differences: {dict(kinds) or 'none'}")
    sys.exit(1 if kinds else 0)


if __name__ == "__main__":
    main()
