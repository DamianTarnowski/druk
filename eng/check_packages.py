"""Looks into the packages before they go out: what has to be there is there, and nothing tells about the machine that built them.

    for one in src/*/; do dotnet pack $one -c Release -o folder; done
    python eng/check_packages.py folder
"""
import json
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
COMMON = {"README.md", "LICENSE", "NOTICE", "icon.png"}
WANTED = {
    "Druk": COMMON | {"llms.txt"} | {"UNICODE-LICENSE.txt"} | {f"lib/{net}/Druk.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Hyphenation": COMMON | {"LICENSES.txt"} | {f"lib/net10.0/Druk.Hyphenation.{kind}" for kind in ("dll", "xml")},
    "Druk.Docx": COMMON | {f"lib/{net}/Druk.Docx.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Signing": COMMON | {f"lib/{net}/Druk.Signing.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Fonts.Emoji": COMMON | {"OFL.txt"} | {f"lib/net10.0/Druk.Fonts.Emoji.{kind}" for kind in ("dll", "xml")},
    "Druk.Fonts.Liberation": COMMON | {"OFL.txt"} | {f"lib/net10.0/Druk.Fonts.Liberation.{kind}" for kind in ("dll", "xml")},
    "Druk.Pages": COMMON | {f"lib/{net}/Druk.Pages.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Preview": COMMON | {f"lib/{net}/Druk.Preview.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Images": COMMON | {f"lib/{net}/Druk.Images.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Markdown": COMMON | {f"lib/{net}/Druk.Markdown.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.AI": COMMON | {f"lib/{net}/Druk.AI.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Math": COMMON | {"OFL.txt"} | {f"lib/{net}/Druk.Math.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Charts": COMMON | {f"lib/{net}/Druk.Charts.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Invoices": COMMON | {f"lib/{net}/Druk.Invoices.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Xsd": COMMON | {f"lib/{net}/Druk.Xsd.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Ksef": COMMON | {f"lib/{net}/Druk.Ksef.{kind}" for net in ("net10.0", "net11.0") for kind in ("dll", "xml")},
    "Druk.Tool": COMMON | {"UNICODE-LICENSE.txt", "OFL.txt", "OFL-emoji.txt", "OFL-math.txt", "LICENSES.txt", ".mcp/server.json"} | {f"tools/net10.0/any/{file}" for file in ("DotnetToolSettings.xml", "Druk.Tool.dll", "Druk.Tool.pdb", "Druk.Tool.deps.json", "Druk.Tool.runtimeconfig.json")}
                 | {f"tools/net10.0/any/{part}.{kind}" for part in ("Druk", "Druk.AI", "Druk.Charts", "Druk.Docx", "Druk.Fonts.Emoji", "Druk.Fonts.Liberation", "Druk.Hyphenation", "Druk.Images", "Druk.Markdown", "Druk.Math", "Druk.Pages") for kind in ("dll", "pdb", "xml")},
}
EXACTLY = {"Druk.AI", "Druk.Docx", "Druk.Images", "Druk.Math", "Druk.Pages", "Druk.Preview", "Druk.Signing"}  # they use parts of Druk that are not public, so no other version will do
OTHERS = {"Druk.AI": {"Druk.Charts", "Druk.Docx", "Druk.Markdown"}}  # what a package needs besides Druk
SAME = {"LICENSE": "LICENSE", "NOTICE": "NOTICE", "UNICODE-LICENSE.txt": "src/Druk/UNICODE-LICENSE.txt", "OFL.txt": "src/Druk.Fonts.Liberation/Fonts/OFL.txt",
        "OFL-emoji.txt": "src/Druk.Fonts.Emoji/Fonts/OFL.txt", "OFL-math.txt": "src/Druk.Math/Fonts/OFL.txt", "LICENSES.txt": "src/Druk.Hyphenation/Patterns/LICENSES.txt"}


def lines(data):
    return data.replace(b"\r\n", b"\n").strip()


def check(folder, name):
    found = [one for one in folder.glob(f"{name}.*.nupkg") if re.fullmatch(re.escape(name) + r"\.\d.*\.nupkg", one.name)]
    if len(found) != 1:
        return [f"{name}: {len(found)} packages in the folder"], None
    problems = []
    with zipfile.ZipFile(found[0]) as package:
        files = {file for file in package.namelist() if not file.endswith((".nuspec", ".rels", ".psmdcp", "[Content_Types].xml"))}
        if files != WANTED[name]:
            problems.append(f"missing {sorted(WANTED[name] - files)}, not expected {sorted(files - WANTED[name])}")
        same = SAME | ({"OFL.txt": SAME[{"Druk.Fonts.Emoji": "OFL-emoji.txt", "Druk.Math": "OFL-math.txt"}[name]]} if name in ("Druk.Fonts.Emoji", "Druk.Math") else {})
        problems += [f"{file} is not the one in the repository" for file in files & same.keys() if lines(package.read(file)) != lines((ROOT / same[file]).read_bytes())]
        about = package.read(f"{name}.nuspec").decode("utf-8-sig")
        version = re.search(r"<version>(.*?)</version>", about)[1]
        commit = re.search(r'<repository type="git" url="https://github.com/[^"]+"[^>]* commit="([0-9a-f]{40})"', about)
        if not commit:
            problems.append("does not say which commit it was built from")
        needed = re.findall(r'<dependency id="([^"]+)" version="([^"]+)"', about)
        for dependency, wanted in needed:
            if dependency not in {"Druk"} | OTHERS.get(name, set()) or wanted != (f"[{version}]" if name in EXACTLY else version):
                problems.append(f"depends on {dependency} {wanted}")
        problems += [f"does not depend on {other}" for other in sorted(OTHERS.get(name, set()) - {dependency for dependency, _ in needed})]
        problems += folders(package)
        if ".mcp/server.json" in files:
            said = json.loads(package.read(".mcp/server.json"))
            problems += [f".mcp/server.json speaks of {one}" for one in {said["version"], *(package["version"] for package in said["packages"])} if one != version]
            if f"mcp-name: {said['name']} " not in package.read("README.md").decode():
                problems.append("the README does not have the mcp-name of .mcp/server.json, by which the registry knows its owner")
    symbols = found[0].with_suffix(".snupkg")
    if symbols.exists():
        with zipfile.ZipFile(symbols) as package:
            problems += folders(package)
    else:
        problems.append("has no symbols beside it")
    return [f"{name}: {problem}" for problem in problems], (version, commit and commit[1])


def folders(package):
    """Folders of the machine that a program or its symbols name. Those of a build that hides them start with /_/."""
    mine = [part.encode(code) for part in (str(ROOT), ROOT.as_posix(), str(Path.home()), Path.home().as_posix()) for code in ("utf-8", "utf-16-le")]
    return [f"{file} names a folder of this machine" for file in package.namelist() if file.endswith((".dll", ".pdb")) and any(one in package.read(file) for one in mine)]


def main():
    results = [check(Path(sys.argv[1]), name) for name in WANTED]
    problems = [problem for found, _ in results for problem in found]
    if len({about for _, about in results}) > 1:
        problems.append(f"the packages were not built together: {[about for _, about in results]}")
    print("\n".join(problems) or f"fine: {results[0][1][0]} from {results[0][1][1]}")
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
