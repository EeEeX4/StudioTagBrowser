"""Build the public ZIP from an explicit file list. Run build.ps1 first."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
import argparse
import hashlib
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
AI_FILES = """accessory_rules.py app.js catalogue.py categories.txt category_review.py
classify.py code-pattern.txt core.py incremental.py index.html lexicon.json locale.js
manager.py modrules.py netreview.py nouns.py part_series.py series.json series.py
ui.tsv visualreview.py 启动标注.cmd 系列纠错.md""".split()


def package(target):
    main_cs = ROOT / "StudioTagBrowser.cs"
    version = re.search(r'BepInPlugin\([^\n]*"(\d+\.\d+\.\d+)"\)', main_cs.read_text("utf-8-sig"))[1]
    folder = ROOT / "release" / version
    folder.mkdir(parents=True, exist_ok=True)
    dest = folder / f"StudioTagBrowser_{target}_v{version}.zip"
    dll = ROOT / "bin" / target / "StudioTagBrowser.dll"
    data = dll.read_bytes()
    if target.encode() + b"API\0" not in data:
        raise ValueError(f"Wrong assembly for {target}")
    build = ROOT / "build.ps1"
    script = build.read_text("utf-8-sig")
    sources = re.findall(r"'(\w+\.cs)'", script.split("$sources = @(", 1)[1].split(")", 1)[0])
    if main_cs.name not in sources or version.encode() not in data:
        raise ValueError("Build StudioTagBrowser.dll for the current version first")
    files = {n: ROOT / n for n in ("LICENSE", "CHANGELOG.md", "THIRD_PARTY_NOTICES.md")}
    for language in ("English", "简体中文", "日本語", "한국어"):
        manual = f"Manuals/{language}.txt"
        files[manual] = ROOT / manual
    files["BepInEx/plugins/StudioTagBrowser.dll"] = dll
    shared = ROOT / "distribution/StudioTagBrowser.shared.xml"
    files["BepInEx/config/StudioTagBrowser.shared.xml"] = shared
    for n in AI_FILES:
        files["BepInEx/StudioTagAI/" + n] = ROOT / "StudioTagAI" / n
    for n in sources + ["build.ps1", "SearchAliases.txt", "tests/Regression.cs",
                        "StudioTagAI/categories.txt", "StudioTagAI/code-pattern.txt", "StudioTagAI/ui.tsv"]:
        src = ROOT / n
        if src.stat().st_mtime > dll.stat().st_mtime:
            raise ValueError(f"Rebuild the plugin after changing {n}")
        files["Source/" + n] = src
    game = "KoikatsuSunshine" if target == "KKS" else "Koikatu"
    instructions = f"""StudioTagBrowser {version} for {target} — GPL-3.0-only
KK is the primary development and test environment.
KKS is experimental. Compatibility is not guaranteed.
Install only the BepInEx folder for your game. Never mix KK and KKS DLLs.
See Manuals, LICENSE and THIRD_PARTY_NOTICES.md.
The companion manager source is in BepInEx/StudioTagAI.
To rebuild on Windows with the .NET Framework 4 compiler, install BepInEx 5,
{target}API and {target} BepisPlugins (Sideloader and SharpZipLib).
In PowerShell, change to Source and use your actual game path:
.\\build.ps1 -Target {target} -Game "D:\\{game}"
Copy bin\\{target}\\StudioTagBrowser.dll to BepInEx/plugins.
"""
    temp = dest.with_suffix(".zip.tmp")
    with ZipFile(temp, "w", ZIP_DEFLATED) as z:
        for name, path in sorted(files.items()):
            z.write(path, name)
        z.writestr("BUILD.txt", instructions.encode("utf-8"))
    with ZipFile(temp) as z:
        if z.testzip() or set(z.namelist()) != set(files) | {"BUILD.txt"}:
            raise ValueError("Invalid release archive")
        for name, path in files.items():
            if z.read(name) != path.read_bytes():
                raise ValueError(name)
    temp.replace(dest)
    print(dest, len(ET.parse(shared).getroot()), "annotations")
    print("SHA256", hashlib.sha256(dest.read_bytes()).hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", choices=["KK", "KKS", "both"], default="KK")
    args = parser.parse_args()
    for target in (["KK", "KKS"] if args.target == "both" else [args.target]):
        package(target)
